using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CupCaperVisuals
{
    [DefaultExecutionOrder(10000)]
    public sealed class CupCaperRig : MonoBehaviour
    {
        CupCaperInstaller settings;
        CupController controller;
        CupWaterVisualController fillSource;
        SpillEffectController noticeSource;
        WaterSystem water;
        CupCaperLiquid liquid;
        Material skin, waterMaterial;
        GameObject hand, nails, sleeve;
        CupCaperArmDeformer armDeformer, sleeveDeformer;
        CupCaperOverflow overflow;
        readonly List<Object> owned = new List<Object>();
        float previousWater, burstPulse, noticeUntil;
        bool shutdown;
        const float PivotHeight = .06f;

        public void Initialize(CupCaperInstaller options, CupController source, CupWaterVisualController fill, SpillEffectController oldSpill)
        {
            settings = options; controller = source; fillSource = fill; noticeSource = oldSpill; water = source.waterSystem;
            Material glass = NewMaterial("Optics"); glass.renderQueue = 3020;
            glass.SetFloat("_Opacity", .018f); glass.SetFloat("_Refraction", .025f); glass.SetFloat("_Fresnel", .70f);
            glass.SetFloat("_Distortion", .002f); glass.SetColor("_Tint", new Color(.92f, .98f, .96f));
            CupRimShimmer.CupRimGlint.Attach(Model("Glass", glass), source);
            skin = NewMaterial("Skin"); skin.SetColor("_BaseColor", options.skinTint);
            hand = Model("Hand", skin);
            armDeformer = hand.AddComponent<CupCaperArmDeformer>(); armDeformer.Initialize(hand.GetComponent<MeshFilter>().sharedMesh, transform);
            Material nail = NewMaterial("Skin"); nail.SetColor("_BaseColor", Color.Lerp(options.skinTint, new Color(.9f,.75f,.68f),.18f)); nail.SetFloat("_Smoothness", .66f); nail.SetFloat("_Pores", .05f);
            nails = Model("Nails", nail);
            Material cloth = NewMaterial("Skin"); cloth.SetColor("_BaseColor", new Color(.06f,.13f,.16f)); cloth.SetFloat("_Smoothness", .16f); cloth.SetFloat("_Fabric", 1);
            sleeve = Model("Sleeve", cloth);
            sleeveDeformer = sleeve.AddComponent<CupCaperArmDeformer>(); sleeveDeformer.Initialize(sleeve.GetComponent<MeshFilter>().sharedMesh, transform);
            waterMaterial = NewMaterial("Water"); waterMaterial.renderQueue = 3000;
            waterMaterial.SetFloat("_Opacity", .17f); waterMaterial.SetFloat("_Refraction", .34f); waterMaterial.SetFloat("_Fresnel", .72f);
            waterMaterial.SetFloat("_Roughness", .04f); waterMaterial.SetFloat("_Distortion", .004f); waterMaterial.SetColor("_Tint", options.waterTint); waterMaterial.SetFloat("_ColorStrength", options.waterColorStrength);
            GameObject liquidGO = new GameObject("WaterVolume"); liquidGO.transform.SetParent(transform, false); liquidGO.transform.localPosition = Vector3.down * PivotHeight;
            liquid = liquidGO.AddComponent<CupCaperLiquid>(); liquid.Initialize(waterMaterial);
            var overflowGO = new GameObject("Overflow"); overflowGO.transform.SetParent(transform, false);
            overflow = overflowGO.AddComponent<CupCaperOverflow>(); overflow.Initialize(transform, options);
            // 衝撃では、画面に残るグラスの中の水も揺らす。
            overflow.OnImpact = (direction, strength) => liquid.Kick(direction, Mathf.Lerp(1.2f, 3f, Mathf.Clamp01(strength)) * Mathf.Max(1f, strength));
            if (water != null) { previousWater = water.CurrentWater; water.OnShakePulse += QueueBurst; }
        }
        Material NewMaterial(string name) { Material m = CupCaperAssets.Material(name); owned.Add(m); return m; }
        GameObject Model(string name, Material material)
        {
            Mesh mesh = CupCaperAssets.LoadMesh(name); owned.Add(mesh);
            var go = new GameObject(name); go.transform.SetParent(transform, false); go.transform.localPosition = Vector3.down * PivotHeight;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = material; r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true; r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            return go;
        }
        void QueueBurst(float degrees) { burstPulse = Mathf.Max(burstPulse, degrees); }
        void LateUpdate()
        {
            if (shutdown || settings == null || liquid == null) return;
            hand.SetActive(settings.showHand); nails.SetActive(settings.showHand); sleeve.SetActive(settings.showHand && settings.showSleeve);
            skin.SetColor("_BaseColor", settings.skinTint); skin.SetFloat("_Smoothness", 1 - settings.skinRoughness);
            if (settings.showHand) { armDeformer.Step(); if (settings.showSleeve) sleeveDeformer.Step(); }
            waterMaterial.SetColor("_Tint", settings.waterTint);
            waterMaterial.SetFloat("_ColorStrength", settings.waterColorStrength);
            float dt = Time.deltaTime;
            if (dt <= 0) return;
            float fill = settings.fallbackFill;
            if (settings.followExistingFillSetting && fillSource != null)
                fill = fillSource.balance != null ? fillSource.balance.fillHeightFraction : fillSource.fillHeightFraction;
            if (settings.linkFillToWaterResource && water != null) fill *= water.WaterRatio;
            liquid.Step(Mathf.Clamp01(fill), settings.sloshStrength, dt);
            waterMaterial.SetFloat("_Ripple", .12f + liquid.MotionEnergy * .45f);
            // 判定の規則を別に近似せず、実際の水量の差を見る。
            float lost = water != null ? Mathf.Max(0, previousWater - water.CurrentWater) : 0;
            if (water != null) previousWater = water.CurrentWater;
            bool spilling = lost > .00001f;
            if (spilling) noticeUntil = Time.time + .12f;
            overflow.Step(lost, water != null ? water.FeedbackWater : 1, burstPulse, liquid.CupVelocity, dt);
            burstPulse = 0;
            if (noticeSource != null && noticeSource.uiManager != null)
            {
                bool show = Time.time < noticeUntil;
                noticeSource.uiManager.SetSpillNotice(noticeSource.spillNoticeText, show);
                if (show && noticeSource.spillNoticeText != null) noticeSource.spillNoticeText.enabled = Mathf.Repeat(Time.time, .7f) < .35f;
            }
        }
        public void Shutdown()
        {
            if (shutdown) return; shutdown = true;
            if (water != null) water.OnShakePulse -= QueueBurst;
            if (noticeSource != null && noticeSource.uiManager != null)
            {
                noticeSource.uiManager.SetSpillNotice(noticeSource.spillNoticeText, false);
                if (noticeSource.spillNoticeText != null) noticeSource.spillNoticeText.enabled = true;
            }
            if (overflow != null) overflow.Shutdown();
            foreach (var o in owned) if (o != null) Destroy(o);
            owned.Clear();
        }
        void OnDestroy() { Shutdown(); }
    }
}
