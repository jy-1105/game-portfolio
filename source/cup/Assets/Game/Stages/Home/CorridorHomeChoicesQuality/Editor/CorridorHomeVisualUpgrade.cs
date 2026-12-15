// 静的な見た目を段階的に、元に戻せる形で置き換える（Unity 2022.3 LTS / Unity 6）。
// 元のアセット・コライダー・動く物・ライティング設定は変えない。
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CorridorHomeChoicesQuality.Editor
{
    public static class CorridorHomeVisualUpgrade
    {
        const string VisualName = "Architecture and furniture";
        const string StageType = "CorridorHomeChoices.CorridorStageProgress";
        const string LightingType = "CorridorHomeChoicesQuality.CorridorHomeQualityState";
        const string DefaultRoot = "Assets/Game/Stages/Home/CorridorHomeChoicesQuality";
        const string DataName = "CorridorHomeChoices_Visuals";
        const string RequiredRevision = "quality_visuals_v2_lamp_clearance";
        [Serializable] sealed class MaterialSpec
        {
            public string name, texture, albedoAssetPath, normalAssetPath;
            public float[] color;
            public float roughness, metallic, emission;
            public float alpha = 1f;
        }
        [Serializable] sealed class PreservationSpec
        {
            public bool collidersUnchanged, gameplayComponentsExported, actorsExported, lightsExported;
        }
        [Serializable] sealed class ArtAnchor
        {
            public string id, room, material, albedoAssetPath;
            public float[] uvRect;
        }
        [Serializable] sealed class Description
        {
            public MaterialSpec[] materials;
            public ArtAnchor[] artAnchors;
            public PreservationSpec preservation;
            public string binarySha256;
            public string geometryRevision;
        }
        sealed class MeshData
        {
            public string room, material;
            public Vector3[] vertices, normals;
            public Vector2[] uv;
            public int[] indices;
            public bool repairNormals;
        }
        sealed class MaterialPlan
        {
            public MaterialSpec spec;
            public string albedo, normal;
            public bool art;
        }
        sealed class PreparedData
        {
            public string root, jsonPath, meshPath, signature;
            public Description description;
            public List<MeshData> meshes;
            public List<MaterialPlan> materials;
        }

        [MenuItem("Tools/Cup Game/Environment/Home Quality/1 Apply Visual Upgrade (Selected Stage)")]
        public static void ApplyVisualUpgrade()
        {
            GameObject staging = null;
            string generated = null;
            try
            {
                GameObject stage = SelectedStage();
                RejectActiveLighting(stage);
                var state = stage.GetComponent<CorridorHomeVisualState>();
                if (state && state.applied)
                {
                    if (!state.originalVisualRoot || !state.upgradedVisualRoot || state.upgradedVisualRoot.transform.parent != stage.transform)
                        throw new InvalidOperationException("The saved visual-upgrade references are incomplete. Restore the original hierarchy or undo the previous edit before applying again.");
                    if (state.geometryRevision != RequiredRevision)
                        throw new InvalidOperationException("An older visual upgrade is active. Restore Original Visuals, then apply the current upgrade before preparing lighting.");
                    Debug.Log("The selected stage already has the visual upgrade. No objects or assets were duplicated.", stage);
                    return;
                }
                GameObject original = ExactDirectVisualChild(stage.transform);
                RejectNonVisualComponents(original);
                if (state && state.originalVisualRoot && state.originalVisualRoot != original)
                    throw new InvalidOperationException("The stage's original visual reference no longer matches its direct visual child. Restore the original visual hierarchy before applying another upgrade.");
                Shader shader = CompatibleShader(out bool urp);
                // シーンを入れ替える前に、全テクスチャを解決し、バイナリを最後まで読んで検証する。
                PreparedData data = PrepareData(stage, shader.name);
                int bindings = CountExternalVisualReferences(stage, original.transform, out string bindingDetails);
                if (bindings > 0)
                    throw new InvalidOperationException(bindings + " serialized reference(s) on scene scripts point into the current visual hierarchy. Replacing it could break your custom integration. Inspect or rewire these bindings on a scene duplicate first; no visual swap was made.\n" + bindingDetails);

                if (state && state.upgradedVisualRoot && state.upgradedVisualRoot.transform.parent == stage.transform &&
                    state.sourceSignature == data.signature && state.shaderName == shader.name)
                {
                    ValidateReusableVisuals(state.upgradedVisualRoot);
                    Commit(stage, original, state.upgradedVisualRoot, state, data, state.generatedAssetFolder, shader.name, bindings, false);
                    return;
                }

                EnsureAssetFolder(data.root + "/Generated");
                generated = UniqueAssetFolder(data.root + "/Generated", "VisualUpgrade");
                string meshFolder = UniqueAssetFolder(generated, "Meshes");
                string materialFolder = UniqueAssetFolder(generated, "Materials");
                string textureFolder = UniqueAssetFolder(generated, "Textures");
                Dictionary<string, Material> materials = CreateMaterials(data.materials, shader, urp, materialFolder, textureFolder);
                staging = new GameObject("Quality visual staging (inactive)");
                staging.SetActive(false);
                if (staging.scene != stage.scene) SceneManager.MoveGameObjectToScene(staging, stage.scene);
                staging.transform.SetParent(stage.transform, false);
                staging.transform.localPosition = original.transform.localPosition;
                staging.transform.localRotation = original.transform.localRotation;
                staging.transform.localScale = original.transform.localScale;
                staging.layer = original.layer;
                BuildMeshes(data.meshes, staging.transform, original.transform, materials, meshFolder);
                ValidateReusableVisuals(staging);
                AssetDatabase.SaveAssets();
                Commit(stage, original, staging, state, data, generated, shader.name, bindings, true);
                staging = null;
            }
            catch (Exception error)
            {
                if (staging) UnityEngine.Object.DestroyImmediate(staging);
                Debug.LogException(error);
                string assets = string.IsNullOrEmpty(generated) ? "" : "\n\nAny newly generated assets were kept for inspection:\n" + generated;
                EditorUtility.DisplayDialog("Visual upgrade stopped", error.Message + "\n\nOriginal visuals and gameplay objects were not intentionally replaced." + assets, "OK");
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        [MenuItem("Tools/Cup Game/Environment/Home Quality/Restore Original Visuals")]
        public static void RestoreOriginalVisuals()
        {
            try
            {
                GameObject stage = SelectedStage();
                RejectActiveLighting(stage);
                var state = stage.GetComponent<CorridorHomeVisualState>();
                if (!state || !state.applied)
                { Debug.Log("No active visual upgrade is recorded on the selected stage.", stage); return; }
                if (!state.originalVisualRoot || state.originalVisualRoot.transform.parent != stage.transform)
                    throw new InvalidOperationException("The recorded original visual root is missing or was moved. Restore that exact object before using this command.");
                if (state.upgradedVisualRoot && state.upgradedVisualRoot.transform.parent != stage.transform)
                    throw new InvalidOperationException("The upgraded visual root was moved outside this stage. Put it back before restoring.");
                RejectNonVisualComponents(state.originalVisualRoot);
                if (state.upgradedVisualRoot)
                {
                    RejectNonVisualComponents(state.upgradedVisualRoot);
                    int bindings = CountExternalVisualReferences(stage, state.upgradedVisualRoot.transform, out string details);
                    if (bindings > 0) throw new InvalidOperationException("Custom scene scripts reference the upgraded visual hierarchy. Inspect or rewire these bindings before restoring visuals:\n" + details);
                }
                foreach (Transform child in stage.transform)
                    if (child.gameObject != state.originalVisualRoot && child.gameObject != state.upgradedVisualRoot && child.name == state.originalRootName)
                        throw new InvalidOperationException("Another direct child now uses the original visual name. Resolve that duplicate before restoring.");
                Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Restore original corridor visuals");
                try
                {
                    Undo.RecordObject(state, "Restore visual state");
                    Undo.RecordObject(state.originalVisualRoot, "Restore original visuals");
                    Undo.RecordObject(state.originalVisualRoot.transform, "Restore original visual order");
                    if (state.upgradedVisualRoot)
                    {
                        Undo.RecordObject(state.upgradedVisualRoot, "Keep upgraded visuals inactive");
                        state.upgradedVisualRoot.SetActive(false);
                        state.upgradedVisualRoot.name = UniqueChildName(stage.transform, "Quality visuals [inactive]", state.upgradedVisualRoot.transform);
                    }
                    state.originalVisualRoot.name = state.originalRootName;
                    state.originalVisualRoot.SetActive(state.originalActiveSelf);
                    state.originalVisualRoot.transform.SetSiblingIndex(state.originalSiblingIndex);
                    state.applied = false;
                    RecordSceneChanges(stage, state);
                    Undo.FlushUndoRecordObjects();
                    Undo.CollapseUndoOperations(group);
                }
                catch { Undo.FlushUndoRecordObjects(); Undo.RevertAllDownToGroup(group); throw; }
                Debug.Log("Original visual hierarchy restored. Generated meshes, materials, and the inactive upgraded hierarchy were kept. Colliders, actors, scripts, and lighting were not changed.", stage);
            }
            catch (Exception error)
            { Debug.LogException(error); EditorUtility.DisplayDialog("Restore visuals stopped", error.Message, "OK"); }
        }

        static GameObject SelectedStage()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before changing the selected stage's visuals.");
            GameObject selected = Selection.activeGameObject;
            for (Transform t = selected ? selected.transform : null; t; t = t.parent)
            {
                bool found = false;
                foreach (Component component in t.GetComponents<Component>())
                    if (component && component.GetType().FullName == StageType) { found = true; break; }
                if (!found) continue;
                if (EditorUtility.IsPersistent(t.gameObject) || PrefabUtility.IsPartOfPrefabAsset(t.gameObject) || !t.gameObject.scene.IsValid())
                    throw new InvalidOperationException("Select a stage instance in a normal scene. This command does not edit prefab assets.");
                var prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
                if (prefabStage != null && prefabStage.scene == t.gameObject.scene)
                    throw new InvalidOperationException("Exit Prefab Mode and select a scene instance. The source prefab asset is preserved.");
                return t.gameObject;
            }
            throw new InvalidOperationException("Select the CorridorHomeChoices environment root (or one of its children) containing CorridorStageProgress.");
        }
        static void RejectActiveLighting(GameObject stage)
        {
            if (Lightmapping.isRunning)
                throw new InvalidOperationException("A Unity lighting bake is currently running. Finish or cancel it before changing visual geometry.");
            foreach (Component component in stage.GetComponents<Component>())
            {
                if (!component || component.GetType().FullName != LightingType) continue;
                Type type = component.GetType();
                FieldInfo active = type.GetField("applied", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                FieldInfo prepared = type.GetField("prepared", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                bool changed = active != null && active.FieldType == typeof(bool) ? (bool)active.GetValue(component) :
                    prepared != null && prepared.FieldType == typeof(bool) && (bool)prepared.GetValue(component);
                if (changed) throw new InvalidOperationException("Lighting quality changes are active on this stage. Run Tools > Corridor Home Quality > Restore Original Lighting first, then change visuals, prepare lighting again, and rebake. This prevents stale UV2/lightmap assignments.");
            }
        }
        static GameObject ExactDirectVisualChild(Transform stage)
        {
            GameObject result = null;
            foreach (Transform child in stage)
            {
                if (child.name != VisualName) continue;
                if (result) throw new InvalidOperationException("More than one direct child is named '" + VisualName + "'. Resolve the duplicate visual roots first.");
                result = child.gameObject;
            }
            if (!result) throw new InvalidOperationException("The selected stage must have one exact direct child named '" + VisualName + "'. No other hierarchy is searched or replaced.");
            return result;
        }
        static void RejectNonVisualComponents(GameObject original)
        {
            foreach (Component c in original.GetComponentsInChildren<Component>(true))
            {
                if (!c) throw new InvalidOperationException("The original visual hierarchy contains a missing script. Resolve it before replacing visuals.");
                if (c is Transform || c is MeshFilter || c is MeshRenderer || c is LODGroup) continue;
                throw new InvalidOperationException("The visual hierarchy contains '" + c.GetType().Name + "' on '" + c.name + "'. Disabling it could change gameplay or lighting. Keep custom scripts, colliders, actors, lights, and audio outside the visual-only hierarchy, or test on a duplicate stage first. No visual swap was made.");
            }
        }
        static Shader CompatibleShader(out bool urp)
        {
            var pipeline = GraphicsSettings.currentRenderPipeline;
            urp = pipeline != null && pipeline.GetType().Name.IndexOf("Universal", StringComparison.OrdinalIgnoreCase) >= 0;
            if (pipeline != null && !urp) throw new InvalidOperationException("This visual importer supports Built-in and URP without changing the project's pipeline.");
            Shader shader = Shader.Find(urp ? "Universal Render Pipeline/Lit" : "Standard");
            if (!shader) throw new InvalidOperationException("The existing render pipeline's Lit shader could not be found.");
            return shader;
        }
        static PreparedData PrepareData(GameObject stage, string shaderName)
        {
            AssetDatabase.Refresh();
            string root = ResolveQualityRoot();
            string jsonPath = root + "/Data/" + DataName + ".json";
            string meshPath = root + "/Data/" + DataName + ".bytes";
            var description = JsonUtility.FromJson<Description>(File.ReadAllText(Absolute(jsonPath)));
            if (description == null || description.materials == null || description.materials.Length == 0 || description.preservation == null ||
                !description.preservation.collidersUnchanged || description.preservation.gameplayComponentsExported || description.preservation.actorsExported || description.preservation.lightsExported)
                throw new InvalidDataException("The supplied manifest is not a static-only visual upgrade. Use the complete Quality/Data package.");
            if (description.geometryRevision != RequiredRevision)
                throw new InvalidDataException("This tool requires the visual package with hallway frames moved clear of the lamps. Copy the current matching visual JSON and bytes files.");
            var specs = new Dictionary<string, MaterialSpec>(StringComparer.Ordinal);
            foreach (MaterialSpec spec in description.materials)
            {
                if (spec == null || string.IsNullOrWhiteSpace(spec.name) || specs.ContainsKey(spec.name)) throw new InvalidDataException("Missing or duplicate material name.");
                if (spec.color == null || spec.color.Length < 3) throw new InvalidDataException("Missing material color: " + spec.name);
                foreach (float value in spec.color) RequireFinite(value, spec.name);
                RequireFinite(spec.roughness, spec.name); RequireFinite(spec.metallic, spec.name); RequireFinite(spec.alpha, spec.name); RequireFinite(spec.emission, spec.name);
                specs.Add(spec.name, spec);
            }
            List<MeshData> meshes = ParseMeshes(Absolute(meshPath), specs);
            string hash = FileHash(Absolute(meshPath));
            if (!string.IsNullOrEmpty(description.binarySha256) && !string.Equals(hash, description.binarySha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The visual mesh file does not match its manifest checksum. Copy both data files from the same package.");
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (MeshData m in meshes) used.Add(m.material);
            var plans = new List<MaterialPlan>();
            var texturePaths = new SortedSet<string>(StringComparer.Ordinal);
            var artPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (MaterialSpec spec in description.materials)
            {
                if (!used.Contains(spec.name)) continue;
                var plan = new MaterialPlan { spec = spec, art = !string.IsNullOrEmpty(spec.albedoAssetPath) && spec.albedoAssetPath.Replace('\\', '/').IndexOf("/Art/", StringComparison.OrdinalIgnoreCase) >= 0 };
                if (!string.IsNullOrEmpty(spec.albedoAssetPath)) plan.albedo = ResolveTexture(spec.albedoAssetPath, root, stage);
                else if (!string.IsNullOrEmpty(spec.texture)) plan.albedo = ResolveTexture("Assets/Game/Stages/Home/CorridorHomeChoices/Textures/" + spec.texture + "_BaseColor.png", root, stage);
                if (!string.IsNullOrEmpty(spec.normalAssetPath)) plan.normal = ResolveTexture(spec.normalAssetPath, root, stage);
                else if (!string.IsNullOrEmpty(spec.texture)) plan.normal = ResolveTexture("Assets/Game/Stages/Home/CorridorHomeChoices/Textures/" + spec.texture + "_Normal.png", root, stage);
                if (plan.albedo != null) texturePaths.Add(plan.albedo);
                if (plan.normal != null) texturePaths.Add(plan.normal);
                if (plan.art)
                {
                    // NPOT 設定で縮小されうるインポート後のテクスチャではなく、元画像の画素数を使う。
                    Vector2Int size = ReadPngSize(Absolute(plan.albedo));
                    if (Mathf.Abs((float)size.x / size.y - .75f) > .005f) throw new InvalidDataException("Painting must preserve the supplied 3:4 image: " + plan.albedo);
                    artPaths.Add(plan.albedo);
                }
                plans.Add(plan);
            }
            if (artPaths.Count != 6) throw new InvalidDataException("This upgrade requires all six separate painting images. Found " + artPaths.Count + " used art textures.");
            if (description.artAnchors == null || description.artAnchors.Length < 6) throw new InvalidDataException("Painting-anchor data is missing.");
            foreach (ArtAnchor art in description.artAnchors)
            {
                if (art == null || !used.Contains(art.material) || art.uvRect == null || art.uvRect.Length != 4 ||
                    Mathf.Abs(art.uvRect[0]) > .0001f || Mathf.Abs(art.uvRect[1]) > .0001f || Mathf.Abs(art.uvRect[2] - 1f) > .0001f || Mathf.Abs(art.uvRect[3] - 1f) > .0001f)
                    throw new InvalidDataException("A painting anchor does not use its complete image UV rectangle.");
            }
            var signatureFiles = new List<string> { jsonPath, meshPath }; signatureFiles.AddRange(texturePaths);
            return new PreparedData { root = root, jsonPath = jsonPath, meshPath = meshPath, description = description, meshes = meshes, materials = plans, signature = CombinedHash(signatureFiles, shaderName) };
        }

        static List<MeshData> ParseMeshes(string path, Dictionary<string, MaterialSpec> specs)
        {
            var result = new List<MeshData>();
            using (var reader = new BinaryReader(File.OpenRead(path)))
            {
                if (new string(reader.ReadChars(4)) != "CHM2") throw new InvalidDataException("Invalid visual mesh header.");
                int count = reader.ReadInt32();
                if (count <= 0 || count > 10000) throw new InvalidDataException("Invalid visual mesh group count.");
                for (int k = 0; k < count; k++)
                {
                    string room = reader.ReadString(), material = reader.ReadString();
                    if (string.IsNullOrWhiteSpace(room) || room.StartsWith("Child_", StringComparison.Ordinal) || room.StartsWith("Vacuum_", StringComparison.Ordinal))
                        throw new InvalidDataException("Actor or invalid room mesh found in the static-only file: " + room);
                    if (!specs.ContainsKey(material)) throw new InvalidDataException("Missing mesh material: " + material);
                    int nv = reader.ReadInt32(), ni = reader.ReadInt32();
                    if (nv <= 0 || nv > 5000000 || ni <= 0 || ni > 15000000 || ni % 3 != 0 || (long)nv * 32 + (long)ni * 4 > reader.BaseStream.Length - reader.BaseStream.Position)
                        throw new InvalidDataException("Invalid or truncated mesh data: " + room);
                    var d = new MeshData { room = room, material = material, vertices = new Vector3[nv], normals = new Vector3[nv], uv = new Vector2[nv], indices = new int[ni] };
                    for (int i = 0; i < nv; i++)
                    {
                        d.vertices[i] = ReadVector3(reader, room); d.normals[i] = ReadVector3(reader, room);
                        float u = reader.ReadSingle(), v = reader.ReadSingle(); RequireFinite(u, room); RequireFinite(v, room); d.uv[i] = new Vector2(u, v);
                        if (d.normals[i].sqrMagnitude < .000001f) d.repairNormals = true;
                    }
                    for (int i = 0; i < ni; i++)
                    {
                        uint index = reader.ReadUInt32(); if (index >= (uint)nv) throw new InvalidDataException("Triangle index outside mesh: " + room);
                        d.indices[i] = (int)index;
                    }
                    result.Add(d);
                }
                if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException("Unexpected trailing mesh bytes.");
            }
            return result;
        }
        static Dictionary<string, Material> CreateMaterials(List<MaterialPlan> plans, Shader shader, bool urp, string folder, string textures)
        {
            var result = new Dictionary<string, Material>(StringComparer.Ordinal);
            var copies = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            for (int i = 0; i < plans.Count; i++)
            {
                MaterialPlan p = plans[i]; MaterialSpec s = p.spec;
                var m = new Material(shader) { name = s.name };
                Color tint = p.albedo != null ? Color.white : new Color(s.color[0], s.color[1], s.color[2], 1f);
                tint.a = p.art ? 1f : Mathf.Clamp01(s.alpha);
                m.SetColor(urp ? "_BaseColor" : "_Color", tint);
                m.SetFloat("_Metallic", p.art ? 0f : Mathf.Clamp01(s.metallic));
                m.SetFloat(urp ? "_Smoothness" : "_Glossiness", 1f - (p.art ? Mathf.Clamp(s.roughness, .8f, 1f) : Mathf.Clamp01(s.roughness)));
                if (p.albedo != null) m.SetTexture(urp ? "_BaseMap" : "_MainTex", CopyTexture(p.albedo, false, p.art, textures, copies));
                if (p.normal != null && !p.art)
                {
                    m.SetTexture("_BumpMap", CopyTexture(p.normal, true, false, textures, copies));
                    m.SetFloat("_BumpScale", .2f); m.EnableKeyword("_NORMALMAP");
                }
                if (tint.a < .99f)
                {
                    m.SetOverrideTag("RenderType", "Transparent"); m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                    m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha); m.SetFloat("_ZWrite", 0f);
                    m.renderQueue = (int)RenderQueue.Transparent;
                    if (urp) { m.SetFloat("_Surface", 1f); m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); }
                    else { m.SetFloat("_Mode", 2f); m.EnableKeyword("_ALPHABLEND_ON"); }
                    m.SetShaderPassEnabled("ShadowCaster", false);
                }
                if (!p.art && s.emission > 0)
                {
                    m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", new Color(s.color[0], s.color[1], s.color[2]) * s.emission);
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                }
                else { m.DisableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.black); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack; }
                SaveAsset(m, folder + "/" + i.ToString("D3") + "_" + SafeName(s.name) + ".mat"); result.Add(s.name, m);
                EditorUtility.DisplayProgressBar("Corridor visual upgrade", "Preparing isolated material assets", .1f + .2f * (i + 1) / plans.Count);
            }
            return result;
        }
        static Texture2D CopyTexture(string source, bool normal, bool art, string folder, Dictionary<string, Texture2D> copies)
        {
            string key = source + (normal ? "|normal" : art ? "|art" : "|albedo");
            if (copies.TryGetValue(key, out Texture2D existing)) return existing;
            string destination = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + copies.Count.ToString("D3") + "_" + SafeName(Path.GetFileNameWithoutExtension(source)) + Path.GetExtension(source));
            if (!AssetDatabase.CopyAsset(source, destination)) throw new IOException("Could not copy texture into generated assets: " + source);
            var importer = AssetImporter.GetAtPath(destination) as TextureImporter;
            if (importer == null) throw new InvalidDataException("Texture importer missing for generated copy: " + destination);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !normal; importer.mipmapEnabled = true;
            importer.wrapMode = art ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            if (art)
            {
                importer.alphaIsTransparency = false;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.maxTextureSize = Mathf.Max(importer.maxTextureSize, 2048);
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.anisoLevel = 4;
            }
            importer.SaveAndReimport();
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(destination);
            if (!texture) throw new IOException("Generated texture import failed: " + destination);
            copies.Add(key, texture); return texture;
        }
        static void BuildMeshes(List<MeshData> data, Transform parent, Transform original, Dictionary<string, Material> materials, string folder)
        {
            var rooms = new Dictionary<string, Transform>(StringComparer.Ordinal);
            for (int k = 0; k < data.Count; k++)
            {
                MeshData d = data[k];
                if (!rooms.TryGetValue(d.room, out Transform room))
                {
                    var go = new GameObject(d.room);
                    if (go.scene != parent.gameObject.scene) SceneManager.MoveGameObjectToScene(go, parent.gameObject.scene);
                    room = go.transform; room.SetParent(parent, false);
                    Transform oldRoom = DirectChild(original, d.room); go.layer = oldRoom ? oldRoom.gameObject.layer : parent.gameObject.layer;
                    rooms.Add(d.room, room);
                }
                var mesh = new Mesh { name = d.room + "_" + d.material, indexFormat = IndexFormat.UInt32 };
                mesh.vertices = d.vertices; mesh.normals = d.normals; mesh.uv = d.uv; mesh.triangles = d.indices;
                if (d.repairNormals) mesh.RecalculateNormals();
                mesh.RecalculateBounds(); mesh.RecalculateTangents();
                SaveAsset(mesh, folder + "/" + k.ToString("D4") + "_" + SafeName(mesh.name) + ".asset");
                var child = new GameObject(d.material);
                if (child.scene != room.gameObject.scene) SceneManager.MoveGameObjectToScene(child, room.gameObject.scene);
                child.transform.SetParent(room, false); child.layer = room.gameObject.layer;
                child.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = child.AddComponent<MeshRenderer>(); renderer.sharedMaterial = materials[d.material]; renderer.receiveShadows = true;
                GameObjectUtility.SetStaticEditorFlags(child, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
                EditorUtility.DisplayProgressBar("Corridor visual upgrade", "Building static visuals: " + d.room, .3f + .6f * (k + 1) / data.Count);
            }
        }
        static void Commit(GameObject stage, GameObject original, GameObject upgraded, CorridorHomeVisualState state, PreparedData data, string folder, string shader, int references, bool created)
        {
            // インポート中のエディターのコールバックでライティングが変わっている場合がある。
            RejectActiveLighting(stage);
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Apply corridor visual upgrade");
            try
            {
                if (created) Undo.RegisterCreatedObjectUndo(upgraded, "Create upgraded static visuals");
                if (!state) state = Undo.AddComponent<CorridorHomeVisualState>(stage);
                Undo.RecordObject(state, "Record reversible visual swap");
                Undo.RecordObject(original, "Preserve original visual hierarchy");
                Undo.RecordObject(original.transform, "Preserve original visual order");
                Undo.RecordObject(upgraded, "Enable upgraded visuals");
                Undo.RecordObject(upgraded.transform, "Place upgraded visual hierarchy");
                // 復元後の現在のシーンを記録する（その後に作者が変えた表示状態や順序も含む）。
                state.originalVisualRoot = original; state.originalRootName = original.name;
                state.originalActiveSelf = original.activeSelf; state.originalSiblingIndex = original.transform.GetSiblingIndex();
                upgraded.transform.localPosition = original.transform.localPosition;
                upgraded.transform.localRotation = original.transform.localRotation;
                upgraded.transform.localScale = original.transform.localScale;
                if (state.upgradedVisualRoot && state.upgradedVisualRoot != upgraded)
                {
                    if (state.archivedUpgradeRoots == null) state.archivedUpgradeRoots = new List<GameObject>();
                    state.archivedUpgradeRoots.Add(state.upgradedVisualRoot);
                }
                original.SetActive(false);
                original.name = UniqueChildName(stage.transform, state.originalRootName + " [Original visuals backup]", original.transform);
                upgraded.name = VisualName; upgraded.transform.SetSiblingIndex(state.originalSiblingIndex);
                upgraded.SetActive(state.originalActiveSelf);
                state.upgradedVisualRoot = upgraded; state.generatedAssetFolder = folder; state.sourceSignature = data.signature;
                state.sourceDataPath = data.jsonPath; state.shaderName = shader; state.geometryRevision = data.description.geometryRevision;
                state.externalVisualReferenceCount = references; state.applied = true;
                RecordSceneChanges(stage, state);
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
            }
            catch
            {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(group);
                throw;
            }
            Debug.Log("Applied static furniture/material/painting upgrade to the selected stage. Original visuals are preserved as a disabled direct-child backup. Actors, colliders, scripts, player, and lighting were not replaced. Generated assets: " + folder + ". Use Restore Original Visuals to revert; verify any custom visual bindings on a duplicate scene.", stage);
        }
        static void RecordSceneChanges(GameObject stage, CorridorHomeVisualState state)
        {
            EditorUtility.SetDirty(state);
            foreach (UnityEngine.Object value in new UnityEngine.Object[] { state, state.originalVisualRoot, state.upgradedVisualRoot,
                state.originalVisualRoot ? state.originalVisualRoot.transform : null, state.upgradedVisualRoot ? state.upgradedVisualRoot.transform : null })
                if (value && PrefabUtility.IsPartOfPrefabInstance(value)) PrefabUtility.RecordPrefabInstancePropertyModifications(value);
            EditorSceneManager.MarkSceneDirty(stage.scene);
        }
        static void ValidateReusableVisuals(GameObject go)
        {
            if (!go || go.GetComponentsInChildren<MeshRenderer>(true).Length == 0) throw new InvalidDataException("The upgraded visual hierarchy is empty.");
            RejectNonVisualComponents(go);
            foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true)) if (!filter.sharedMesh) throw new InvalidDataException("An upgraded mesh asset is missing.");
            foreach (var renderer in go.GetComponentsInChildren<MeshRenderer>(true))
                foreach (var material in renderer.sharedMaterials) if (!material || !material.shader) throw new InvalidDataException("An upgraded material or shader is missing.");
            foreach (var collider in go.GetComponentsInChildren<Collider>(true)) throw new InvalidDataException("The visual upgrade must not contain colliders: " + collider.name);
        }
        static int CountExternalVisualReferences(GameObject stage, Transform original, out string details)
        {
            int count = 0;
            var text = new StringBuilder();
            foreach (GameObject sceneRoot in stage.scene.GetRootGameObjects())
            foreach (MonoBehaviour behaviour in sceneRoot.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (!behaviour || behaviour is CorridorHomeVisualState || behaviour.GetType().FullName == LightingType || behaviour.transform.IsChildOf(original)) continue;
                var serialized = new SerializedObject(behaviour); SerializedProperty p = serialized.GetIterator();
                while (p.Next(true))
                {
                    if (p.propertyType != SerializedPropertyType.ObjectReference) continue;
                    UnityEngine.Object value = p.objectReferenceValue;
                    Transform t = value is GameObject gameObject ? gameObject.transform : value is Component component ? component.transform : null;
                    if (t && (t == original || t.IsChildOf(original)))
                    {
                        count++;
                        if (count <= 12) text.AppendLine(behaviour.name + " / " + behaviour.GetType().Name + "." + p.propertyPath);
                    }
                }
            }
            if (count > 12) text.AppendLine("... and " + (count - 12) + " more reference(s).");
            details = text.ToString();
            return count;
        }
        static string ResolveQualityRoot()
        {
            var candidates = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("CorridorHomeVisualUpgrade t:MonoScript", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid); const string suffix = "/Editor/CorridorHomeVisualUpgrade.cs";
                if (path.EndsWith(suffix, StringComparison.Ordinal)) candidates.Add(path.Substring(0, path.Length - suffix.Length));
            }
            if (!candidates.Contains(DefaultRoot)) candidates.Add(DefaultRoot);
            foreach (string root in candidates)
                if (File.Exists(Absolute(root + "/Data/" + DataName + ".json")) && File.Exists(Absolute(root + "/Data/" + DataName + ".bytes"))) return root;
            throw new FileNotFoundException("Copy the entire CorridorHomeChoicesQuality folder, including Data and all six Textures/Art images.");
        }
        static string ResolveTexture(string requested, string qualityRoot, GameObject stage)
        {
            requested = requested.Replace('\\', '/');
            if (!requested.StartsWith("Assets/", StringComparison.Ordinal) || requested.Contains("..")) throw new InvalidDataException("A material texture path is outside Assets: " + requested);
            string candidate = requested.StartsWith(DefaultRoot + "/", StringComparison.Ordinal) ? qualityRoot + requested.Substring(DefaultRoot.Length) : requested;
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(candidate)) return candidate;
            string prefab = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(stage);
            int generated = string.IsNullOrEmpty(prefab) ? -1 : prefab.IndexOf("/Generated/", StringComparison.Ordinal);
            const string originalPrefix = "Assets/Game/Stages/Home/CorridorHomeChoices/";
            if (generated >= 0 && requested.StartsWith(originalPrefix, StringComparison.Ordinal))
            {
                candidate = prefab.Substring(0, generated) + "/" + requested.Substring(originalPrefix.Length);
                if (AssetDatabase.LoadAssetAtPath<Texture2D>(candidate)) return candidate;
            }
            int textureSegment = requested.IndexOf("/Textures/", StringComparison.Ordinal);
            if (textureSegment < 0) throw new InvalidDataException("Expected a texture inside a package Textures folder: " + requested);
            string suffix = requested.Substring(textureSegment);
            string match = null;
            foreach (string guid in AssetDatabase.FindAssets(Path.GetFileNameWithoutExtension(requested) + " t:Texture2D", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(suffix, StringComparison.Ordinal)) continue;
                if (match != null && match != path) throw new InvalidDataException("More than one source texture matches " + requested + ". Keep the intended package path unambiguous.");
                match = path;
            }
            if (match != null) return match;
            throw new FileNotFoundException("Required texture is missing: " + requested + ". Keep the original CorridorHomeChoices/Textures folder and the complete quality package.");
        }
        static string Absolute(string assetPath) { return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Application.dataPath), assetPath)); }
        static Transform DirectChild(Transform parent, string name) { foreach (Transform t in parent) if (t.name == name) return t; return null; }
        static string UniqueChildName(Transform parent, string basis, Transform except)
        {
            string name = basis; int i = 1;
            while (true) { bool exists = false; foreach (Transform t in parent) if (t != except && t.name == name) { exists = true; break; } if (!exists) return name; name = basis + " " + i++; }
        }
        static void EnsureAssetFolder(string folder)
        {
            string[] parts = folder.Split('/'); if (parts.Length < 1 || parts[0] != "Assets") throw new IOException("Generated assets must be under Assets.");
            string current = "Assets";
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    string guid = AssetDatabase.CreateFolder(current, parts[i]);
                    if (string.IsNullOrEmpty(guid) || !AssetDatabase.IsValidFolder(next)) throw new IOException("Could not register asset folder: " + next);
                }
                current = next;
            }
        }
        static string UniqueAssetFolder(string parent, string name)
        {
            EnsureAssetFolder(parent);
            string path = AssetDatabase.GenerateUniqueAssetPath(parent + "/" + name);
            string guid = AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
            string created = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(guid) || !AssetDatabase.IsValidFolder(created)) throw new IOException("Could not create generated asset folder: " + path);
            return created;
        }
        static void SaveAsset(UnityEngine.Object value, string path)
        {
            AssetDatabase.CreateAsset(value, path);
            if (!AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path)) throw new IOException("Asset creation failed: " + path);
        }
        static string SafeName(string value)
        {
            var b = new StringBuilder(); foreach (char c in value) b.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            return b.Length == 0 ? "Asset" : b.ToString();
        }
        static Vector3 ReadVector3(BinaryReader r, string label)
        { float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle(); RequireFinite(x, label); RequireFinite(y, label); RequireFinite(z, label); return new Vector3(x, y, z); }
        static Vector2Int ReadPngSize(string path)
        {
            byte[] h;
            using (var stream = File.OpenRead(path)) using (var reader = new BinaryReader(stream)) h = reader.ReadBytes(24);
            if (h.Length != 24 || h[0] != 137 || h[1] != 80 || h[2] != 78 || h[3] != 71 ||
                h[12] != 73 || h[13] != 72 || h[14] != 68 || h[15] != 82)
                throw new InvalidDataException("Expected a PNG painting image: " + path);
            int width = (h[16] << 24) | (h[17] << 16) | (h[18] << 8) | h[19];
            int height = (h[20] << 24) | (h[21] << 16) | (h[22] << 8) | h[23];
            if (width <= 0 || height <= 0) throw new InvalidDataException("Invalid painting image dimensions: " + path);
            return new Vector2Int(width, height);
        }
        static void RequireFinite(float value, string label) { if (float.IsNaN(value) || float.IsInfinity(value)) throw new InvalidDataException("Non-finite value in " + label); }
        static string FileHash(string path) { using (var hash = SHA256.Create()) using (var stream = File.OpenRead(path)) return Hex(hash.ComputeHash(stream)); }
        static string CombinedHash(List<string> paths, string shader)
        {
            using (var hash = SHA256.Create())
            {
                byte[] prefix = Encoding.UTF8.GetBytes(shader + "\n"); hash.TransformBlock(prefix, 0, prefix.Length, prefix, 0);
                var buffer = new byte[1024 * 1024];
                foreach (string path in paths)
                {
                    byte[] header = Encoding.UTF8.GetBytes(path + "\n" + new FileInfo(Absolute(path)).Length + "\n"); hash.TransformBlock(header, 0, header.Length, header, 0);
                    using (var stream = File.OpenRead(Absolute(path))) { int n; while ((n = stream.Read(buffer, 0, buffer.Length)) > 0) hash.TransformBlock(buffer, 0, n, buffer, 0); }
                }
                hash.TransformFinalBlock(new byte[0], 0, 0); return Hex(hash.Hash);
            }
        }
        static string Hex(byte[] value) { return BitConverter.ToString(value).Replace("-", "").ToLowerInvariant(); }
    }
}
