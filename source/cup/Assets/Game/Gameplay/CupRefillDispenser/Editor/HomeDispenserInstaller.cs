using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Geometry = CupRefillDispenser.Editor.HospitalDispenserInstaller;

namespace CupRefillDispenser.Editor
{
    public static class HomeDispenserInstaller
    {
        const string LoungeStation = "RefillDispenser_RestLounge3Right";
        const string KitchenMarker = "RefillCup_KitchenTable";

        // 元の HomeChoices の部屋は、Quality シーンよりポリゴン数が少ない。
        static readonly Dictionary<string, int> BaseTriangles = new Dictionary<string, int>
        {
            { "Black", 1692 }, { "Chrome", 1836 }, { "WindowGlass", 3756 },
            { "WarmWhite", 376 }, { "Terracotta", 188 }
        };

        [MenuItem("Tools/Cup Game/Setup/Refill/Install Home Dispenser")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Install the home dispenser with Play Mode stopped.");

            Scene scene = SceneManager.GetActiveScene();
            var roots = scene.GetRootGameObjects();
            var choices = roots.SelectMany(r => r.GetComponentsInChildren<CorridorChoicesGameBridge>(true))
                .Where(b => b.isActiveAndEnabled).ToArray();
            var homes = roots.SelectMany(r => r.GetComponentsInChildren<CorridorGameBridge>(true))
                .Where(b => b.isActiveAndEnabled).ToArray();
            if (choices.Length + homes.Length != 1)
                throw new InvalidOperationException("Open a home gameplay scene with one active, configured home game bridge.");

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Install home refill dispenser");
            var createdPaths = new List<string>();
            try
            {
                bool changed = choices.Length == 1
                    ? InstallLounge(choices[0], createdPaths)
                    : InstallTable(homes[0]);
                if (changed)
                {
                    AssetDatabase.SaveAssets();
                    EditorSceneManager.MarkSceneDirty(scene);
                }
                Undo.CollapseUndoOperations(undoGroup);
                Debug.Log(changed ? "Installed home refill visuals. Save the active scene." : "The home refill visuals are already installed.");
            }
            catch
            {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(undoGroup);
                foreach (string path in createdPaths) AssetDatabase.DeleteAsset(path);
                throw;
            }
        }

        static bool InstallLounge(CorridorChoicesGameBridge bridge, List<string> createdPaths)
        {
            if (!bridge.stage || !bridge.refill || bridge.stage.refill != bridge.refill ||
                !bridge.refill.transform.IsChildOf(bridge.stage.transform))
                throw new InvalidOperationException("Could not resolve the home stage's active refill point.");

            Transform stage = bridge.stage.transform;
            var room = Geometry.RequireChild(stage, "Architecture and furniture/RestLounge3Right");
            var box = Geometry.RequireChild(stage, "Architectural colliders/RestLounge3Right_Water dispenser").GetComponent<BoxCollider>();
            if (!room.gameObject.activeInHierarchy || !box || !box.enabled || !box.gameObject.activeInHierarchy)
                throw new InvalidOperationException("The lounge dispenser geometry or collider is inactive.");
            Vector3 foot = box.transform.TransformPoint(box.center - Vector3.up * (box.size.y * .5f));
            if (Vector3.ProjectOnPlane(bridge.dispenserPoint - foot, Vector3.up).sqrMagnitude > .05f * .05f)
                throw new InvalidOperationException("The bridge's dispenser point does not match the lounge dispenser collider.");
            Vector3 floor = stage.InverseTransformPoint(foot);
            Vector3 forward = Vector3.ProjectOnPlane(stage.InverseTransformPoint(bridge.refill.transform.position) - floor, Vector3.up);
            if (forward.sqrMagnitude < .0001f)
                throw new InvalidOperationException("The lounge dispenser and the player's service position coincide.");

            var shell = Geometry.RequireChild(room, "WarmWhite").GetComponent<MeshFilter>();
            if (!shell || !shell.sharedMesh || shell.sharedMesh.subMeshCount != 1)
                throw new InvalidOperationException("Missing the original dispenser mesh in the home lounge.");
            // このレンダラーは元の給水台のアイボリーの外装だけを含む。設置後も（無効のまま）シーンに残し、
            // 再適用時にどちらのシーンかを見分けるのに使う。
            bool quality = shell.sharedMesh.GetIndexCount(0) == (uint)(Geometry.DispenserTriangles["WarmWhite"] * 3);
            var expected = quality ? Geometry.DispenserTriangles : BaseTriangles;
            string group = quality ? "HomeChoicesQuality_Lounge" : "HomeChoices_Lounge";
            var parts = new List<Geometry.Part>();
            foreach (var item in expected)
            {
                var part = Geometry.PlanPart(Geometry.RequireChild(room, item.Key), item.Value, box, group);
                if (part != null) parts.Add(part);
            }

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Geometry.ModelPath);
            if (!model) throw new InvalidOperationException("Missing dispenser model at " + Geometry.ModelPath);
            var station = stage.Find(LoungeStation);
            bool created = !station;
            if (created)
            {
                float height = Vector3.Distance(floor, stage.InverseTransformPoint(box.transform.TransformPoint(box.center + Vector3.up * box.size.y * .5f)));
                station = Geometry.PlaceModel(stage, LoungeStation, model, floor, forward, height);
            }
            else if (!station.GetComponent<HomeRefillGlassMarker>() || !station.GetComponentsInChildren<Transform>(true)
                .Any(t => PrefabUtility.GetCorrespondingObjectFromOriginalSource(t.gameObject) == model))
                throw new InvalidOperationException("An unrelated object occupies the home dispenser's name.");
            var top = Geometry.Anchor(station, "TopAnchor");
            bool bound = Bind(station, bridge, null, bridge.refill.transform, top);
            foreach (var part in parts) Geometry.ApplyPart(part, createdPaths);
            Selection.activeGameObject = station.gameObject;
            return created || bound || parts.Count != 0;
        }

        static bool InstallTable(CorridorGameBridge bridge)
        {
            var table = bridge.refillTableCollider;
            if (!bridge.refill || !table || !table.enabled || !table.gameObject.activeInHierarchy ||
                table.gameObject.scene != bridge.gameObject.scene || bridge.refill.gameObject.scene != bridge.gameObject.scene)
                throw new InvalidOperationException("The home's configured refill table or service point is missing.");

            // Main では給水テーブルの上に容器がある。コライダーは近づく経路にも使うので変えず、
            // 目印だけを容器の真上に置く。
            Bounds surface = table.bounds;
            Vector3 top = new Vector3(surface.center.x, surface.max.y, surface.center.z);
            Transform group = table.transform.parent;
            if (group && bridge.refill.transform.IsChildOf(group))
            {
                Transform liquid = group.Find("Model/Water");
                Transform shell = group.Find("Model/Glass");
                var water = liquid ? liquid.GetComponent<Renderer>() : null;
                var glass = shell ? shell.GetComponent<Renderer>() : null;
                if (water && water.enabled && water.gameObject.activeInHierarchy)
                {
                    top.x = water.bounds.center.x;
                    top.z = water.bounds.center.z;
                    top.y = Mathf.Max(top.y, water.bounds.max.y);
                    if (glass && glass.enabled && glass.gameObject.activeInHierarchy) top.y = Mathf.Max(top.y, glass.bounds.max.y);
                }
            }

            var station = table.transform.Find(KitchenMarker);
            bool created = !station;
            if (created)
            {
                var go = new GameObject(KitchenMarker);
                Undo.RegisterCreatedObjectUndo(go, "Create kitchen refill marker");
                station = go.transform;
                Undo.SetTransformParent(station, table.transform, "Parent kitchen refill marker");
            }
            else if (!station.GetComponent<HomeRefillGlassMarker>())
                throw new InvalidOperationException("An unrelated object occupies the kitchen refill marker's name.");
            bool moved = (station.position - top).sqrMagnitude > .000001f;
            if (moved)
            {
                Undo.RecordObject(station, "Place marker above the kitchen refill table");
                station.position = top;
                Geometry.PersistOverride(station);
            }
            bool bound = Bind(station, null, bridge, bridge.refill.transform, station);
            Selection.activeGameObject = station.gameObject;
            return created || moved || bound;
        }

        static bool Bind(Transform station, CorridorChoicesGameBridge choices, CorridorGameBridge home, Transform refill, Transform top)
        {
            var marker = station.GetComponent<HomeRefillGlassMarker>();
            bool created = !marker;
            if (created) marker = Undo.AddComponent<HomeRefillGlassMarker>(station.gameObject);
            var player = choices ? choices.player : home.player;
            var cup = player ? player.GetComponentInChildren<CupController>(true) : null;
            bool changed = created || marker.choicesBridge != choices || marker.homeBridge != home ||
                marker.refillPoint != refill || marker.topAnchor != top || marker.cupController != cup;
            if (changed)
            {
                Undo.RecordObject(marker, "Bind the home refill marker");
                marker.choicesBridge = choices;
                marker.homeBridge = home;
                marker.refillPoint = refill;
                marker.topAnchor = top;
                marker.cupController = cup;
                Geometry.PersistOverride(marker);
            }
            if (!station.GetComponent<HomeAutoRefill>())
            {
                Undo.AddComponent<HomeAutoRefill>(station.gameObject);
                changed = true;
            }
            // 病院ステージと同じ給水音を、給水1回につき1回鳴らす。
            var autoRefill = station.GetComponent<HomeAutoRefill>();
            if (autoRefill != null && autoRefill.serveClip == null)
            {
                Undo.RecordObject(autoRefill, "Refill sound");
                autoRefill.serveClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Game/Stages/Hospital/CorridorHospital/Audio/Refill.wav");
                Geometry.PersistOverride(autoRefill);
                changed = autoRefill.serveClip != null || changed;
            }
            return changed;
        }
    }
}
