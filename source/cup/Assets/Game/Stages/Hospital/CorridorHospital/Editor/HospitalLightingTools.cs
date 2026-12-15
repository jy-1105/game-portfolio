using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CorridorHospital.Editor
{
    [InitializeOnLoad]
    public static class HospitalLightingTools
    {
        const string PendingKey = "CorridorHospital.PendingBakeRecord";
        static double nextPoll, stoppedAt;
        static HospitalLightingTools()
        {
            Lightmapping.bakeCompleted += Completed;
            EditorApplication.update += Watch;
        }

        [MenuItem(CorridorHospitalBuilder.Menu + "2 Bake Hospital Scene (Async)")]
        public static void Bake()
        {
            Run(() =>
            {
                HospitalStage stage = ActiveStage(true); HospitalBuildRecord record = Record(stage.gameObject.scene);
                CorridorHospitalBuilder.CompatibleShader(out bool urp);
                if (Lightmapping.isRunning) throw new InvalidOperationException("A lighting bake is already running.");
                RequireOwnedData(record);
                Transform geometry = stage.transform.Find("Architecture and furniture"), lights = stage.transform.Find("Authored room lights");
                if (!geometry || !lights || !record.lightingSettings) throw new InvalidDataException("Hospital map geometry, authored lights or owned lighting settings are missing.");
                MeshRenderer[] renderers = geometry.GetComponentsInChildren<MeshRenderer>(false);
                if (renderers.Length == 0) throw new InvalidDataException("No active static geometry to bake.");
                foreach (var renderer in renderers)
                {
                    MeshFilter filter = renderer.GetComponent<MeshFilter>(); Mesh mesh = filter ? filter.sharedMesh : null;
                    if (!mesh || mesh.vertexCount == 0 || mesh.subMeshCount == 0 || mesh.GetIndexCount(0) == 0 || !mesh.HasVertexAttribute(VertexAttribute.TexCoord1)) throw new InvalidDataException("Missing mesh/lightmap UVs: " + renderer.name);
                    if ((GameObjectUtility.GetStaticEditorFlags(renderer.gameObject) & StaticEditorFlags.ContributeGI) == 0 || renderer.receiveGI != ReceiveGI.Lightmaps) throw new InvalidDataException("Static GI flags were changed: " + renderer.name);
                }
                record.lightingSettings.autoGenerate = false;
                Lightmapping.SetLightingSettingsForScene(stage.gameObject.scene, record.lightingSettings);
                foreach (Light light in lights.GetComponentsInChildren<Light>(true))
                {
                    light.enabled = true; light.lightmapBakeType = LightmapBakeType.Baked; light.shadows = LightShadows.Soft; light.shadowRadius = .2f; light.shadowStrength = 1f;
                    EditorUtility.SetDirty(light); if (PrefabUtility.IsPartOfPrefabInstance(light)) PrefabUtility.RecordPrefabInstancePropertyModifications(light);
                }
                record.bakeAttempted = true; record.bakePending = true; record.bakeCompleted = false;
                record.status = "Starting Unity bake - completion not yet observed";
                EditorUtility.SetDirty(record); EditorUtility.SetDirty(record.lightingSettings); EditorSceneManager.MarkSceneDirty(stage.gameObject.scene); AssetDatabase.SaveAssets();
                if (!EditorSceneManager.SaveScene(stage.gameObject.scene)) { record.bakePending = false; throw new IOException("Could not save the Hospital map scene before baking."); }
                SessionState.SetString(PendingKey, AssetDatabase.GetAssetPath(record)); stoppedAt = 0;
                bool started;
                try { started = Lightmapping.BakeAsync(); }
                catch { StopTracking(record, "Bake failed to start - inspect Console"); throw; }
                if (!started) { StopTracking(record, "Unity declined the bake - inspect Console"); throw new InvalidOperationException(record.status); }
                if (record.bakePending) { record.status = "Baking - waiting for Unity bakeCompleted"; EditorUtility.SetDirty(record); AssetDatabase.SaveAssets(); }
                Debug.Log("Hospital map lighting bake STARTED. Baked lights may look dark until it completes. Completion is reported only after Unity's bakeCompleted event and generated lightmaps are observed.", stage);
            });
        }

        [MenuItem(CorridorHospitalBuilder.Menu + "3 Refresh Reflection Captures")]
        public static void RefreshReflectionCaptures()
        {
            Run(() =>
            {
                HospitalStage stage = ActiveStage(false); HospitalBuildRecord record = Record(stage.gameObject.scene);
                if (Lightmapping.isRunning || record.bakePending || !record.bakeCompleted || !HasLightmaps()) throw new InvalidOperationException("Complete the Hospital map lightmap bake before capturing reflections.");
                RequireOwnedData(record);
                string folder = record.assetFolder + "/Reflections"; CorridorHospitalBuilder.EnsureFolder(folder);
                Transform root = stage.transform.Find("Lighting probes");
                ReflectionProbe[] probes = root ? root.GetComponentsInChildren<ReflectionProbe>(true) : new ReflectionProbe[0];
                for (int i = 0; i < probes.Length; i++)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("Hospital map reflections", probes[i].name, (float)i / probes.Length)) break;
                    string path = folder + "/Room_" + i.ToString("D2") + ".exr";
                    if (!Lightmapping.BakeReflectionProbe(probes[i], path)) throw new IOException("Reflection bake failed: " + probes[i].name);
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                    Texture texture = AssetDatabase.LoadAssetAtPath<Texture>(path); if (!texture) throw new IOException("Reflection texture was not imported: " + path);
                    probes[i].bakedTexture = texture; EditorUtility.SetDirty(probes[i]);
                }
                record.reflectionCount = probes.Count(p => p.bakedTexture);
                record.status = "Lightmaps completed; reflection captures " + record.reflectionCount + "/" + probes.Length;
                EditorUtility.SetDirty(record); EditorSceneManager.MarkSceneDirty(stage.gameObject.scene); AssetDatabase.SaveAssets();
                Debug.Log(record.status + ". Save the scene and compare actual Game view pixels.", stage);
            });
        }

        [MenuItem(CorridorHospitalBuilder.Menu + "4 Lighting Status")]
        public static void Status()
        {
            Run(() =>
            {
                HospitalStage stage = ActiveStage(false); HospitalBuildRecord record = Record(stage.gameObject.scene);
                int maps = LightmapSettings.lightmaps.Count(m => m != null && m.lightmapColor);
                int probes = LightmapSettings.lightProbes ? LightmapSettings.lightProbes.count : 0;
                int reflections = stage.GetComponentsInChildren<ReflectionProbe>(true).Count(p => p.bakedTexture);
                string text = record.status + "\nScene: " + stage.gameObject.scene.path + "\nActual lightmaps: " + maps + "\nBaked light probes: " + probes + "\nReflection captures: " + reflections
                    + "\nColor space: " + QualitySettings.activeColorSpace + " (unchanged)\n\nThe generated scene initially uses realtime preview lighting. Actual Unity baking and Game view inspection are required for final quality.";
                Debug.Log(text, stage); EditorUtility.DisplayDialog("Hospital map lighting", text, "OK");
            });
        }

        [MenuItem(CorridorHospitalBuilder.Menu + "5 Cancel Hospital Bake")]
        public static void Cancel()
        {
            Run(() =>
            {
                HospitalBuildRecord record = Pending();
                if (!record || !record.bakePending) throw new InvalidOperationException("No Hospital map-owned bake is being tracked. Other bakes are left untouched.");
                if (SceneManager.sceneCount != 1 || SceneManager.GetActiveScene().path != record.scenePath)
                    throw new InvalidOperationException("The scene context changed. No running bake was cancelled; use Unity's Lighting window to inspect the current bake.");
                StopTracking(record, "Bake cancelled; no completion claimed. Run menu 2 again to finish lighting.");
                if (Lightmapping.isRunning) Lightmapping.Cancel();
                Debug.Log(record.status, record);
            });
        }
        [MenuItem(CorridorHospitalBuilder.Menu + "6 Restore Realtime Preview")]
        public static void RestoreRealtimePreview()
        {
            Run(() =>
            {
                HospitalStage stage = ActiveStage(false); HospitalBuildRecord record = Record(stage.gameObject.scene);
                if (Lightmapping.isRunning) throw new InvalidOperationException("Finish or cancel the bake before restoring preview lighting.");
                RequireOwnedData(record);
                Transform lights = stage.transform.Find("Authored room lights"), geometry = stage.transform.Find("Architecture and furniture");
                if (!lights || !geometry) throw new InvalidDataException("The authored Hospital map light/geometry hierarchy is missing.");
                CorridorHospitalBuilder.ConfigurePreviewLights(lights);
                foreach (Light light in lights.GetComponentsInChildren<Light>(true))
                {
                    EditorUtility.SetDirty(light);
                    if (PrefabUtility.IsPartOfPrefabInstance(light)) PrefabUtility.RecordPrefabInstancePropertyModifications(light);
                }
                // シーンからの参照だけを外し、生成したライティングのファイルは消さない。
                foreach (MeshRenderer renderer in geometry.GetComponentsInChildren<MeshRenderer>(true))
                { renderer.lightmapIndex = -1; renderer.lightmapScaleOffset = new Vector4(1, 1, 0, 0); EditorUtility.SetDirty(renderer); }
                Lightmapping.lightingDataAsset = null; LightmapSettings.lightmaps = new LightmapData[0];
                record.bakeCompleted = false;
                StopTracking(record, "Realtime preview restored; generated bake files retained. Run menu 2 for final baked lighting.");
                EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
                Debug.Log(record.status + " Save the scene.", stage);
            });
        }
        static HospitalStage ActiveStage(bool requireClean)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null) throw new InvalidOperationException("Use these commands in Edit Mode in a normal scene.");
            if (SceneManager.sceneCount != 1) throw new InvalidOperationException("Open only the generated Hospital map demo scene. Baking can affect every loaded scene; no other scenes will be closed automatically.");
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(scene.path)) throw new InvalidOperationException("Open and save the generated Hospital map scene first.");
            if (requireClean && scene.isDirty) throw new InvalidOperationException("Save your Hospital map scene changes before starting the bake.");
            var stages = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<HospitalStage>(true)).ToArray();
            if (stages.Length != 1) throw new InvalidOperationException("The active scene must contain exactly one HospitalStage environment. No selection of the old map is required.");
            return stages[0];
        }
        static HospitalBuildRecord Record(Scene scene)
        {
            var records = AssetDatabase.FindAssets("t:HospitalBuildRecord", new[] { "Assets" }).Select(g => AssetDatabase.LoadAssetAtPath<HospitalBuildRecord>(AssetDatabase.GUIDToAssetPath(g))).Where(r => r && r.scenePath == scene.path).ToArray();
            if (records.Length != 1) throw new InvalidOperationException("This is not the original generated Hospital map demo scene. For an integrated gameplay scene or renamed copy, use Unity's Lighting workflow with its own backup and lighting data.");
            return records[0];
        }
        static void RequireOwnedData(HospitalBuildRecord record)
        {
            LightingDataAsset current = Lightmapping.lightingDataAsset;
            if (current && current != record.ownedLightingData && !AssetDatabase.GetAssetPath(current).StartsWith(record.assetFolder + "/", StringComparison.Ordinal))
                throw new InvalidOperationException("This scene references lighting data outside its generated Hospital map folder. Automatic baking is blocked to preserve that data.");
            if (!current && HasLightmaps() && !record.bakeAttempted) throw new InvalidOperationException("Existing lightmaps have unknown ownership. Back up and resolve the lighting data before baking.");
        }
        static bool HasLightmaps() { return LightmapSettings.lightmaps.Any(m => m != null && m.lightmapColor); }
        static HospitalBuildRecord Pending()
        { string path = SessionState.GetString(PendingKey, ""); return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<HospitalBuildRecord>(path); }
        static void Completed()
        {
            var record = Pending(); if (!record || !record.bakePending) return;
            try
            {
                Scene scene = SceneManager.GetActiveScene();
                if (SceneManager.sceneCount != 1 || scene.path != record.scenePath) { StopTracking(record, "Bake ended in a changed scene context; completion not verified"); return; }
                var stage = ActiveStage(false);
                record.lightmapCount = LightmapSettings.lightmaps.Count(m => m != null && m.lightmapColor);
                record.probeCount = LightmapSettings.lightProbes ? LightmapSettings.lightProbes.count : 0;
                record.reflectionCount = stage.GetComponentsInChildren<ReflectionProbe>(true).Count(p => p.bakedTexture);
                record.ownedLightingData = Lightmapping.lightingDataAsset;
                bool rendererAssigned = stage.GetComponentsInChildren<MeshRenderer>(false).Any(r => r.lightmapIndex >= 0 && r.lightmapIndex < record.lightmapCount);
                record.bakeCompleted = record.lightmapCount > 0 && rendererAssigned && record.ownedLightingData;
                StopTracking(record, record.bakeCompleted ? "Unity bakeCompleted observed: " + record.lightmapCount + " lightmaps, " + record.probeCount + " probes, " + record.reflectionCount + " reflection captures. Save and inspect Game view." : "Unity bakeCompleted fired but lightmap output is incomplete; inspect Console and Lighting window.");
                EditorSceneManager.MarkSceneDirty(scene);
                Debug.Log(record.status, stage);
            }
            catch (Exception error) { StopTracking(record, "Could not verify bake completion: " + error.Message); Debug.LogException(error); }
        }
        static void Watch()
        {
            if (EditorApplication.timeSinceStartup < nextPoll) return; nextPoll = EditorApplication.timeSinceStartup + .5;
            var record = Pending(); if (!record || !record.bakePending) return;
            if (SceneManager.sceneCount != 1 || SceneManager.GetActiveScene().path != record.scenePath)
            { StopTracking(record, "Scene context changed; tracking ended without cancelling another scene's bake."); return; }
            if (Lightmapping.isRunning) { stoppedAt = 0; return; }
            if (stoppedAt == 0) { stoppedAt = EditorApplication.timeSinceStartup; return; }
            if (EditorApplication.timeSinceStartup - stoppedAt > 2) StopTracking(record, "Bake stopped without a verified completion event. Inspect Console, then retry menu 2.");
        }
        static void StopTracking(HospitalBuildRecord record, string status)
        {
            record.bakePending = false; record.status = status; SessionState.EraseString(PendingKey); stoppedAt = 0;
            EditorUtility.SetDirty(record); AssetDatabase.SaveAssets();
        }
        static void Run(Action action)
        {
            try { action(); }
            catch (Exception error) { Debug.LogException(error); EditorUtility.DisplayDialog("Hospital map lighting stopped", error.Message, "OK"); }
            finally { EditorUtility.ClearProgressBar(); }
        }
    }
}
