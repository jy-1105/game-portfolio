using CorridorHospital;
using UnityEngine;

namespace CupRefillDispenser
{
    [DisallowMultipleComponent]
    public sealed class HospitalRefillGlassMarker : RefillGlassMarker
    {
        public HospitalGameBridge bridge;
        float serviceStart, serviceTarget;
        bool wasServing;

        // 目印を出す区間。給水器のある分岐の手前の経路と、その最後の直線が始まる距離。
        HospitalDefinition revealFor;
        string approachRouteId;
        float approachLegStart;

        // 給水器のある分岐の手前の直線通路に入ってから、給水器の経路を進んでいる間だけ目印を出す。
        protected override bool BeaconAllowed()
        {
            HospitalStage stage = bridge != null ? bridge.stage : null;
            if (stage == null || !stage.IsReady || stage.Definition.refill == null) return false;
            if (stage.CurrentRoute.id == stage.Definition.refill.routeId) return true;
            if (revealFor != stage.Definition) FindApproachLeg(stage.Definition);
            return approachRouteId != null && stage.CurrentRoute.id == approachRouteId && stage.RouteDistance >= approachLegStart;
        }

        void FindApproachLeg(HospitalDefinition definition)
        {
            revealFor = definition;
            approachRouteId = null;
            string choiceId = null;
            foreach (HospitalChoice choice in definition.choices)
                if (choice.leftRoute == definition.refill.routeId || choice.rightRoute == definition.refill.routeId) { choiceId = choice.id; break; }
            if (choiceId == null || definition.sequence == null) return;
            for (int i = 1; i < definition.sequence.Length; i++)
            {
                if (definition.sequence[i].kind != "choice" || definition.sequence[i].id != choiceId || definition.sequence[i - 1].kind != "route") continue;
                HospitalRoute route = definition.Route(definition.sequence[i - 1].id);
                if (route == null || route.points == null || route.points.Length < 2) return;
                int last = route.points.Length - 1;
                approachRouteId = route.id;
                approachLegStart = route.Length - Vector3.Distance(route.points[last - 1].Value, route.points[last].Value);
                return;
            }
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            wasServing = false;
            if (bridge == null)
                foreach (var candidate in FindObjectsOfType<HospitalGameBridge>(true))
                    if (candidate.gameObject.scene == gameObject.scene) { bridge = candidate; break; }
        }

        void LateUpdate()
        {
            if (bridge == null || topAnchor == null || bridge.gameStateManager == null ||
                bridge.cupController == null || bridge.waterSystem == null || bridge.stage == null)
            {
                wasServing = false;
                Hide();
                return;
            }
            var state = bridge.gameStateManager.State;
            if (state == GamePlayState.Paused) return;
            bool serving = bridge.stage.RefillRemaining > 0f;
            bool available = bridge.stage.RefillAvailable && bridge.waterSystem.CurrentWater < bridge.waterSystem.MaxWater;
            if (state != GamePlayState.Playing || (!available && !serving))
            {
                wasServing = false;
                Hide();
                return;
            }

            Transform cup = bridge.cupController.cup;
            if (serving)
            {
                var refill = bridge.stage.Definition.refill;
                if (!wasServing)
                {
                    serviceStart = Mathf.Clamp01(bridge.waterSystem.WaterRatio);
                    serviceTarget = Mathf.Clamp01(serviceStart + Mathf.Max(0f, refill.amount) * .01f);
                }
                float progress = 1f - Mathf.Clamp01(bridge.stage.RefillRemaining / Mathf.Max(.001f, refill.holdSeconds));
                ShowServing(cup, Mathf.Lerp(serviceStart, serviceTarget, progress));
            }
            else ShowAvailable(cup);
            wasServing = serving;
        }
    }
}
