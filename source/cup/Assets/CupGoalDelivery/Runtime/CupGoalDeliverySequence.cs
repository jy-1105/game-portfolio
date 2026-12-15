using System;
using System.Collections;
using System.Collections.Generic;
using CupCaper.GameplaySFX;
using UnityEngine;
using UnityEngine.SceneManagement;

// Drives the existing view model, including its current liquid and the calibrated starting pose.
// The caller owns the win condition, score snapshot, and result presentation.
[DisallowMultipleComponent]
[DefaultExecutionOrder(11000)]
public sealed class CupGoalDeliverySequence : MonoBehaviour
{
    const float ReachTime = .95f;
    const float WithdrawTime = .4f;
    const float SettleTime = .18f;

    struct LocalPose
    {
        public Transform item;
        public Vector3 position;
        public Quaternion rotation;

        public LocalPose(Transform item)
        {
            this.item = item;
            position = item.localPosition;
            rotation = item.localRotation;
        }

        public void Restore()
        {
            if (!item) return;
            item.localPosition = position;
            item.localRotation = rotation;
        }
    }

    sealed class HandPart
    {
        public LocalPose original;
        public Vector3 gripOffset;
        public Quaternion gripRotation;
        public Renderer[] renderers;
    }

    CupController controller;
    CupFootstepBob bob;
    CupWaterSfxPlayer touch;
    Transform pivot, cameraRig, coaster, surface;
    LocalPose cupPose, cameraPose, surfacePose;
    bool controllerWasEnabled, bobWasEnabled, playing, contacted, completed, quitting;
    float elapsed;
    Vector3 start, baseToPivot, startCamera, endCamera;
    Quaternion startRotation, upright, startLook, endLook;
    Vector3 surfaceStartOffset, surfaceEndOffset;
    Quaternion surfaceStartRotation, surfaceEndRotation;
    readonly List<HandPart> hands = new List<HandPart>(3);
    // The view-model arm bends against the cup's camera-space tilt. While reaching down to the
    // table the camera pitches and the cup stands upright, so that bend would kink the wrist;
    // ease it out and keep the hand and sleeve in their modelled shape, as in the tutorial.
    readonly List<CupCaperVisuals.CupCaperArmDeformer> arms = new List<CupCaperVisuals.CupCaperArmDeformer>(2);
    readonly List<float> armBends = new List<float>(2);
    Action onPlaced;

    public static bool TryBegin(CupController cup, Transform coaster, Action onPlaced)
    {
        if (!cup || !cup.cup || !coaster || cup.gameObject.scene != coaster.gameObject.scene ||
            !cup.cup.gameObject.activeInHierarchy || !cup.gameObject.activeInHierarchy) return false;
        var camera = cup.GetComponentInParent<Camera>();
        if (!camera || !camera.isActiveAndEnabled) return false;
        var shell = FindShell(cup.cup);
        if (!shell) return false;
        var existing = cup.GetComponent<CupGoalDeliverySequence>();
        if (existing) return existing.playing || existing.completed;
        var sequence = cup.gameObject.AddComponent<CupGoalDeliverySequence>();
        sequence.Begin(cup, camera.transform, shell, coaster, onPlaced);
        return true;
    }

    // The production rig has Glass and WaterVolume alongside Hand/Nails/Sleeve.
    // The legacy prefab instead uses its imported cup mesh or the procedural cylinder.
    static Renderer FindShell(Transform pivot)
    {
        Transform glass = pivot.Find("Glass");
        if (glass)
        {
            var visual = glass.GetComponent<Renderer>();
            if (visual && visual.enabled && visual.gameObject.activeInHierarchy) return visual;
        }
        foreach (var mesh in pivot.GetComponentsInChildren<MeshRenderer>())
        {
            if (!mesh.enabled || mesh.name == "LiquidVolume" || mesh.name == "WaterVolume" ||
                mesh.name == "WaterSurface" || mesh.name == "Hand" || mesh.name == "Sleeve" ||
                mesh.name == "Nails" || mesh.name == "Forearm") continue;
            return mesh;
        }
        return null;
    }

    void Begin(CupController cup, Transform view, Renderer shell, Transform target, Action callback)
    {
        controller = cup;
        pivot = cup.cup;
        cameraRig = view;
        coaster = target;
        onPlaced = callback;
        cupPose = new LocalPose(pivot);
        cameraPose = new LocalPose(cameraRig);
        start = pivot.position;
        startRotation = pivot.rotation;
        startCamera = view.position;
        startLook = view.rotation;
        Vector3 flatForward = Vector3.ProjectOnPlane(view.forward, Vector3.up).normalized;
        if (flatForward.sqrMagnitude < .01f)
            flatForward = target.forward;
        Quaternion flatFacing = Quaternion.LookRotation(flatForward, Vector3.up);
        upright = flatFacing * cup.cupBaseRotation;

        // Compute the true bottom of the visible upright shell (models have different pivots).
        pivot.rotation = upright;
        Bounds bounds = shell.bounds;
        Vector3 baseCenter = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        baseToPivot = pivot.position - baseCenter;
        pivot.rotation = startRotation;

        Vector3 planarReach = Vector3.ProjectOnPlane(target.position - startCamera, Vector3.up);
        endCamera = startCamera + planarReach.normalized * Mathf.Clamp((planarReach.magnitude - .8f) * .45f, 0f, .42f)
                                - Vector3.up * .085f;
        Vector3 lookAtGlass = target.position + Vector3.up * Mathf.Clamp(bounds.size.y * .7f, .105f, .22f);
        endLook = Quaternion.LookRotation(lookAtGlass - endCamera, Vector3.up);

        RegisterHand(pivot.Find("Hand"));
        RegisterHand(pivot.Find("Nails"));
        RegisterHand(pivot.Find("Sleeve"));
        RegisterHand(cup.transform.Find("Arm"));

        // Legacy flat water is a sibling of Cup. Other rigs carry liquid inside the cup hierarchy.
        if (cup.waterSurface && !cup.waterSurface.IsChildOf(pivot) && cup.waterSurface.gameObject.activeInHierarchy)
        {
            surface = cup.waterSurface;
            surfacePose = new LocalPose(surface);
            surfaceStartOffset = surface.position - start;
            surfaceEndOffset = flatFacing * Quaternion.Inverse(view.rotation) * surfaceStartOffset;
            surfaceStartRotation = surface.rotation;
            surfaceEndRotation = flatFacing * cup.waterSurfaceBaseRotation;
        }

        bob = cup.GetComponent<CupFootstepBob>();
        controllerWasEnabled = cup.enabled;
        bobWasEnabled = bob && bob.enabled;
        cup.enabled = false;
        if (bobWasEnabled) bob.enabled = false;

        foreach (var root in cup.gameObject.scene.GetRootGameObjects())
        {
            touch = root.GetComponentInChildren<CupWaterSfxPlayer>();
            if (touch) break;
        }
        playing = true;
    }

    void RegisterHand(Transform part)
    {
        if (!part || !part.gameObject.activeInHierarchy) return;
        var relativeToCup = Quaternion.Inverse(startRotation);
        hands.Add(new HandPart {
            original = new LocalPose(part),
            gripOffset = relativeToCup * (part.position - start),
            gripRotation = relativeToCup * part.rotation,
            renderers = part.GetComponentsInChildren<Renderer>()
        });
        foreach (var arm in part.GetComponentsInChildren<CupCaperVisuals.CupCaperArmDeformer>())
        {
            arms.Add(arm);
            armBends.Add(arm.bendWeight);
        }
    }

    void SetArmBend(float scale)
    {
        for (int i = 0; i < arms.Count; i++)
            if (arms[i]) arms[i].bendWeight = armBends[i] * scale;
    }

    void RestoreArmBend() => SetArmBend(1f);

    void LateUpdate()
    {
        if (!playing) return;
        if (!pivot || !cameraRig || !coaster)
        {
            Action callback = onPlaced;
            RestoreInterrupted();
            if (gameObject.scene.isLoaded) callback?.Invoke();
            Destroy(this);
            return;
        }
        elapsed += Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(elapsed / ReachTime);
        float reach = Mathf.SmoothStep(0f, 1f, t);
        float look = Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, t * 1.22f));
        cameraRig.SetPositionAndRotation(Vector3.Lerp(startCamera, endCamera, look),
                                         Quaternion.Slerp(startLook, endLook, look));
        Vector3 position = Vector3.Lerp(start, coaster.position + baseToPivot, reach);
        position.y += .045f * Mathf.Sin(reach * Mathf.PI);
        Quaternion rotation = Quaternion.Slerp(startRotation, upright, reach);
        pivot.SetPositionAndRotation(position, rotation);
        SetArmBend(1f - Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, t * 1.6f)));
        if (surface)
            surface.SetPositionAndRotation(position + Vector3.Lerp(surfaceStartOffset, surfaceEndOffset, reach),
                                           Quaternion.Slerp(surfaceStartRotation, surfaceEndRotation, reach));

        if (t >= 1f && !contacted)
        {
            contacted = true;
            if (touch) touch.PlayCupTouch();
        }

        float withdraw = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((elapsed - ReachTime) / WithdrawTime));
        // Release sideways first, then draw the forearm back toward the lower-right edge.
        Vector3 returnTo = cameraRig.position + cameraRig.forward * .20f
                         + cameraRig.right * .54f - cameraRig.up * .36f;
        Vector3 pull = (returnTo - position) * (withdraw * withdraw)
                     + cameraRig.right * (.09f * Mathf.Sin(withdraw * Mathf.PI));
        foreach (var hand in hands)
        {
            if (hand.original.item)
                hand.original.item.SetPositionAndRotation(position + rotation * hand.gripOffset + pull,
                                                          rotation * hand.gripRotation);
        }

        if (elapsed < ReachTime + WithdrawTime + SettleTime) return;
        // The hand is now past the framing edge; leave the actual glass attached to the coaster.
        foreach (var hand in hands)
            foreach (var render in hand.renderers)
                if (render) render.enabled = false;
        RestoreArmBend();
        pivot.SetParent(coaster, true);
        if (surface) surface.SetParent(coaster, true);
        playing = false;
        completed = true;
        Action finish = onPlaced;
        onPlaced = null;
        finish?.Invoke();
    }

    void RestoreInterrupted()
    {
        playing = false;
        onPlaced = null;
        cameraPose.Restore();
        cupPose.Restore();
        surfacePose.Restore();
        foreach (var hand in hands) hand.original.Restore();
        RestoreArmBend();
        if (controller) controller.enabled = controllerWasEnabled;
        if (bob) bob.enabled = bobWasEnabled;
    }

    void OnApplicationQuit() => quitting = true;

    void OnDisable()
    {
        if (!playing) return;
        Action callback = onPlaced;
        var owner = controller ? controller.gameStateManager : null;
        Scene scene = gameObject.scene;
        RestoreInterrupted();
        // Deactivation can mean an unload or retry. Only a manager that survives to the
        // next frame in the same scene may reveal the already-earned result.
        if (!quitting && callback != null && owner && owner.gameObject.activeInHierarchy && scene.isLoaded)
            owner.StartCoroutine(CompleteIfSceneSurvives(owner, scene, callback));
    }

    static IEnumerator CompleteIfSceneSurvives(GameStateManager owner, Scene scene, Action callback)
    {
        yield return null;
        if (owner && scene.isLoaded && owner.gameObject.scene == scene) callback();
    }
}
