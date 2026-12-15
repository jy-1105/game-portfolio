using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CupCaperVisuals
{
    /// <summary>CupGameFactory のリグに実行時だけ適用するアダプター。無効にすると元のリグに戻る。</summary>
    [DisallowMultipleComponent]
    public sealed class CupCaperInstaller : MonoBehaviour
    {
        [Tooltip("プレイヤーが複数いるシーンで対象を指定する（任意）。")]
        public CupController target;
        public bool useNewScreenPosition = true;
        public Vector3 cameraLocalPosition = new Vector3(.17f, -.19f, .48f);
        [Range(.65f, 1.5f)] public float modelScale = 1f;
        public bool showHand = true;
        public bool showSleeve = true;
        [Tooltip("有効時はカップ内の水位を残量に合わせる。無効時は水位を一定にし、残量はHUDだけに表示する。")]
        public bool linkFillToWaterResource = true;
        [Range(.05f, .96f)] public float fallbackFill = .8f;
        public bool followExistingFillSetting = true;
        public Color skinTint = new Color(.73f, .49f, .36f, 1);
        [Range(0, 1)] public float skinRoughness = .47f;
        [Range(0, 2)] public float sloshStrength = 1f;

        [Tooltip("あふれる水の見た目の幅。減る水量は変わらない。")]
        [Range(.5f, 1.8f)] public float spillWidth = 1f;
        [Tooltip("主な水流のまわりに出す小さな水しぶきの数。")]
        [Range(0, 2)] public float spillSpray = 1f;
        [Tooltip("衝突や失敗で水が一度に減ったとき、縁からあふれる演出の強さ。減った量が多いほど長く大きくなる。0なら演出しない。")]
        [Range(0, 2)] public float impactSplash = 1f;

        [Tooltip("カップ内の水とあふれる水に共通の色。")]
        public Color waterTint = new Color(.24f, .53f, .66f, 1f);
        [Tooltip("水の色の濃さ。反射の明るさとガラスの色は変わらない。")]
        [Range(0, 1)] public float waterColorStrength = .72f;

        CupCaperRig rig;
        CupPreviewController preview;
        CupWaterVisualController oldFill;
        SpillEffectController oldSpill;
        Transform oldCup, oldSurface, previewCup, previewSurface;
        Quaternion oldBase, previewBase;
        bool fillEnabled, spillEnabled;
        readonly List<GameObject> hidden = new List<GameObject>();
        readonly List<bool> previousActive = new List<bool>();
        Coroutine pending;

        void OnEnable() { if (Application.isPlaying) pending = StartCoroutine(InstallWhenReady()); }
        IEnumerator InstallWhenReady()
        {
            // MockupBootstrap は Start で組み立てる。保存済みのシーンにはすでにリグがある。
            yield return null;
            float until = Time.realtimeSinceStartup + 10f;
            while (target == null && Time.realtimeSinceStartup < until)
            {
                var candidates = FindObjectsOfType<CupController>();
                foreach (var c in candidates)
                    if (c.gameObject.scene == gameObject.scene) { target = c; break; }
                if (target == null) yield return null;
            }
            if (target == null) { Debug.LogError("[CupCaper] No CupController found in this scene. Assign Target or enable MockupBootstrap.", this); yield break; }
            if (target.cup == null) { Debug.LogError("[CupCaper] Target CupController has no cup reference.", this); yield break; }
            if (target.cup.GetComponent<CupCaperRig>() != null) { Debug.LogWarning("[CupCaper] This player already has an installed visual rig.", this); yield break; }
            try { Install(); }
            catch (Exception e) { Restore(); Debug.LogException(e, this); }
        }
        void Install()
        {
            if (GraphicsSettings.currentRenderPipeline != null)
                throw new InvalidOperationException("This Cup Caper package requires the Built-in Render Pipeline.");
            // 元のオブジェクトを隠す前に、必要なリソースを確認する。
            CupCaperAssets.Check();
            oldCup = target.cup; oldSurface = target.waterSurface; oldBase = target.cupBaseRotation;
            preview = target.GetComponent<CupPreviewController>();
            if (preview != null) { previewCup = preview.cup; previewSurface = preview.waterSurface; previewBase = preview.cupBaseRotation; }
            oldFill = target.GetComponent<CupWaterVisualController>();
            if (oldFill != null) { fillEnabled = oldFill.enabled; oldFill.enabled = false; }
            foreach (var s in FindObjectsOfType<SpillEffectController>())
                if (s.cup == oldCup || (s.waterSystem != null && s.waterSystem == target.waterSystem)) { oldSpill = s; break; }
            if (oldSpill != null)
            {
                spillEnabled = oldSpill.enabled; oldSpill.enabled = false;
                Transform particles = oldSpill.transform.Find("SpillParticles");
                if (particles != null) Hide(particles.gameObject);
                if (oldSpill.uiManager != null) oldSpill.uiManager.SetSpillNotice(oldSpill.spillNoticeText, false);
                if (oldSpill.spillNoticeText != null) oldSpill.spillNoticeText.enabled = true;
            }
            Hide(oldCup.gameObject);
            if (oldSurface != null) Hide(oldSurface.gameObject);
            Transform arm = target.transform.Find("Arm"); if (arm != null) Hide(arm.gameObject);
            var go = new GameObject("CupCaper_GripPivot");
            go.transform.SetParent(target.transform, false);
            if (useNewScreenPosition) go.transform.localPosition = cameraLocalPosition - target.transform.localPosition;
            go.transform.localScale = Vector3.one * modelScale;
            rig = go.AddComponent<CupCaperRig>();
            rig.Initialize(this, target, oldFill, oldSpill);
            target.cup = go.transform; target.cupBaseRotation = Quaternion.identity; target.waterSurface = null;
            if (preview != null) { preview.cup = go.transform; preview.cupBaseRotation = Quaternion.identity; preview.waterSurface = null; }
            Debug.Log("[CupCaper] Installed. CupController/preview retained; WaterSystem and IMU unchanged.", this);
        }
        void Hide(GameObject go)
        {
            if (go == null || hidden.Contains(go)) return;
            hidden.Add(go); previousActive.Add(go.activeSelf); go.SetActive(false);
        }
        void OnDisable()
        {
            if (pending != null) StopCoroutine(pending);
            Restore();
        }
        void Restore()
        {
            if (rig != null) { rig.Shutdown(); Destroy(rig.gameObject); rig = null; }
            if (target != null && oldCup != null) { target.cup = oldCup; target.waterSurface = oldSurface; target.cupBaseRotation = oldBase; }
            if (preview != null && previewCup != null) { preview.cup = previewCup; preview.waterSurface = previewSurface; preview.cupBaseRotation = previewBase; }
            if (oldFill != null) oldFill.enabled = fillEnabled;
            if (oldSpill != null) oldSpill.enabled = spillEnabled;
            for (int i = 0; i < hidden.Count; i++) if (hidden[i] != null) hidden[i].SetActive(previousActive[i]);
            hidden.Clear(); previousActive.Clear();
            oldCup = null; oldFill = null; oldSpill = null;
        }
    }
}
