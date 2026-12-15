using System;
using System.Collections.Generic;
using System.Linq;
using CorridorHospital;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CupRefillDispenser.Editor
{
    public static class HospitalDispenserInstaller
    {
        internal const string ModelPath = "Assets/Game/Gameplay/CupRefillDispenser/Model/RefillDispenser.fbx";
        const string Generated = "Assets/Game/Gameplay/CupRefillDispenser/Generated";
        const string StationName = "RefillDispenser_FamilyLounge";

        // 元のグループは部屋全体を含む。数は各メッシュのインデックスから測った値。
        // Water マテリアルは、棚の上の別のグラスに属している。
        internal static readonly Dictionary<string, int> DispenserTriangles = new Dictionary<string, int>
        {
            { "Black", 3196 }, { "Chrome", 2236 }, { "WindowGlass", 6756 },
            { "WarmWhite", 752 }, { "Terracotta", 440 }
        };

        internal sealed class Part
        {
            public MeshFilter filter;
            public MeshRenderer renderer;
            public int[] kept;
            public string outputPath, meshName;
        }

        [MenuItem("Tools/Cup Game/Setup/Refill/Install Hospital Dispenser")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Install the hospital dispenser with Play Mode stopped.");
            Scene scene = SceneManager.GetActiveScene();
            var bridges = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<HospitalGameBridge>(true)).ToArray();
            if (bridges.Length != 1 || bridges[0].stage == null)
                throw new InvalidOperationException("Open the hospital gameplay scene with its HospitalGameBridge as the active scene.");
            var bridge = bridges[0];
            var stage = bridge.stage;
            if (stage.definitionAsset == null) throw new InvalidOperationException("The hospital stage is missing its definition.");
            var definition = HospitalDefinition.Parse(stage.definitionAsset.text);
            if (definition.refill == null) throw new InvalidOperationException("The active hospital has no refill service.");
            Vector3 center = HospitalDefinition.Vector(definition.refill.dispenserPosition);
            Vector3 service = definition.Route(definition.refill.routeId).Sample(definition.refill.distanceAlongRoute, out _);
            Vector3 forward = Vector3.ProjectOnPlane(service - center, Vector3.up);
            if (forward.sqrMagnitude < .0001f) throw new InvalidOperationException("Invalid service orientation.");
            var room = RequireChild(stage.transform, "Architecture and furniture/FamilyLounge");
            var box = RequireChild(stage.transform, "Architectural colliders/FamilyLounge_Water dispenser").GetComponent<BoxCollider>();
            if (!box) throw new InvalidOperationException("The original dispenser collider was not found.");
            var foot = stage.transform.InverseTransformPoint(box.transform.TransformPoint(box.center - Vector3.up * box.size.y * .5f));
            if (Vector3.Distance(center, foot) > .03f)
                throw new InvalidOperationException("The refill point and the authored dispenser are in different locations. Check this hospital layout.");
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (!model) throw new InvalidOperationException("The new dispenser model is missing at " + ModelPath);
            Anchor(model.transform, "FrontAnchor"); Anchor(model.transform, "BackAnchor"); Anchor(model.transform, "TopAnchor");
            var existing = stage.transform.Find(StationName);
            if (existing != null && (!existing.GetComponent<HospitalRefillGlassMarker>() ||
                !existing.GetComponentsInChildren<Transform>(true).Any(t => PrefabUtility.GetCorrespondingObjectFromOriginalSource(t.gameObject) == model)))
                throw new InvalidOperationException("A different object already uses the new dispenser's name.");

            var parts = new List<Part>();
            foreach (var pair in DispenserTriangles)
            {
                var part = PlanPart(RequireChild(room, pair.Key), pair.Value, box);
                if (part != null) parts.Add(part);
            }
            // 手動で無効にした効果はそのままにし、失われたシーン参照だけを再適用時に直す。
            var existingMarker = existing != null ? existing.GetComponent<HospitalRefillGlassMarker>() : null;
            var expectedTop = existing != null ? Anchor(existing, "TopAnchor") : null;
            bool repairReferences = existingMarker != null && (existingMarker.bridge != bridge || existingMarker.topAnchor != expectedTop);
            if (existing != null && parts.Count == 0 && !repairReferences)
            {
                Selection.activeGameObject = existing.gameObject;
                Debug.Log("The FamilyLounge dispenser and its glass marker are already installed.", existing);
                return;
            }

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Install hospital refill dispenser");
            var createdPaths = new List<string>();
            try
            {
                Transform station = existing;
                if (station == null)
                {
                    station = PlaceModel(stage.transform, StationName, model, center, forward, box.size.y);
                    var marker = Undo.AddComponent<HospitalRefillGlassMarker>(station.gameObject);
                    SetMarkerReferences(marker, bridge, Anchor(station, "TopAnchor"));
                }
                if (repairReferences) SetMarkerReferences(existingMarker, bridge, expectedTop);
                foreach (var part in parts) ApplyPart(part, createdPaths);
                AssetDatabase.SaveAssets();
                EditorSceneManager.MarkSceneDirty(scene);
                Selection.activeGameObject = station.gameObject;
                Undo.CollapseUndoOperations(group);
                Debug.Log("Installed at the hospital's FamilyLounge refill point. Save the scene to persist.", station);
            }
            catch
            {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(group);
                foreach (string path in createdPaths) AssetDatabase.DeleteAsset(path);
                throw;
            }
        }

        internal static Transform RequireChild(Transform root, string path)
        {
            var target = root.Find(path);
            if (target == null) throw new InvalidOperationException("Missing dispenser geometry: " + path);
            return target;
        }

        internal static Transform Anchor(Transform root, string name)
        {
            var matches = root.GetComponentsInChildren<Transform>(true).Where(t => t.name == name).ToArray();
            if (matches.Length != 1)
                throw new InvalidOperationException("The replacement model must contain one " + name + ".");
            return matches[0];
        }

        internal static Part PlanPart(Transform source, int expected, BoxCollider box, string group = "FamilyLounge")
        {
            var filter = source.GetComponent<MeshFilter>();
            var renderer = source.GetComponent<MeshRenderer>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null || renderer == null || !mesh.isReadable || mesh.subMeshCount != 1 ||
                mesh.GetTopology(0) != MeshTopology.Triangles)
                throw new InvalidOperationException("Unsupported mesh at " + source.name);
            string path = AssetDatabase.GetAssetPath(mesh);
            var boxBounds = new Bounds(box.center, box.size + Vector3.one * .012f);
            Matrix4x4 toBox = box.transform.worldToLocalMatrix * source.localToWorldMatrix;
            var points = mesh.vertices;
            var inside = new bool[points.Length];
            for (int i = 0; i < points.Length; i++) inside[i] = boxBounds.Contains(toBox.MultiplyPoint3x4(points[i]));
            var indices = mesh.GetTriangles(0);
            var kept = new List<int>(indices.Length);
            int removed = 0;
            for (int i = 0; i < indices.Length; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                if (inside[a] && inside[b] && inside[c]) { removed++; continue; }
                if (inside[a] || inside[b] || inside[c])
                    throw new InvalidOperationException("A triangle crosses the old dispenser boundary in " + source.name + ". No scene edits applied.");
                kept.Add(a); kept.Add(b); kept.Add(c);
            }
            string prefix = Generated + "/" + group + "_" + source.name + "_";
            if (removed == 0 && path.StartsWith(prefix, StringComparison.Ordinal)) return null;
            if (removed != expected)
                throw new InvalidOperationException("Local geometry differs at " + source.name +
                    ". Expected " + expected + " old dispenser triangles; found " + removed + ". No scene edits applied.");
            if (kept.Count == 0 && !renderer.enabled) return null;
            return new Part { filter = filter, renderer = renderer, kept = kept.ToArray(),
                outputPath = prefix + AssetDatabase.GetAssetDependencyHash(path) + ".asset",
                meshName = group + "_" + source.name + "_without_dispenser" };
        }

        internal static void ApplyPart(Part part, List<string> createdPaths)
        {
            if (part.kept.Length == 0)
            {
                Undo.RecordObject(part.renderer, "Hide original dispenser parts");
                part.renderer.enabled = false;
                PersistOverride(part.renderer);
                return;
            }
            if (!AssetDatabase.IsValidFolder(Generated))
                AssetDatabase.CreateFolder("Assets/Game/Gameplay/CupRefillDispenser", "Generated");
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(part.outputPath);
            if (mesh == null)
            {
                if (AssetDatabase.LoadMainAssetAtPath(part.outputPath) != null)
                    throw new InvalidOperationException("An unrelated asset occupies " + part.outputPath);
                mesh = UnityEngine.Object.Instantiate(part.filter.sharedMesh);
                mesh.name = part.meshName;
                // 複製なので、頂点チャンネル・UV2/ライトマップ・マテリアル・頂点の並びは保たれる。
                mesh.SetTriangles(part.kept, 0, false);
                AssetDatabase.CreateAsset(mesh, part.outputPath);
                createdPaths.Add(part.outputPath);
            }
            else if (!mesh.isReadable || mesh.subMeshCount != 1 || mesh.vertexCount != part.filter.sharedMesh.vertexCount ||
                !mesh.GetTriangles(0).SequenceEqual(part.kept))
                throw new InvalidOperationException("Existing generated mesh differs from the expected geometry: " + part.outputPath);
            Undo.RecordObject(part.filter, "Replace room mesh reference");
            part.filter.sharedMesh = mesh;
            PersistOverride(part.filter);
        }

        internal static void PersistOverride(UnityEngine.Object obj)
        {
            PrefabUtility.RecordPrefabInstancePropertyModifications(obj);
            EditorUtility.SetDirty(obj);
        }

        internal static Transform PlaceModel(Transform parent, string stationName, GameObject model, Vector3 floor, Vector3 forward, float height)
        {
            var go = new GameObject(stationName);
            Undo.RegisterCreatedObjectUndo(go, "Create refill dispenser");
            var station = go.transform;
            Undo.SetTransformParent(station, parent, "Parent refill dispenser");
            Undo.RecordObject(station, "Position refill dispenser");
            station.localPosition = floor;
            station.localRotation = Quaternion.LookRotation(forward, Vector3.up);
            station.localScale = Vector3.one;
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, station);
            if (!instance) throw new InvalidOperationException("Could not instantiate the replacement model.");
            Undo.RegisterCreatedObjectUndo(instance, "Create dispenser model instance");
            var art = instance.transform;
            Undo.RecordObject(art, "Fit dispenser model");
            art.localPosition = Vector3.zero;
            Vector3 modelFront = station.InverseTransformPoint(Anchor(art, "FrontAnchor").position)
                - station.InverseTransformPoint(Anchor(art, "BackAnchor").position);
            modelFront.y = 0f;
            if (modelFront.sqrMagnitude < .00000001f) throw new InvalidOperationException("Invalid model orientation anchors.");
            art.localRotation = Quaternion.AngleAxis(Vector3.SignedAngle(modelFront, Vector3.forward, Vector3.up), Vector3.up) * art.localRotation;
            Bounds bounds = LocalBounds(station, art);
            if (bounds.size.y < .000001f) throw new InvalidOperationException("The imported model has no height.");
            art.localScale *= height / bounds.size.y;
            bounds = LocalBounds(station, art);
            if (bounds.size.x < .45f || bounds.size.x > .73f || bounds.size.z < .36f || bounds.size.z > .69f)
                throw new InvalidOperationException("Unexpected model proportions. Inspect the FBX orientation and unit settings.");
            art.localPosition += new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);
            PersistOverride(art);
            return station;
        }

        static void SetMarkerReferences(HospitalRefillGlassMarker marker, HospitalGameBridge bridge, Transform top)
        {
            Undo.RecordObject(marker, "Bind hospital dispenser marker");
            marker.bridge = bridge;
            marker.topAnchor = top;
            PersistOverride(marker);
        }

        static Bounds LocalBounds(Transform space, Transform model)
        {
            bool started = false;
            var result = new Bounds();
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Matrix4x4 toSpace = space.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                Bounds b = filter.sharedMesh.bounds;
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 p = new Vector3((corner & 1) == 0 ? b.min.x : b.max.x,
                        (corner & 2) == 0 ? b.min.y : b.max.y, (corner & 4) == 0 ? b.min.z : b.max.z);
                    p = toSpace.MultiplyPoint3x4(p);
                    if (!started) { result = new Bounds(p, Vector3.zero); started = true; }
                    else result.Encapsulate(p);
                }
            }
            if (!started) throw new InvalidOperationException("No imported mesh geometry in " + ModelPath);
            return result;
        }
    }
}
