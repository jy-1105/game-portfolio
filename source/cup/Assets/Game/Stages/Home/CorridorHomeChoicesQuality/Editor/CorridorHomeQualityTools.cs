// 統合済みの CorridorHomeChoices シーンのライティングを段階的に直す。
// ゲームプレイ・形状・コライダー・マテリアル・グラフィック設定・色空間は置き換えない。
using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CorridorHomeChoicesQuality.Editor
{
    [InitializeOnLoad]
    public static class CorridorHomeQualityTools
    {
        const string Menu = "Tools/Cup Game/Environment/Home Quality/";
        const string PendingKey = "CorridorHomeQuality.PendingBake";
        const string StartedKey = "CorridorHomeQuality.BakeStart";
        const string RequiredVisualRevision = "quality_visuals_v2_lamp_clearance";
        [Serializable] class Module { public string name; public float[] bounds; }
        [Serializable] class LightSpec { public string name; public float[] position; }
        [Serializable] class Manifest { public Module[] modules; public LightSpec[] lights; }
        sealed class Room { public Module module; public Transform transform; }
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        static CorridorHomeQualityTools()
        {
            Lightmapping.bakeCompleted += OnBakeCompleted;
            EditorApplication.update += WatchBake;
        }

        [MenuItem(Menu + "0 Diagnose Selected Environment")]
        public static void DiagnoseSelectedEnvironment()
        {
            Run(() =>
            {
                GameObject root = ResolveRoot(); ValidateScene(root, false);
                TextAsset manifest = ResolveManifest(root, root.GetComponent<CorridorHomeQualityState>());
                Manifest data = ReadManifest(manifest);
                Transform geometry = Geometry(root);
                var renderers = StaticCandidates(geometry).ToArray();
                var state = root.GetComponent<CorridorHomeQualityState>();
                int uv2 = renderers.Count(r => r.GetComponent<MeshFilter>().sharedMesh.HasVertexAttribute(VertexAttribute.TexCoord1));
                int gi = renderers.Count(r => (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) != 0 && r.receiveGI == ReceiveGI.Lightmaps);
                string pipeline = GraphicsSettings.currentRenderPipeline ? GraphicsSettings.currentRenderPipeline.GetType().Name : "Built-in";
                int baked = OwnedLights(root, data).Count(l => l.lightmapBakeType == LightmapBakeType.Baked);
                int maps = LightmapSettings.lightmaps.Count(m => m != null && m.lightmapColor);
                int probes = LightmapSettings.lightProbes ? LightmapSettings.lightProbes.count : 0;
                int captures = state ? state.reflectionProbes.Count(p => p && p.bakedTexture) : 0;
                var visual = root.GetComponent<CorridorHomeVisualState>();
                bool visualsReady = VisualUpgradeIsReady(root);
                string report = "Environment: " + root.name + "\nScene: " + root.scene.path + "\nManifest: " + AssetDatabase.GetAssetPath(manifest)
                    + "\nPipeline: " + pipeline + "\nColor space: " + QualitySettings.activeColorSpace + " (reported, not changed)"
                    + "\nVisual revision: " + (visual ? visual.geometryRevision : "Original visuals") + "\nLamp-clearance upgrade: " + (visualsReady ? "Ready" : "Apply Visual Upgrade before preparing lighting")
                    + "\nActive opaque static meshes: " + renderers.Length + "\nUV2 present: " + uv2 + "\nContribute GI / Lightmaps: " + gi
                    + "\nAuthored baked lights: " + baked + "\nScene lightmaps: " + maps + "\nBaked light probes: " + probes
                    + "\nOwned reflection captures: " + captures + "\nPatch status: " + (state ? state.bakeStatus : "Not applied")
                    + "\n\nDefault repair uses baked illumination and light probes. Moving objects receive lighting but do not gain new realtime contact shadows. Existing player/user lights are preserved."
                    + "\nActual pixels must be checked in Unity Game view after a completed bake.";
                Debug.Log(report, root); EditorUtility.DisplayDialog("Corridor Home lighting diagnosis", report, "OK");
            });
        }

        [MenuItem(Menu + "2 Prepare Selected Environment")]
        public static void PrepareSelectedEnvironment()
        {
            Run(() =>
            {
                GameObject root = ResolveRoot(); ValidateScene(root, true); ValidatePipeline(); RequireVisualUpgrade(root);
                var existing = root.GetComponent<CorridorHomeQualityState>();
                TextAsset manifest = ResolveManifest(root, existing); Manifest data = ReadManifest(manifest);
                Transform geometry = Geometry(root);
                List<Room> rooms = ResolveRooms(root, geometry, data);
                MeshRenderer[] statics = StaticCandidates(geometry).ToArray();
                Light[] lights = OwnedLights(root, data).ToArray();
                if (statics.Length == 0 || lights.Length == 0) throw new InvalidOperationException("No authored static meshes or lights were found. Select the actual environment root.");
                foreach (var renderer in statics)
                {
                    Mesh mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                    if (!mesh.HasVertexAttribute(VertexAttribute.TexCoord1) && !mesh.isReadable)
                        throw new InvalidOperationException("Mesh is not readable and has no UV2: " + mesh.name + ". Prepare its lightmap UVs in its own import settings first.");
                    if (mesh.vertexCount == 0 || IndexCount(mesh) == 0 || (mesh.isReadable && mesh.HasVertexAttribute(VertexAttribute.TexCoord1) && mesh.uv2.Length != mesh.vertexCount))
                        throw new InvalidDataException("Mesh geometry or its existing UV2 data is incomplete: " + mesh.name);
                }
                Undo.IncrementCurrentGroup(); int undo = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Prepare Corridor Home lighting");
                var state = existing ? existing : root.AddComponent<CorridorHomeQualityState>();
                // 復元用の情報は、シーンの Undo とは別に残す。
                if (!state.captured) CaptureOriginal(state, manifest);
                state.manifest = manifest; state.applied = true; state.prepared = false; state.completedBake = false;
                state.bakeStatus = "Preparing - no bake has run"; EditorUtility.SetDirty(state);
                try
                {
                    // GI フラグを付ける前に専用の OnDemand 設定へ切り替え、自動生成で中途半端なベイクが始まらないようにする。
                    ConfigureLightingSettings(state);
                    string meshes = EnsureChildFolder(state.assetFolder, "Meshes");
                    for (int i = 0; i < statics.Length; i++)
                    {
                        if (EditorUtility.DisplayCancelableProgressBar("Prepare lighting", "UV2 copy: " + statics[i].name, (float)i / statics.Length))
                            throw new OperationCanceledException("Preparation cancelled.");
                        PrepareStatic(state, statics[i], meshes);
                    }
                    foreach (var renderer in root.GetComponentsInChildren<Renderer>(false))
                        if (renderer is SkinnedMeshRenderer || IsDynamic(renderer.transform, root.transform)) PrepareDynamic(state, renderer);
                    foreach (var light in lights)
                    {
                        if (!state.lights.Any(s => s.light == light)) state.lights.Add(new CorridorHomeQualityState.LightBackup { light = light, bakeType = (int)light.lightmapBakeType, shadows = (int)light.shadows, shadowRadius = light.shadowRadius });
                        Undo.RecordObject(light, "Bake authored light");
                        light.lightmapBakeType = LightmapBakeType.Baked;
                        light.shadows = LightShadows.Soft; light.shadowRadius = .2f;
                        Changed(light);
                    }
                    foreach (var budget in Budgets(root))
                    {
                        if (!state.budgets.Any(s => s.component == budget)) state.budgets.Add(new CorridorHomeQualityState.BehaviourBackup { component = budget, enabled = budget.enabled });
                        Undo.RecordObject(budget, "Stop runtime light switching"); budget.enabled = false; Changed(budget);
                    }
                    PrepareProbes(state, rooms);
                    state.geometrySignature = GeometrySignature(root);
                    state.prepared = true; state.bakeStatus = "Prepared only - run Bake Prepared Scene";
                    EditorUtility.SetDirty(state); EditorSceneManager.MarkSceneDirty(root.scene); AssetDatabase.SaveAssets();
                    Debug.Log("Lighting prepared, NOT baked. " + statics.Length + " static renderers, " + lights.Length + " authored baked lights, " + state.lightProbeCount + " probe positions, " + state.reflectionProbes.Count + " reflection probes. Original meshes/materials/colliders/gameplay were not replaced. Save or use the explicit bake menu next.", root);
                }
                catch
                {
                    Restore(state, true);
                    state.bakeStatus = "Preparation stopped; original lighting restored. Generated copies retained.";
                    EditorUtility.SetDirty(state);
                    throw;
                }
                finally { EditorUtility.ClearProgressBar(); Undo.CollapseUndoOperations(undo); }
            });
        }

        [MenuItem(Menu + "3 Bake Prepared Scene (Async)")]
        public static void BakePreparedScene()
        {
            Run(() =>
            {
                GameObject root = ResolveRoot(); ValidateScene(root, false); ValidatePipeline();
                var state = RequirePrepared(root);
                if (state.originalHadBakedData)
                    throw new InvalidOperationException("This scene already had baked lighting before the patch. Automatic baking is blocked to avoid overwriting its original bake files. Use a separately backed-up scene/lighting dataset and Unity's Lighting workflow; preparation can still be restored safely.");
                if (GeometrySignature(root) != state.geometrySignature || !PreparedSettingsStillMatch(state))
                    throw new InvalidOperationException("Visuals, transforms, or lighting preparation changed. Save the scene and run Prepare Selected Environment again before baking.");
                var settings = state.qualityLightingSettings as LightingSettings;
                settings.autoGenerate = false; Lightmapping.SetLightingSettingsForScene(root.scene, settings);
                bool previousAttempt = state.ownedBakeAttempted;
                state.completedBake = false; state.bakeStatus = "Starting explicit asynchronous bake";
                // 開始前に所有状態を保存し、エディターの再起動や2回目のベイクの中断後も復元できるようにする。
                state.ownedBakeAttempted = true;
                EditorUtility.SetDirty(state); EditorSceneManager.MarkSceneDirty(root.scene);
                if (!EditorSceneManager.SaveScene(root.scene))
                { state.ownedBakeAttempted = previousAttempt; throw new IOException("Could not save the active target scene before baking."); }
                SetPending(state);
                bool started;
                try { started = Lightmapping.BakeAsync(); }
                catch
                {
                    ClearPending(); state.bakeStatus = "Bake start threw an error; inspect Unity Console";
                    EditorUtility.SetDirty(state); EditorSceneManager.MarkSceneDirty(root.scene); throw;
                }
                if (!started)
                {
                    ClearPending(); state.ownedBakeAttempted = previousAttempt; state.bakeStatus = "Bake did not start - inspect Unity Console";
                    EditorUtility.SetDirty(state); EditorSceneManager.MarkSceneDirty(root.scene);
                    throw new InvalidOperationException("Unity declined to start the bake. No completion is claimed.");
                }
                if (!string.IsNullOrEmpty(SessionState.GetString(PendingKey, ""))) state.bakeStatus = "Baking - waiting for Unity bakeCompleted";
                EditorUtility.SetDirty(state);
                Debug.Log("Unity lighting bake started. This is not a completion report. Watch the Lighting window and the patch status; no preview render substitutes for the Unity bake.", root);
            });
        }

        [MenuItem(Menu + "4 Refresh Owned Reflection Captures")]
        public static void RefreshOwnedReflectionCaptures()
        {
            Run(() =>
            {
                var root = ResolveRoot(); ValidateScene(root, false);
                var state = RequirePrepared(root);
                if (!state.completedBake || !LightmapSettings.lightmaps.Any(m => m != null && m.lightmapColor))
                    throw new InvalidOperationException("Complete the lighting bake first. Reflection captures should use the finished lighting.");
                if (GeometrySignature(root) != state.geometrySignature || !PreparedSettingsStillMatch(state))
                    throw new InvalidOperationException("Geometry or lighting preparation changed after baking. Prepare and bake again before capturing reflections.");
                string folder = EnsureChildFolder(state.assetFolder, "Reflections"); int completed = 0;
                try
                {
                    for (int i = 0; i < state.reflectionProbes.Count; i++)
                    {
                        var probe = state.reflectionProbes[i]; if (!probe) continue;
                        if (EditorUtility.DisplayCancelableProgressBar("Reflection captures", probe.name, (float)i / state.reflectionProbes.Count)) break;
                        string path = folder + "/Room_" + i.ToString("D2") + ".exr";
                        if (!Lightmapping.BakeReflectionProbe(probe, path)) throw new IOException("Reflection capture failed: " + probe.name);
                        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                        var texture = AssetDatabase.LoadAssetAtPath<Texture>(path);
                        if (!texture) throw new IOException("Reflection output was not imported: " + path);
                        Undo.RecordObject(probe, "Update reflection capture"); probe.bakedTexture = texture; Changed(probe); completed++;
                    }
                }
                finally { EditorUtility.ClearProgressBar(); }
                state.reflectionProbeCount = state.reflectionProbes.Count(p => p && p.bakedTexture);
                state.bakeStatus = "Lightmaps completed; reflection refresh " + completed + "/" + state.reflectionProbes.Count + " this run. Save scene.";
                EditorUtility.SetDirty(state); EditorSceneManager.MarkSceneDirty(root.scene); AssetDatabase.SaveAssets();
                Debug.Log(state.bakeStatus, root);
            });
        }

        [MenuItem(Menu + "Prepare Selected Dynamic Renderers")]
        public static void PrepareSelectedDynamicRenderers()
        {
            Run(() =>
            {
                Scene scene = SceneManager.GetActiveScene(); ValidateSingleScene(scene);
                if (Lightmapping.isRunning) throw new InvalidOperationException("Wait for the active lighting bake before changing dynamic receivers.");
                var states = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<CorridorHomeQualityState>(true)).Where(s => s.applied && s.prepared).ToArray();
                if (states.Length != 1) throw new InvalidOperationException("There must be one prepared environment in the active scene.");
                var state = states[0]; Transform geometry = Geometry(state.gameObject);
                Renderer[] targets = Selection.gameObjects.SelectMany(g => g.GetComponentsInChildren<Renderer>(false)).Distinct().Where(r => r is MeshRenderer || r is SkinnedMeshRenderer).ToArray();
                if (targets.Length == 0) throw new InvalidOperationException("Select only the existing moving cup/player/character objects to receive light probes.");
                if (targets.Any(r => r.gameObject.scene != scene || r.transform.IsChildOf(geometry)))
                    throw new InvalidOperationException("Dynamic selection includes static architecture or another scene. Select the moving cup/player only.");
                foreach (var renderer in targets) PrepareDynamic(state, renderer);
                EditorUtility.SetDirty(state); EditorSceneManager.MarkSceneDirty(scene);
                Debug.Log("Prepared " + targets.Length + " explicitly selected dynamic renderers for existing light/reflection probes. No mesh, material, collider, or controller changed.", state);
            });
        }

        [MenuItem(Menu + "Restore Original Lighting")]
        public static void RestoreOriginalLighting()
        {
            Run(() =>
            {
                var root = ResolveRoot(); ValidateScene(root, false);
                var state = root.GetComponent<CorridorHomeQualityState>();
                if (!state || !state.captured) throw new InvalidOperationException("There is no saved lighting state on this environment.");
                Restore(state, true);
                state.bakeStatus = "Original recorded lighting restored. Save scene. Generated assets retained for safety.";
                EditorUtility.SetDirty(state); EditorSceneManager.MarkSceneDirty(root.scene);
                Debug.Log(state.bakeStatus, root);
            });
        }

        [MenuItem(Menu + "Cancel This Patch Bake")]
        public static void CancelThisPatchBake()
        {
            var state = PendingState();
            if (!state) { Debug.Log("No bake started by this patch is being tracked."); return; }
            ClearPending(); Lightmapping.Cancel();
            state.completedBake = false; state.bakeStatus = "Bake cancelled; no completed output claimed"; EditorUtility.SetDirty(state);
        }

        static void CaptureOriginal(CorridorHomeQualityState state, TextAsset manifest)
        {
            string package = ResolvePackageRoot(); EnsureAssetFolder(package + "/Generated");
            state.assetFolder = CreateFolder(package + "/Generated", "Lighting_" + SafeName(state.gameObject.scene.name));
            state.backupScenePath = state.assetFolder + "/BeforeQuality.unity";
            if (!AssetDatabase.CopyAsset(state.gameObject.scene.path, state.backupScenePath)) throw new IOException("Could not save the original scene snapshot.");
            state.scenePath = state.gameObject.scene.path; state.manifest = manifest;
            Lightmapping.TryGetLightingSettings(out LightingSettings previous);
            state.originalLightingSettings = previous;
            state.originalLightingData = Lightmapping.lightingDataAsset;
            state.originalLightmapsMode = (int)LightmapSettings.lightmapsMode;
            foreach (var map in LightmapSettings.lightmaps)
                state.originalLightmaps.Add(new CorridorHomeQualityState.LightmapBackup { color = map.lightmapColor, direction = map.lightmapDir, shadowMask = map.shadowMask });
            state.originalHadBakedData = state.originalLightingData || state.originalLightmaps.Any(m => m.color)
                || (LightmapSettings.lightProbes && LightmapSettings.lightProbes.count > 0)
                || state.gameObject.scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<ReflectionProbe>(true)).Any(p => p.mode == ReflectionProbeMode.Baked && p.bakedTexture);
            foreach (var go in state.gameObject.scene.GetRootGameObjects())
                foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
                    state.originalSceneMaps.Add(new CorridorHomeQualityState.RendererMapBackup { renderer = renderer, index = renderer.lightmapIndex, scaleOffset = renderer.lightmapScaleOffset });
            state.captured = true; EditorUtility.SetDirty(state);
        }
        static CorridorHomeQualityState.RendererBackup BackupRenderer(CorridorHomeQualityState state, Renderer renderer)
        {
            var previous = state.renderers.FirstOrDefault(s => s.renderer == renderer);
            if (previous != null) return previous;
            var filter = renderer.GetComponent<MeshFilter>(); var meshRenderer = renderer as MeshRenderer;
            var record = new CorridorHomeQualityState.RendererBackup {
                renderer = renderer, filter = filter, originalMesh = filter ? filter.sharedMesh : null,
                staticFlags = (int)GameObjectUtility.GetStaticEditorFlags(renderer.gameObject),
                receiveGI = meshRenderer ? (int)meshRenderer.receiveGI : 0,
                lightProbeUsage = (int)renderer.lightProbeUsage, reflectionProbeUsage = (int)renderer.reflectionProbeUsage,
                shadowCastingMode = (int)renderer.shadowCastingMode, receiveShadows = renderer.receiveShadows,
                lightmapIndex = renderer.lightmapIndex, lightmapScaleOffset = renderer.lightmapScaleOffset
            };
            state.renderers.Add(record); return record;
        }
        static void PrepareStatic(CorridorHomeQualityState state, MeshRenderer renderer, string meshFolder)
        {
            var record = BackupRenderer(state, renderer); Mesh mesh = record.originalMesh;
            if (!record.uvMesh)
            {
                var reused = state.renderers.FirstOrDefault(s => s.originalMesh == mesh && s.uvMesh);
                if (reused != null) record.uvMesh = reused.uvMesh;
                else if (mesh.HasVertexAttribute(VertexAttribute.TexCoord1)) record.uvMesh = mesh;
                else
                {
                    var copy = UnityEngine.Object.Instantiate(mesh); copy.name = mesh.name + "_QualityUV2";
                    ulong indexCount = IndexCount(mesh);
                    // indexFormat を変えるとインデックスが消えるので、UInt16 の複製を展開用に変える前に全サブメッシュを保存する。
                    if (copy.indexFormat != IndexFormat.UInt32)
                    {
                        int count = copy.subMeshCount;
                        var indices = new int[count][]; var topology = new MeshTopology[count];
                        for (int s = 0; s < count; s++) { indices[s] = copy.GetIndices(s); topology[s] = copy.GetTopology(s); }
                        copy.indexFormat = IndexFormat.UInt32; copy.subMeshCount = count;
                        for (int s = 0; s < count; s++) copy.SetIndices(indices[s], topology[s], s, false);
                    }
                    UnwrapParam.SetDefaults(out UnwrapParam settings); settings.packMargin = 4f / 1024f;
                    if (!Unwrapping.GenerateSecondaryUVSet(copy, settings)) { UnityEngine.Object.DestroyImmediate(copy); throw new InvalidOperationException("UV2 generation failed: " + mesh.name); }
                    if (copy.vertexCount == 0 || indexCount == 0 || IndexCount(copy) != indexCount || copy.uv2.Length != copy.vertexCount)
                    { UnityEngine.Object.DestroyImmediate(copy); throw new InvalidDataException("UV2 generation did not preserve geometry or a complete UV set: " + mesh.name); }
                    copy.RecalculateTangents();
                    string path = meshFolder + "/UV2_" + Guid.NewGuid().ToString("N") + ".asset";
                    AssetDatabase.CreateAsset(copy, path);
                    if (AssetDatabase.GetAssetPath(copy) != path) throw new IOException("Could not save UV2 mesh copy: " + path);
                    record.uvMesh = copy;
                }
            }
            Undo.RecordObject(record.filter, "Assign UV2 mesh copy"); record.filter.sharedMesh = record.uvMesh; Changed(record.filter);
            Undo.RecordObject(renderer.gameObject, "Contribute GI");
            GameObjectUtility.SetStaticEditorFlags(renderer.gameObject, GameObjectUtility.GetStaticEditorFlags(renderer.gameObject) | StaticEditorFlags.ContributeGI);
            Undo.RecordObject(renderer, "Receive baked GI"); renderer.receiveGI = ReceiveGI.Lightmaps;
            renderer.receiveShadows = true; renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes; Changed(renderer);
            record.preparedStatic = true;
        }
        static void PrepareDynamic(CorridorHomeQualityState state, Renderer renderer)
        {
            if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) return;
            var record = BackupRenderer(state, renderer);
            Undo.RecordObject(renderer.gameObject, "Dynamic probe receiver");
            GameObjectUtility.SetStaticEditorFlags(renderer.gameObject, GameObjectUtility.GetStaticEditorFlags(renderer.gameObject) & ~StaticEditorFlags.ContributeGI);
            Undo.RecordObject(renderer, "Receive probes");
            if (renderer is MeshRenderer mesh) mesh.receiveGI = ReceiveGI.LightProbes;
            renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            renderer.receiveShadows = true; Changed(renderer); record.preparedStatic = false;
        }
        static void ConfigureLightingSettings(CorridorHomeQualityState state)
        {
            var settings = state.qualityLightingSettings as LightingSettings;
            if (!settings)
            {
                var original = state.originalLightingSettings as LightingSettings;
                settings = original ? UnityEngine.Object.Instantiate(original) : new LightingSettings();
                settings.name = "CorridorHome_QualityLighting";
                AssetDatabase.CreateAsset(settings, state.assetFolder + "/QualityLighting.lighting");
                state.qualityLightingSettings = settings;
            }
            Undo.RecordObject(settings, "Configure scene light bake");
            settings.autoGenerate = false; settings.bakedGI = true; settings.realtimeGI = false;
            settings.lightmapper = LightingSettings.Lightmapper.ProgressiveCPU;
            settings.lightmapResolution = 24f; settings.lightmapMaxSize = 2048; settings.lightmapPadding = 4;
            settings.directSampleCount = 64; settings.indirectSampleCount = 256; settings.environmentSampleCount = 64;
            settings.minBounces = 2; settings.maxBounces = 4;
            settings.albedoBoost = 1f; settings.indirectScale = 1f;
            settings.ao = true; settings.aoMaxDistance = .45f; settings.aoExponentDirect = 0f; settings.aoExponentIndirect = .35f;
            settings.directionalityMode = LightmapsMode.CombinedDirectional;
            EditorUtility.SetDirty(settings); Lightmapping.SetLightingSettingsForScene(state.gameObject.scene, settings);
        }

        static void PrepareProbes(CorridorHomeQualityState state, List<Room> rooms)
        {
            if (state.ownedProbeRoot) Undo.DestroyObjectImmediate(state.ownedProbeRoot);
            var container = new GameObject("Quality lighting probes (owned by patch)");
            Undo.RegisterCreatedObjectUndo(container, "Add light and reflection probes");
            container.transform.SetParent(state.transform, false); state.ownedProbeRoot = container;
            var group = Undo.AddComponent<LightProbeGroup>(container);
            var positions = new List<Vector3>(); var keys = new HashSet<string>();
            Collider[] colliders = state.GetComponentsInChildren<Collider>(false).Where(c => c.enabled && !c.isTrigger && !c.GetComponentInParent<Rigidbody>() && (c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (c is MeshCollider && ((MeshCollider)c).convex))).ToArray();
            Physics.SyncTransforms(); state.reflectionProbes.Clear();
            foreach (var room in rooms)
            {
                // Utility は閉じた建物の空間で、遊べる部屋ではない。形状はベイクするが、黒いプローブが漏れないよう除く。
                if (room.module.name.StartsWith("Utility", StringComparison.Ordinal)) continue;
                float[] b = room.module.bounds;
                float minX = b[0] + .45f, maxX = b[1] - .45f, minZ = b[2] + .45f, maxZ = b[3] - .45f;
                if (maxX <= minX || maxZ <= minZ) continue;
                int nx = Mathf.Max(2, Mathf.CeilToInt((maxX - minX) / 2f) + 1);
                int nz = Mathf.Max(2, Mathf.CeilToInt((maxZ - minZ) / 2f) + 1);
                foreach (float height in new[] { .45f, 1.4f, 2.25f })
                    for (int x = 0; x < nx; x++) for (int z = 0; z < nz; z++)
                    {
                        Vector3 local = new Vector3(Mathf.Lerp(minX, maxX, (float)x / (nx - 1)), height, Mathf.Lerp(minZ, maxZ, (float)z / (nz - 1)));
                        Vector3 world = state.transform.TransformPoint(local);
                        if (Occupied(world, colliders, .12f * state.transform.lossyScale.x)) continue;
                        string key = Mathf.RoundToInt(world.x * 50f) + ":" + Mathf.RoundToInt(world.y * 50f) + ":" + Mathf.RoundToInt(world.z * 50f);
                        if (keys.Add(key)) positions.Add(container.transform.InverseTransformPoint(world));
                    }
                Vector3 capture = new Vector3((minX + maxX) * .5f, 1.5f, (minZ + maxZ) * .5f);
                if (Occupied(state.transform.TransformPoint(capture), colliders, .18f * state.transform.lossyScale.x))
                {
                    bool found = false;
                    for (int x = 0; x < nx && !found; x++) for (int z = 0; z < nz && !found; z++)
                    {
                        Vector3 test = new Vector3(Mathf.Lerp(minX, maxX, (float)x / (nx - 1)), 1.5f, Mathf.Lerp(minZ, maxZ, (float)z / (nz - 1)));
                        if (!Occupied(state.transform.TransformPoint(test), colliders, .18f * state.transform.lossyScale.x)) { capture = test; found = true; }
                    }
                    if (!found) continue;
                }
                var go = new GameObject("Reflection - " + room.module.name); Undo.RegisterCreatedObjectUndo(go, "Add room reflection probe");
                go.transform.SetParent(container.transform, false);
                go.transform.position = state.transform.TransformPoint(capture); go.transform.rotation = Quaternion.identity;
                float scale = state.transform.lossyScale.x; go.transform.localScale = Vector3.one / scale;
                Bounds bounds = WorldRoomBounds(state.transform, b);
                var probe = Undo.AddComponent<ReflectionProbe>(go); probe.mode = ReflectionProbeMode.Baked;
                probe.boxProjection = true; probe.center = bounds.center - go.transform.position; probe.size = bounds.size;
                probe.blendDistance = .25f * scale; probe.resolution = (b[1] - b[0]) * (b[3] - b[2]) > 12f ? 256 : 128;
                probe.nearClipPlane = .1f; probe.farClipPlane = 30f * scale; probe.hdr = true;
                probe.clearFlags = ReflectionProbeClearFlags.Skybox; probe.cullingMask = ~0; probe.intensity = 1f;
                state.reflectionProbes.Add(probe);
            }
            if (positions.Count < 4) throw new InvalidOperationException("No safe room probe volume was found. The manifest may no longer match the current environment/colliders.");
            group.probePositions = positions.ToArray(); EditorUtility.SetDirty(group);
            state.lightProbeCount = positions.Count; state.reflectionProbeCount = 0;
        }
        static bool Occupied(Vector3 point, Collider[] colliders, float margin)
        { foreach (var collider in colliders) if ((collider.ClosestPoint(point) - point).sqrMagnitude < margin * margin) return true; return false; }
        static Bounds WorldRoomBounds(Transform root, float[] b)
        {
            Bounds result = new Bounds(root.TransformPoint(new Vector3(b[0], .1f, b[2])), Vector3.zero);
            foreach (float x in new[] { b[0], b[1] }) foreach (float y in new[] { .1f, 2.6f }) foreach (float z in new[] { b[2], b[3] }) result.Encapsulate(root.TransformPoint(new Vector3(x, y, z)));
            return result;
        }

        static void Restore(CorridorHomeQualityState state, bool clearOwnedBake)
        {
            if (clearOwnedBake && state.ownedBakeAttempted && !state.originalHadBakedData) Lightmapping.Clear();
            foreach (var record in state.renderers)
            {
                if (!record.renderer) continue;
                if (record.filter && (record.filter.sharedMesh == record.uvMesh || record.filter.sharedMesh == record.originalMesh))
                { Undo.RecordObject(record.filter, "Restore original mesh"); record.filter.sharedMesh = record.originalMesh; Changed(record.filter); }
                Undo.RecordObject(record.renderer.gameObject, "Restore GI flags"); GameObjectUtility.SetStaticEditorFlags(record.renderer.gameObject, (StaticEditorFlags)record.staticFlags);
                Undo.RecordObject(record.renderer, "Restore renderer lighting");
                if (record.renderer is MeshRenderer mesh) mesh.receiveGI = (ReceiveGI)record.receiveGI;
                record.renderer.lightProbeUsage = (LightProbeUsage)record.lightProbeUsage;
                record.renderer.reflectionProbeUsage = (ReflectionProbeUsage)record.reflectionProbeUsage;
                record.renderer.shadowCastingMode = (ShadowCastingMode)record.shadowCastingMode; record.renderer.receiveShadows = record.receiveShadows;
                record.renderer.lightmapIndex = record.lightmapIndex; record.renderer.lightmapScaleOffset = record.lightmapScaleOffset; Changed(record.renderer);
            }
            foreach (var record in state.lights) if (record.light)
            {
                Undo.RecordObject(record.light, "Restore original light"); record.light.lightmapBakeType = (LightmapBakeType)record.bakeType;
                record.light.shadows = (LightShadows)record.shadows; record.light.shadowRadius = record.shadowRadius; Changed(record.light);
            }
            foreach (var record in state.budgets) if (record.component)
            { Undo.RecordObject(record.component, "Restore light budget"); record.component.enabled = record.enabled; Changed(record.component); }
            if (state.ownedProbeRoot) Undo.DestroyObjectImmediate(state.ownedProbeRoot);
            state.ownedProbeRoot = null; state.reflectionProbes.Clear();
            Lightmapping.SetLightingSettingsForScene(state.gameObject.scene, state.originalLightingSettings as LightingSettings);
            Lightmapping.lightingDataAsset = state.originalLightingData as LightingDataAsset;
            LightmapSettings.lightmapsMode = (LightmapsMode)state.originalLightmapsMode;
            LightmapSettings.lightmaps = state.originalLightmaps.Select(m => new LightmapData { lightmapColor = m.color, lightmapDir = m.direction, shadowMask = m.shadowMask }).ToArray();
            foreach (var map in state.originalSceneMaps) if (map.renderer) { map.renderer.lightmapIndex = map.index; map.renderer.lightmapScaleOffset = map.scaleOffset; }
            state.applied = state.prepared = state.completedBake = false;
            state.ownedBakeAttempted = false;
            state.lightmapCount = state.lightProbeCount = state.reflectionProbeCount = 0;
            EditorUtility.SetDirty(state); EditorSceneManager.MarkSceneDirty(state.gameObject.scene);
        }

        static GameObject ResolveRoot()
        {
            GameObject selected = Selection.activeGameObject;
            if (!selected || EditorUtility.IsPersistent(selected)) throw new InvalidOperationException("Select the existing CorridorHomeChoices environment in the scene Hierarchy.");
            for (Transform t = selected.transform; t; t = t.parent)
                if (t.GetComponent<CorridorHomeQualityState>() || t.GetComponents<MonoBehaviour>().Any(c => c && c.GetType().FullName == "CorridorHomeChoices.CorridorStageProgress")) return t.gameObject;
            throw new InvalidOperationException("The selected object is not inside a CorridorHomeChoices environment. No scene-wide search or replacement is performed.");
        }
        static void ValidateScene(GameObject root, bool clean)
        {
            ValidateSingleScene(root.scene);
            if (Lightmapping.isRunning) throw new InvalidOperationException("A lighting bake is running. Wait for it or cancel the patch's own bake first.");
            if (clean && root.scene.isDirty) throw new InvalidOperationException("Save the current integrated scene first (Ctrl/Cmd+S), then prepare lighting.");
            Vector3 scale = root.transform.lossyScale;
            if (scale.x <= 0f || Mathf.Abs(scale.x - scale.y) > .001f || Mathf.Abs(scale.x - scale.z) > .001f || Vector3.Dot(root.transform.up, Vector3.up) < .999f)
                throw new InvalidOperationException("Automatic room probes require an upright environment with positive uniform scale. Geometry and colliders are not rescaled by this tool.");
        }
        static void ValidateSingleScene(Scene scene)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
                throw new InvalidOperationException("Run lighting tools in Edit Mode, outside Prefab Mode.");
            if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(scene.path) || scene != SceneManager.GetActiveScene())
                throw new InvalidOperationException("The selected environment must be in the active saved scene.");
            int loaded = 0;
            for (int i = 0; i < SceneManager.sceneCount; i++) if (SceneManager.GetSceneAt(i).isLoaded && !EditorSceneManager.IsPreviewScene(SceneManager.GetSceneAt(i))) loaded++;
            if (loaded != 1) throw new InvalidOperationException("Lighting bakes affect all open scenes. Close other scenes manually and leave only this saved target scene open. This tool does not unload scenes for you.");
        }
        static void ValidatePipeline()
        {
            var pipeline = GraphicsSettings.currentRenderPipeline;
            if (pipeline && pipeline.GetType().Name.IndexOf("Universal", StringComparison.OrdinalIgnoreCase) < 0)
                throw new InvalidOperationException("This lighting preparation supports Built-in and URP. It does not change your render pipeline.");
        }
        static Transform Geometry(GameObject root)
        {
            Transform geometry = root.transform.Find("Architecture and furniture");
            if (!geometry || !geometry.gameObject.activeInHierarchy) throw new InvalidOperationException("The active 'Architecture and furniture' child was not found. Apply visual changes first; inactive visual backups are deliberately excluded.");
            return geometry;
        }
        static IEnumerable<MeshRenderer> StaticCandidates(Transform geometry)
        {
            foreach (var renderer in geometry.GetComponentsInChildren<MeshRenderer>(false))
            {
                var filter = renderer.GetComponent<MeshFilter>();
                if (!renderer.enabled || !filter || !filter.sharedMesh || IsDynamic(renderer.transform, geometry)) continue;
                if (renderer.sharedMaterials.Any(m => m && m.renderQueue >= 3000)) continue;
                yield return renderer;
            }
        }
        static bool IsDynamic(Transform target, Transform stop)
        { for (Transform t = target; t; t = t.parent) { if (t.GetComponent<Rigidbody>() || t.GetComponent<Animator>() || t.GetComponent<CharacterController>()) return true; if (t == stop) break; } return false; }
        static IEnumerable<Behaviour> Budgets(GameObject root)
        { return root.GetComponentsInChildren<MonoBehaviour>(true).Where(c => c && c.GetType().FullName == "CorridorHomeChoices.CorridorLightBudget").Cast<Behaviour>(); }
        static IEnumerable<Light> OwnedLights(GameObject root, Manifest data)
        {
            var result = new HashSet<Light>();
            foreach (var budget in Budgets(root))
            {
                var property = new SerializedObject(budget).FindProperty("lights");
                if (property == null || !property.isArray) continue;
                for (int i = 0; i < property.arraySize; i++)
                { var light = property.GetArrayElementAtIndex(i).objectReferenceValue as Light; if (light && light.transform.IsChildOf(root.transform)) result.Add(light); }
            }
            if (result.Count == 0)
            {
                var names = new HashSet<string>(data.lights.Select(l => l.name));
                var holder = root.transform.Find("Warm interior lighting");
                if (holder) foreach (var light in holder.GetComponentsInChildren<Light>(true)) if (names.Contains(light.name)) result.Add(light);
            }
            return result;
        }
        static TextAsset ResolveManifest(GameObject root, CorridorHomeQualityState state)
        {
            if (state && state.manifest) return state.manifest;
            foreach (var component in root.GetComponents<MonoBehaviour>().Concat(root.GetComponentsInChildren<MonoBehaviour>(true)))
            {
                if (!component || !component.GetType().FullName.StartsWith("CorridorHomeChoices.", StringComparison.Ordinal)) continue;
                string script = AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(component));
                int index = script.LastIndexOf("/Scripts/", StringComparison.Ordinal);
                if (index < 0) continue;
                var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(script.Substring(0, index) + "/Data/CorridorHomeChoices.json");
                if (asset) return asset;
            }
            var matches = AssetDatabase.FindAssets("CorridorHomeChoices t:TextAsset", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).Where(p => p.EndsWith("/Data/CorridorHomeChoices.json", StringComparison.Ordinal)).ToArray();
            if (matches.Length == 1) return AssetDatabase.LoadAssetAtPath<TextAsset>(matches[0]);
            throw new InvalidOperationException("The matching CorridorHomeChoices data JSON could not be resolved unambiguously. Keep its original Scripts and Data folders installed, or assign the correct manifest to the quality-state component.");
        }
        static Manifest ReadManifest(TextAsset asset)
        {
            var data = JsonUtility.FromJson<Manifest>(asset.text);
            if (data == null || data.modules == null || data.modules.Length == 0 || data.lights == null) throw new InvalidDataException("The manifest has no room/light data.");
            return data;
        }
        static List<Room> ResolveRooms(GameObject root, Transform geometry, Manifest data)
        {
            var result = new List<Room>();
            foreach (var module in data.modules)
            {
                if (module.bounds == null || module.bounds.Length < 4 || module.bounds[1] <= module.bounds[0] || module.bounds[3] <= module.bounds[2]) throw new InvalidDataException("Invalid room bounds: " + module.name);
                Transform room = geometry.Find(module.name);
                if (!room || !room.gameObject.activeInHierarchy) throw new InvalidOperationException("Room geometry no longer matches the manifest: " + module.name);
                Matrix4x4 relative = root.transform.worldToLocalMatrix * room.localToWorldMatrix;
                for (int i = 0; i < 16; i++) if (Mathf.Abs(relative[i] - Matrix4x4.identity[i]) > .001f)
                    throw new InvalidOperationException("Room '" + module.name + "' was moved independently of the stage data/colliders. Automatic probe placement is stopped; update its manifest before preparing. Root translation/rotation/uniform scale is supported.");
                result.Add(new Room { module = module, transform = room });
            }
            return result;
        }
        static CorridorHomeQualityState RequirePrepared(GameObject root)
        {
            RequireVisualUpgrade(root);
            var state = root.GetComponent<CorridorHomeQualityState>();
            if (!state || !state.applied || !state.prepared || !state.qualityLightingSettings) throw new InvalidOperationException("Prepare this environment first. Prepared is not the same as baked.");
            return state;
        }
        static bool VisualUpgradeIsReady(GameObject root)
        {
            var visual = root.GetComponent<CorridorHomeVisualState>();
            return visual && visual.applied && visual.geometryRevision == RequiredVisualRevision
                && visual.upgradedVisualRoot && visual.upgradedVisualRoot.activeInHierarchy
                && visual.upgradedVisualRoot.transform == root.transform.Find("Architecture and furniture");
        }
        static void RequireVisualUpgrade(GameObject root)
        {
            if (!VisualUpgradeIsReady(root))
                throw new InvalidOperationException("Apply Visual Upgrade first. This lighting workflow requires geometry revision '" + RequiredVisualRevision + "', which moves decorative beams away from authored lamp positions. Baking the original geometry can trap point lights inside beams.");
        }
        static bool PreparedSettingsStillMatch(CorridorHomeQualityState state)
        {
            if (state.budgets.Any(s => s.component && s.component.enabled)) return false;
            if (state.lights.Any(s => s.light && s.light.lightmapBakeType != LightmapBakeType.Baked)) return false;
            foreach (var r in StaticCandidates(Geometry(state.gameObject)))
            {
                Mesh mesh = r.GetComponent<MeshFilter>().sharedMesh;
                if (r.receiveGI != ReceiveGI.Lightmaps || (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) == 0
                    || mesh.vertexCount == 0 || IndexCount(mesh) == 0 || !mesh.HasVertexAttribute(VertexAttribute.TexCoord1)
                    || (mesh.isReadable && mesh.uv2.Length != mesh.vertexCount)) return false;
            }
            return state.ownedProbeRoot && state.reflectionProbes.Count > 0;
        }
        static string GeometrySignature(GameObject root)
        {
            var text = new StringBuilder();
            foreach (var renderer in StaticCandidates(Geometry(root)).OrderBy(r => GlobalObjectId.GetGlobalObjectIdSlow(r).ToString()))
            {
                text.Append(GlobalObjectId.GetGlobalObjectIdSlow(renderer)).Append('|');
                text.Append(AssetDatabase.GetAssetPath(renderer.GetComponent<MeshFilter>().sharedMesh)).Append('|');
                Matrix4x4 matrix = renderer.localToWorldMatrix;
                for (int i = 0; i < 16; i++) text.Append(matrix[i].ToString("R", Invariant)).Append(',');
                foreach (var material in renderer.sharedMaterials) text.Append(AssetDatabase.GetAssetPath(material)).Append(';');
            }
            return Hash128.Compute(text.ToString()).ToString();
        }
        static ulong IndexCount(Mesh mesh)
        { ulong count = 0; for (int i = 0; i < mesh.subMeshCount; i++) count += mesh.GetIndexCount(i); return count; }
        static void SetPending(CorridorHomeQualityState state)
        { SessionState.SetString(PendingKey, GlobalObjectId.GetGlobalObjectIdSlow(state).ToString()); SessionState.SetFloat(StartedKey, (float)EditorApplication.timeSinceStartup); }
        static void ClearPending() { SessionState.EraseString(PendingKey); SessionState.EraseFloat(StartedKey); }
        static CorridorHomeQualityState PendingState()
        {
            string value = SessionState.GetString(PendingKey, "");
            if (string.IsNullOrEmpty(value) || !GlobalObjectId.TryParse(value, out GlobalObjectId id)) return null;
            return GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as CorridorHomeQualityState;
        }
        static void WatchBake()
        {
            if (string.IsNullOrEmpty(SessionState.GetString(PendingKey, ""))) return;
            var state = PendingState();
            if (!state) { ClearPending(); return; }
            try { ValidateSingleScene(state.gameObject.scene); }
            catch
            {
                ClearPending(); if (Lightmapping.isRunning) Lightmapping.Cancel();
                state.completedBake = false; state.bakeStatus = "Bake tracking stopped because scene/mode changed; inspect Unity output"; EditorUtility.SetDirty(state); return;
            }
            if (!Lightmapping.isRunning && EditorApplication.timeSinceStartup - SessionState.GetFloat(StartedKey, 0f) > 3f)
            {
                ClearPending(); state.completedBake = false;
                state.bakeStatus = "Bake stopped without an observed completion callback; no success claimed"; EditorUtility.SetDirty(state);
                Debug.LogWarning(state.bakeStatus, state);
            }
        }
        static void OnBakeCompleted()
        {
            var state = PendingState(); if (!state) return;
            ClearPending();
            try
            {
                ValidateSingleScene(state.gameObject.scene);
                int count = LightmapSettings.lightmaps.Count(m => m != null && m.lightmapColor);
                bool mapped = state.renderers.Any(r => r.preparedStatic && r.renderer && r.renderer.gameObject.activeInHierarchy && r.renderer.lightmapIndex >= 0 && r.renderer.lightmapIndex < LightmapSettings.lightmaps.Length);
                state.completedBake = count > 0 && mapped && Lightmapping.lightingDataAsset;
                state.qualityLightingData = Lightmapping.lightingDataAsset;
                state.lightmapCount = count;
                state.reflectionProbeCount = state.reflectionProbes.Count(p => p && p.bakedTexture);
                state.completedUtc = state.completedBake ? DateTime.UtcNow.ToString("O", Invariant) : "";
                state.bakeStatus = state.completedBake
                    ? "Unity bakeCompleted observed: " + count + " lightmaps, " + (LightmapSettings.lightProbes ? LightmapSettings.lightProbes.count : 0) + " light probes, " + state.reflectionProbeCount + "/" + state.reflectionProbes.Count + " reflection captures. Save scene."
                    : "Completion callback observed, but usable target lightmaps were not found. Inspect Console.";
                EditorUtility.SetDirty(state); EditorSceneManager.MarkSceneDirty(state.gameObject.scene); AssetDatabase.SaveAssets();
                Debug.Log(state.bakeStatus, state);
            }
            catch (Exception error) { state.completedBake = false; state.bakeStatus = "Completion could not be verified: " + error.Message; EditorUtility.SetDirty(state); Debug.LogException(error); }
        }
        static string ResolvePackageRoot()
        {
            foreach (string guid in AssetDatabase.FindAssets("CorridorHomeQualityTools t:MonoScript", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid); const string suffix = "/Editor/CorridorHomeQualityTools.cs";
                if (path.EndsWith(suffix, StringComparison.Ordinal)) return path.Substring(0, path.Length - suffix.Length);
            }
            throw new DirectoryNotFoundException("The quality-patch package could not be located under Assets.");
        }
        static void EnsureAssetFolder(string path)
        {
            if (path != "Assets" && !path.StartsWith("Assets/", StringComparison.Ordinal)) throw new InvalidDataException("Output must be inside Assets.");
            if (AssetDatabase.IsValidFolder(path)) return;
            int separator = path.LastIndexOf('/'); if (separator < 0) throw new DirectoryNotFoundException(path);
            string parent = path.Substring(0, separator); EnsureAssetFolder(parent);
            if (CreateFolder(parent, path.Substring(separator + 1)) != path) throw new IOException("A conflicting asset prevents folder creation: " + path);
        }
        static string EnsureChildFolder(string parent, string name)
        { string path = parent + "/" + name; return AssetDatabase.IsValidFolder(path) ? path : CreateFolder(parent, name); }
        static string CreateFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder(parent) || (parent != "Assets" && !parent.StartsWith("Assets/", StringComparison.Ordinal))) throw new DirectoryNotFoundException(parent);
            string guid = AssetDatabase.CreateFolder(parent, name); string path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path) || !path.StartsWith(parent + "/", StringComparison.Ordinal) || !AssetDatabase.IsValidFolder(path)) throw new IOException("Could not create asset folder: " + name);
            return path;
        }
        static string SafeName(string value) { foreach (char c in Path.GetInvalidFileNameChars()) value = value.Replace(c, '_'); return value.Replace('/', '_').Replace('\\', '_'); }
        static void Changed(UnityEngine.Object value) { EditorUtility.SetDirty(value); PrefabUtility.RecordPrefabInstancePropertyModifications(value); }
        static void Run(Action action)
        {
            try { action(); }
            catch (Exception error) { EditorUtility.ClearProgressBar(); Debug.LogException(error); EditorUtility.DisplayDialog("Corridor Home Quality", error.Message, "OK"); }
        }
    }
}
