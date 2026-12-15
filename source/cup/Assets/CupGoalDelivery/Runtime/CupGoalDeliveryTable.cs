using System;
using CorridorHomeChoices;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CupCaper.GoalDelivery
{
    // プレイヤーが近づく前にテーブルを配置し、到着判定は既存のゴールに任せる。
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(500)]
    public sealed class CupGoalDeliveryTable : MonoBehaviour
    {
        // マーカーがなくてもテーブルを見つけやすいよう、上から暖色のスポットライトで照らす。
        static readonly Color SpotColor = new Color(1f, .8f, .48f);
        const float SpotIntensity = 14f, SpotPulse = .1f, SpotPulseSpeed = 2f;
        GameStateManager owner;
        Transform coaster;
        Light spot;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Subscribe()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void CheckInitiallyLoadedScenes()
        {
            // シーンの再読み込みを無効にして再生した場合も、読み込み済みのシーンに配置する。
            for (int i = 0; i < SceneManager.sceneCount; ++i)
                InstallIn(SceneManager.GetSceneAt(i));
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => InstallIn(scene);

        static void InstallIn(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || !CupGoalResultGate.Installed) return;
            // タイトルから読み込む家と病院のプレイ用シーンだけを対象にする。
            // 同じコンポーネントを使うサンプルや練習用のシーンには配置しない。
            bool homeScene = scene.name == "CorridorHomeChoices_Gameplay_Quality" ||
                             scene.name == "CorridorHomeChoices_Gameplay";
            bool hospitalScene = scene.name == "CorridorHospital_Gameplay";
            bool legacyScene = scene.name == "CorridorHome_Main";
            if (!homeScene && !hospitalScene && !legacyScene) return;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (homeScene)
                {
                    foreach (var home in root.GetComponentsInChildren<CorridorChoicesGameBridge>())
                        if (home.isActiveAndEnabled) PrepareHome(home);
                }
                else if (hospitalScene)
                {
                    foreach (var hospital in root.GetComponentsInChildren<HospitalGameBridge>())
                        if (hospital.isActiveAndEnabled) PrepareHospital(hospital);
                }
                else
                {
                    foreach (var bridge in root.GetComponentsInChildren<CorridorGameBridge>())
                        if (bridge.isActiveAndEnabled && bridge.goal)
                            PrepareLegacy(bridge, bridge.goal.transform.root);
                    foreach (var legacy in root.GetComponentsInChildren<CorridorHomeStage>())
                        if (legacy.isActiveAndEnabled && !legacy.GetComponent<CupGoalDeliveryTable>())
                            legacy.gameObject.AddComponent<CupGoalDeliveryTable>();
                }
            }
        }

        static CupGoalDeliveryTable Receiver(Component bridge)
        {
            var table = bridge.GetComponent<CupGoalDeliveryTable>();
            return table ? table : bridge.gameObject.AddComponent<CupGoalDeliveryTable>();
        }

        static void PrepareHome(CorridorChoicesGameBridge bridge)
        {
            if (!bridge.goal || !bridge.gameStateManager) return;
            var anchor = Receiver(bridge);
            if (anchor.coaster) return;
            var goal = bridge.goal.transform;
            var collider = goal.GetComponent<Collider>();
            Vector3 floor = collider ? collider.bounds.center : goal.position;
            floor.y = collider ? collider.bounds.min.y : goal.position.y;
            // 最後の合流地点から自室に向かう方向を使う。家ステージではローカルの +X 方向。
            Vector3 heading = bridge.stage ? bridge.stage.transform.right : goal.right;
            if (bridge.stage)
            {
                int last = -1;
                foreach (var checkpoint in bridge.stage.GetComponentsInChildren<CorridorCheckpoint>())
                {
                    if (checkpoint.index <= last || checkpoint.stage != bridge.stage) continue;
                    Vector3 fromMerge = Vector3.ProjectOnPlane(floor - checkpoint.transform.position, Vector3.up);
                    if (fromMerge.sqrMagnitude > .001f) { heading = fromMerge; last = checkpoint.index; }
                }
            }
            heading = Horizontal(heading);
            if (!anchor.Place("HomeTable", floor + heading * .24f, heading, bridge.gameStateManager)) return;
            bridge.showGoalMarker = false;
            bridge.goalArrivalClip = null;
        }

        static void PrepareHospital(HospitalGameBridge bridge)
        {
            if (!bridge.gameStateManager || !bridge.stage || bridge.stage.Definition == null) return;
            var anchor = Receiver(bridge);
            if (anchor.coaster) return;
            var stage = bridge.stage;
            var definition = stage.Definition;
            Vector3 goal = CorridorHospital.HospitalDefinition.Vector(definition.goal);
            Vector3 heading = stage.transform.right;
            if (definition.routes != null)
            {
                foreach (var route in definition.routes)
                {
                    if (route == null || route.points == null || route.points.Length < 2) continue;
                    int last = route.points.Length - 1;
                    Vector3 end = route.points[last].Value;
                    if ((end - goal).sqrMagnitude > .0004f) continue;
                    Vector3 tangent = stage.transform.TransformVector(end - route.points[last - 1].Value);
                    if (tangent.sqrMagnitude > .0001f) { heading = tangent; break; }
                }
            }
            heading = Horizontal(heading);
            // 経路の終点より少し先にある家族ラウンジの家具の間に置く。
            if (!anchor.Place("HospitalTable", stage.transform.TransformPoint(goal) + heading * .84f,
                heading, bridge.gameStateManager)) return;
            bridge.showGoalMarker = false;
            stage.arrivalClip = null;
        }

        void Start()
        {
            // 旧版の家ステージでは、MockupBootstrap が Start でブリッジを生成してから処理する。
            var legacy = GetComponent<CorridorHomeStage>();
            if (!legacy || coaster) return;
            foreach (var root in gameObject.scene.GetRootGameObjects())
            foreach (var bridge in root.GetComponentsInChildren<CorridorGameBridge>())
            {
                if (!bridge.isActiveAndEnabled || !bridge.goal || !bridge.gameStateManager || !legacy.corridorRoot) continue;
                if (!bridge.goal.transform.IsChildOf(legacy.corridorRoot)) continue;
                PrepareLegacy(bridge, legacy.corridorRoot);
                return;
            }
        }

        static void PrepareLegacy(CorridorGameBridge bridge, Transform room)
        {
            if (!bridge.gameStateManager) return;
            var receiver = Receiver(bridge);
            if (receiver.coaster) return;
            var area = bridge.goal.GetComponent<Collider>();
            Vector3 floor = area ? area.bounds.center : bridge.goal.transform.position;
            if (area) floor.y = area.bounds.min.y;
            Vector3 heading = Horizontal(room.forward);
            // このマップでは、カップを置くテーブルのコライダーを名前で特定できる。
            foreach (var top in room.GetComponentsInChildren<BoxCollider>())
            {
                if (top.isTrigger || !top.enabled || !top.name.Replace('_', ' ').EndsWith("Cup landing table", StringComparison.OrdinalIgnoreCase)) continue;
                var surface = top.transform.TransformPoint(top.center + Vector3.up * top.size.y * .5f);
                receiver.Place("Coaster", surface - heading * .19f, heading, bridge.gameStateManager);
                return;
            }
            // ベイク済みのコライダー名が異なる場合は、位置と形状から天板を探す。
            Vector3 expected = floor + heading * 1.78f;
            Ray down = new Ray(expected + Vector3.up * .95f, Vector3.down);
            foreach (var top in room.GetComponentsInChildren<BoxCollider>())
            {
                if (top.isTrigger || !top.enabled || !top.Raycast(down, out RaycastHit hit, .36f)) continue;
                if (Vector3.Dot(hit.normal, Vector3.up) < .95f) continue;
                receiver.Place("Coaster", hit.point - heading * .19f, heading, bridge.gameStateManager);
                return;
            }
            receiver.Place("HomeTable", floor + heading * .24f, heading, bridge.gameStateManager);
        }

        static Vector3 Horizontal(Vector3 value)
        {
            value.y = 0f;
            return value.sqrMagnitude > .0001f ? value.normalized : Vector3.forward;
        }

        bool Place(string resource, Vector3 position, Vector3 heading, GameStateManager state)
        {
            GameObject prefab = Resources.Load<GameObject>("CupGoalDelivery/" + resource);
            if (!prefab || !prefab.transform.Find("CupAnchor"))
            {
                Debug.LogWarning("Cup delivery resource or CupAnchor missing: " + resource, this);
                return false;
            }
            var model = Instantiate(prefab, position, Quaternion.LookRotation(heading, Vector3.up));
            SceneManager.MoveGameObjectToScene(model, gameObject.scene);
            model.transform.SetParent(transform, true);
            coaster = model.transform.Find("CupAnchor");
            owner = state;
            AddSpotlight(model.transform);
            return true;
        }

        void AddSpotlight(Transform model)
        {
            Bounds bounds = new Bounds(model.position, Vector3.zero);
            bool any = false;
            foreach (var r in model.GetComponentsInChildren<Renderer>())
            {
                if (any) bounds.Encapsulate(r.bounds); else { bounds = r.bounds; any = true; }
            }
            Vector3 top = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
            // 照明を天井のすぐ下に置き、天井がなければ天板の 1.6 m 上に置く。
            float height = 1.6f;
            if (Physics.Raycast(top + Vector3.up * .05f, Vector3.up, out RaycastHit ceiling, 4f, ~0, QueryTriggerInteraction.Ignore))
                height = Mathf.Clamp(ceiling.distance - .1f, .9f, 2.2f);
            float radius = Mathf.Max(bounds.extents.x, bounds.extents.z) + .9f;   // テーブルの周りの床まで照らす

            var go = new GameObject("GoalTableSpotlight");
            go.transform.SetParent(model, true);
            go.transform.SetPositionAndRotation(top + Vector3.up * height, Quaternion.LookRotation(Vector3.down, model.forward));
            spot = go.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.color = SpotColor;
            spot.intensity = SpotIntensity;
            spot.range = height + bounds.size.y + 2f;
            spot.spotAngle = Mathf.Clamp(2f * Mathf.Atan2(radius, height + bounds.size.y) * Mathf.Rad2Deg, 30f, 120f);
            spot.innerSpotAngle = spot.spotAngle * .5f;
            spot.shadows = LightShadows.Soft;
            spot.renderMode = LightRenderMode.ForcePixel;
        }

        void Update()
        {
            // 点滅させずに目を引くよう、明るさをゆっくり変える。
            if (spot) spot.intensity = SpotIntensity * (1f + SpotPulse * Mathf.Sin(Time.time * SpotPulseSpeed));
        }

        public static Transform FindCoaster(GameResultPresenter presenter)
        {
            if (!presenter || !presenter.StateManager) return null;
            foreach (var root in presenter.gameObject.scene.GetRootGameObjects())
                foreach (var delivery in root.GetComponentsInChildren<CupGoalDeliveryTable>())
                    if (delivery.owner == presenter.StateManager && delivery.coaster) return delivery.coaster;
            return null;
        }
    }
}
