using System;
using System.Collections.Generic;
using CupCaperVisuals;
using UnityEngine;
using UnityEngine.Rendering;

namespace CupCaper.Practice
{
    // The production cup uses Built-in-only refraction. Keep its meshes and liquid
    // simulation in URP, with a separate glass material for the practice scene.
    [DefaultExecutionOrder(10000)]
    public sealed class CupPracticeSrpVisuals : MonoBehaviour
    {
        readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        CupController source;
        CupCaperLiquid liquid;
        CupCaperArmDeformer hand;
        CupCaperArmDeformer sleeve;
        float nominalFill;
        float previousWater;

        public static void Install(CupController source)
        {
            if (!source || !source.cup || source.GetComponentInChildren<CupPracticeSrpVisuals>(true)) return;
            var shader = Resources.Load<Shader>("CupPracticeStage/PracticeCupSurface");
            if (!shader || !shader.isSupported) return;
            var pivot = new GameObject("Practice Cup Visuals");
            pivot.transform.SetParent(source.transform, false);
            pivot.transform.localPosition = new Vector3(.17f, -.19f, .48f) - source.transform.localPosition;
            var rig = pivot.AddComponent<CupPracticeSrpVisuals>();
            try { rig.Build(source, shader); }
            catch (Exception error)
            {
                Debug.LogWarning("Practice cup: using the project's base cup. " + error.Message, source);
                pivot.SetActive(false);
                Destroy(pivot);
            }
        }

        void Build(CupController owner, Shader surface)
        {
            source = owner;
            var glass = Part("Glass", surface, new Color(.84f, .96f, .98f), 1);
            hand = Deform(Part("Hand", surface, new Color(.75f, .52f, .40f), 0));
            Part("Nails", surface, new Color(.81f, .62f, .54f), 0);
            sleeve = Deform(Part("Sleeve", surface, new Color(.11f, .21f, .24f), 0));

            var waterObject = ModelRoot("WaterVolume");
            liquid = waterObject.AddComponent<CupCaperLiquid>();
            liquid.Initialize(MakeMaterial(surface, new Color(.28f, .59f, .72f), 2));
            var oldFill = source.GetComponent<CupWaterVisualController>();
            nominalFill = oldFill ? (oldFill.balance ? oldFill.balance.fillHeightFraction : oldFill.fillHeightFraction) : .8f;
            var water = source.waterSystem;
            previousWater = water ? water.CurrentWater : 0f;
            liquid.Step(nominalFill * (water ? water.WaterRatio : 1f), 1f, .016f);
            CupRimShimmer.CupRimGlint.Attach(glass, source);

            if (oldFill) oldFill.enabled = false;
            var baseArm = source.transform.Find("Arm");
            if (baseArm) baseArm.gameObject.SetActive(false);
            if (source.waterSurface) source.waterSurface.gameObject.SetActive(false);
            if (source.cup != source.transform) source.cup.gameObject.SetActive(false);
            source.cup = transform;
            source.cupBaseRotation = Quaternion.identity;
            source.waterSurface = null;
            var preview = source.GetComponent<CupPreviewController>();
            if (preview)
            {
                preview.cup = transform;
                preview.cupBaseRotation = Quaternion.identity;
                preview.waterSurface = null;
            }
        }

        CupCaperArmDeformer Deform(GameObject part)
        {
            var deformer = part.AddComponent<CupCaperArmDeformer>();
            deformer.Initialize(part.GetComponent<MeshFilter>().sharedMesh, transform);
            return deformer;
        }

        GameObject ModelRoot(string label)
        {
            var part = new GameObject(label);
            part.transform.SetParent(transform, false);
            part.transform.localPosition = Vector3.down * .06f;
            return part;
        }

        GameObject Part(string label, Shader shader, Color color, int finish)
        {
            var mesh = CupCaperAssets.LoadMesh(label);
            owned.Add(mesh);
            var part = ModelRoot(label);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = MakeMaterial(shader, color, finish);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return part;
        }

        Material MakeMaterial(Shader shader, Color color, int finish)
        {
            var material = new Material(shader) { name = "Practice " + shader.name };
            owned.Add(material);
            material.SetColor("_Tint", color);
            material.SetFloat("_Finish", finish);
            if (finish != 0)
            {
                material.SetInt("_ZWrite", 0);
                material.SetInt("_Src", (int)BlendMode.SrcAlpha);
                material.SetInt("_Dst", (int)BlendMode.OneMinusSrcAlpha);
                material.renderQueue = finish == 1 ? 3020 : 3000;
            }
            return material;
        }

        void LateUpdate()
        {
            if (!liquid || !source || Time.deltaTime <= 0f) return;
            hand.Step();
            sleeve.Step();
            var water = source.waterSystem;
            if (water && previousWater - water.CurrentWater > .005f)
                liquid.Kick(transform.right, .7f);
            if (water) previousWater = water.CurrentWater;
            liquid.Step(nominalFill * (water ? water.WaterRatio : 1f), 1f, Time.deltaTime);
        }

        void OnDestroy()
        {
            foreach (var item in owned) if (item) Destroy(item);
        }
    }
}
