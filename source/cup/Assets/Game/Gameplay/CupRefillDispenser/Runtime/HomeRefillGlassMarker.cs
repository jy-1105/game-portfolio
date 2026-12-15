using UnityEngine;

namespace CupRefillDispenser
{
    /// <summary>自宅の給水台の上に、手に持つグラスと自動給水の進み具合を表示する。</summary>
    [DisallowMultipleComponent]
    public sealed class HomeRefillGlassMarker : RefillGlassMarker
    {
        public CorridorChoicesGameBridge choicesBridge;
        public CorridorGameBridge homeBridge;
        [Tooltip("給水を判定する位置。グラスの表示位置は Top Anchor に合わせる。")]
        public Transform refillPoint;
        public CupController cupController;
        [Tooltip("分岐の位置を読む経路データ。未設定ならシーンから探す。見つからない場合は距離だけで目印を出す。")]
        public ChoiceRouteAssist routeAssist;
        [Tooltip("給水器のある分岐の手前の通路とみなす、通路の中心線からの距離（m）。")]
        [Min(.5f)] public float revealCorridorHalfWidth = 1.8f;

        HomeAutoRefill autoRefill;
        float nextBridgeLookup, nextCupLookup, nextAssistLookup;
        Transform currentPlayer;

        // 目印を出す範囲。分岐の手前の直線通路と、分岐から合流までの区間（どちらも経路データの座標）。
        ChoiceRouteAssist revealAssist;
        bool revealReady;
        Vector2 approachFrom, approachTo;
        Rect sectionArea;

        protected override void OnEnable()
        {
            base.OnEnable();
            autoRefill = GetComponent<HomeAutoRefill>();
            nextBridgeLookup = nextCupLookup = nextAssistLookup = 0f;
        }

        void LateUpdate()
        {
            // 旧来の家のステージは、起動時にブリッジとプレイヤーを作ることがある。
            if (choicesBridge == null && homeBridge == null && Time.unscaledTime >= nextBridgeLookup)
            {
                nextBridgeLookup = Time.unscaledTime + .5f;
                choicesBridge = FindSceneBridge<CorridorChoicesGameBridge>();
                if (choicesBridge == null) homeBridge = FindSceneBridge<CorridorGameBridge>();
            }
            if (autoRefill == null) autoRefill = GetComponent<HomeAutoRefill>();
            if (autoRefill == null || !autoRefill.isActiveAndEnabled)
            {
                Hide();
                return;
            }

            if (choicesBridge != null && choicesBridge.isActiveAndEnabled)
                UpdateStation(choicesBridge.refill, choicesBridge.player, choicesBridge.gameStateManager);
            else if (homeBridge != null && homeBridge.isActiveAndEnabled)
                UpdateStation(homeBridge.refill, homeBridge.player, homeBridge.gameStateManager);
            else Hide();
        }

        protected override Vector3 FrontDirection()
        {
            if (refillPoint == null) return base.FrontDirection();
            Vector3 toPoint = refillPoint.position - transform.position; toPoint.y = 0f;
            return toPoint.sqrMagnitude > .0001f ? toPoint.normalized : base.FrontDirection();
        }

        // 給水器のある分岐の手前の直線通路に入ってから、その分岐の合流点までの間だけ目印を出す。
        protected override bool BeaconAllowed()
        {
            if (currentPlayer == null || refillPoint == null) return false;
            if (routeAssist == null && Time.unscaledTime >= nextAssistLookup)
            {
                nextAssistLookup = Time.unscaledTime + 1f;
                routeAssist = FindSceneBridge<ChoiceRouteAssist>();
            }
            if (routeAssist == null || routeAssist.space == null) return true;
            if (revealAssist != routeAssist) FindRevealArea(routeAssist);
            if (!revealReady) return true;

            Vector3 local3 = routeAssist.space.InverseTransformPoint(currentPlayer.position);
            Vector2 here = new Vector2(local3.x, local3.z);
            Rect area = sectionArea;
            area.xMin -= revealCorridorHalfWidth; area.yMin -= revealCorridorHalfWidth;
            area.xMax += revealCorridorHalfWidth; area.yMax += revealCorridorHalfWidth;
            return area.Contains(here) || DistanceToSegment(here, approachFrom, approachTo) <= revealCorridorHalfWidth;
        }

        // 節点名の先頭の番号で区間を分け、給水位置に最も近い区間の「分岐」と、その手前で一直線に並ぶ節点を探す。
        void FindRevealArea(ChoiceRouteAssist assist)
        {
            revealAssist = assist;
            revealReady = false;
            Vector3 refill3 = assist.space.InverseTransformPoint(refillPoint.position);
            Vector2 refill = new Vector2(refill3.x, refill3.z);

            string bestSection = null;
            float bestDistance = float.PositiveInfinity;
            Rect bestArea = default;
            foreach (ChoiceRouteAssist.Node node in assist.nodes)
            {
                string section = SectionOf(node.name);
                if (section == null) continue;
                Rect area = SectionArea(assist, section);
                float distance = Vector2.Distance(refill, new Vector2(Mathf.Clamp(refill.x, area.xMin, area.xMax), Mathf.Clamp(refill.y, area.yMin, area.yMax)));
                if (distance < bestDistance) { bestDistance = distance; bestSection = section; bestArea = area; }
            }
            if (bestSection == null) return;

            ChoiceRouteAssist.Node junction = default;
            bool hasJunction = false;
            foreach (ChoiceRouteAssist.Node node in assist.nodes)
                if (node.name == bestSection + " Junction") { junction = node; hasJunction = true; break; }
            if (!hasJunction) return;

            Vector2 ahead = bestArea.center - junction.position;
            float nearest = float.PositiveInfinity;
            foreach (ChoiceRouteAssist.Node node in assist.nodes)
            {
                if (SectionOf(node.name) == bestSection) continue;
                Vector2 offset = node.position - junction.position;
                bool aligned = Mathf.Abs(offset.x) < .3f || Mathf.Abs(offset.y) < .3f;
                if (!aligned || Vector2.Dot(offset, ahead) >= 0f || offset.magnitude >= nearest) continue;
                nearest = offset.magnitude;
                approachFrom = node.position;
            }
            if (float.IsPositiveInfinity(nearest)) return;
            approachTo = junction.position;
            sectionArea = bestArea;
            revealReady = true;
        }

        static string SectionOf(string nodeName)
        {
            int space = nodeName.IndexOf(' ');
            return space > 0 && int.TryParse(nodeName.Substring(0, space), out _) ? nodeName.Substring(0, space) : null;
        }

        static Rect SectionArea(ChoiceRouteAssist assist, string section)
        {
            bool any = false;
            Rect area = default;
            foreach (ChoiceRouteAssist.Node node in assist.nodes)
            {
                if (SectionOf(node.name) != section) continue;
                if (!any) { area = new Rect(node.position, Vector2.zero); any = true; continue; }
                area.xMin = Mathf.Min(area.xMin, node.position.x); area.yMin = Mathf.Min(area.yMin, node.position.y);
                area.xMax = Mathf.Max(area.xMax, node.position.x); area.yMax = Mathf.Max(area.yMax, node.position.y);
            }
            return area;
        }

        static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = ab.sqrMagnitude > .0001f ? Mathf.Clamp01(Vector2.Dot(point - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector2.Distance(point, a + ab * t);
        }

        T FindSceneBridge<T>() where T : MonoBehaviour
        {
            T match = null;
            foreach (var candidate in FindObjectsOfType<T>())
            {
                if (candidate.gameObject.scene != gameObject.scene) continue;
                if (match != null) return null;
                match = candidate;
            }
            return match;
        }

        void UpdateStation(MonoBehaviour refill, Transform player, GameStateManager state)
        {
            if (refill == null || !refill.isActiveAndEnabled || player == null || state == null ||
                (refillPoint != null && refillPoint != refill.transform))
            {
                Hide();
                return;
            }
            if (refillPoint == null) refillPoint = refill.transform;
            currentPlayer = player;
            if (state.State == GamePlayState.Paused) return;
            bool serving = autoRefill.IsServing;
            if (state.State != GamePlayState.Playing || (!serving && !autoRefill.IsAvailable))
            {
                Hide();
                return;
            }

            if (cupController != null && !cupController.transform.IsChildOf(player)) cupController = null;
            if (cupController == null && Time.unscaledTime >= nextCupLookup)
            {
                cupController = player.GetComponentInChildren<CupController>(true);
                nextCupLookup = Time.unscaledTime + .25f;
            }
            var cup = cupController != null ? cupController.cup : null;
            if (serving) ShowServing(cup, autoRefill.DisplayFill);
            else ShowAvailable(cup);
        }
    }
}
