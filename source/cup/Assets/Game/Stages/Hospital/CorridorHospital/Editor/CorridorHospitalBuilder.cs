// 独立した病院マップを作る。元のマップのアセット・開いているシーン・Build Settings は変えない。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CorridorHospital.Editor
{
    public static class CorridorHospitalBuilder
    {
        internal const string Menu = "Tools/Cup Game/Environment/Hospital/";
        const string CanonicalRoot = "Assets/Game/Stages/Hospital/CorridorHospital";
#pragma warning disable 0649  // JsonUtility が値を入れ、その後で明示的に検証する
        [Serializable] internal sealed class MaterialSpec
        { public string name, texture, albedoAssetPath, normalAssetPath; public float[] color; public float roughness, metallic, emission; public float alpha = 1f; }
        [Serializable] internal sealed class ColliderSpec
        { public string name, room; public float[] position, size; public float yaw; public bool hazard; }
        [Serializable] internal sealed class LightSpec
        { public string name; public float[] position, color; public float range, intensity; }
        [Serializable] internal sealed class PivotSpec { public string name; public float[] position; }
        [Serializable] internal sealed class DoorSpec
        { public string id; public float[] position; public float yaw, clearWidth, slideDistance, leafPlaneOffset, leafWidth, leafThickness; }
        [Serializable] internal sealed class Module { public string name, kind; public float[] bounds; }
        [Serializable] internal sealed class Description
        {
            public string binarySha256;
            public MaterialSpec[] materials;
            public ColliderSpec[] colliders;
            public LightSpec[] lights;
            public PivotSpec[] templatePivots;
            public DoorSpec[] doors;
            public Module[] modules;
        }
#pragma warning restore 0649
        sealed class MeshData
        {
            public string room, material;
            public Vector3[] positions, normals;
            public Vector2[] uv;
            public int[] indices;
        }
        internal static Vector3 V(float[] a)
        {
            if (a == null || a.Length < 3 || a.Take(3).Any(v => !Finite(v))) throw new InvalidDataException("Missing or invalid XYZ value.");
            return new Vector3(a[0], a[1], a[2]);
        }
        static Color C(float[] a) { Vector3 v = V(a); return new Color(v.x, v.y, v.z, 1f); }
        static bool Finite(float f) { return !float.IsNaN(f) && !float.IsInfinity(f); }
        internal static string Absolute(string path)
        { return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Application.dataPath), path)); }

        [MenuItem(Menu + "1 Build New Demo Scene")]
        public static void BuildNewDemo()
        {
            Scene previous = SceneManager.GetActiveScene(), temporary = default(Scene);
            string scenePath = null;
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || Lightmapping.isRunning)
                    throw new InvalidOperationException("Exit Play Mode and finish any lighting bake before creating Hospital map.");
                if (PrefabStageUtility.GetCurrentPrefabStage() != null) throw new InvalidOperationException("Exit Prefab Mode first.");
                AssetDatabase.Refresh();
                string root = ResolveRoot();
                Shader shader = CompatibleShader(out bool urp);
                string manifestPath = root + "/Data/CorridorHospital.json";
                Description description = JsonUtility.FromJson<Description>(File.ReadAllText(Absolute(manifestPath)));
                ValidateDescription(description);
                TextAsset gameplay = AssetDatabase.LoadAssetAtPath<TextAsset>(root + "/Data/CorridorHospital_Gameplay.json");
                if (!gameplay || string.IsNullOrWhiteSpace(gameplay.text)) throw new InvalidDataException("The Hospital map gameplay definition is missing.");
                HospitalDefinition.Parse(gameplay.text);
                ValidateDoorAgreement(description, gameplay.text);
                var audioClips = new[] { "CartWarning", "DoorChime", "DoorMotor", "Refill", "Arrival" }.Select(name => AssetDatabase.LoadAssetAtPath<AudioClip>(root + "/Audio/" + name + ".wav")).ToArray();
                if (audioClips.Any(clip => !clip)) throw new InvalidDataException("Hospital audio files are missing. Copy the entire package including Audio.");
                // アセットやシーンを作る前に、全グループとテクスチャを読んで検証する。
                var meshes = ReadAndValidateMeshes(root + "/Data/CorridorHospital.bytes", description);
                ValidateTextures(root, description.materials);
                EnsureFolder(root + "/Generated");
                string output = UniqueFolder(root + "/Generated", "Hospital");
                string meshFolder = UniqueFolder(output, "Meshes"), materialFolder = UniqueFolder(output, "Materials"), textureFolder = UniqueFolder(output, "Textures");
                var materials = CreateMaterials(root, description.materials, shader, urp, materialFolder, textureFolder);
                var settings = NewLightingSettings(output);
                temporary = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                SceneManager.SetActiveScene(temporary);
                // GI に影響する物を置く前に、自動生成を止める。
                Lightmapping.SetLightingSettingsForScene(temporary, settings);
                var environment = new GameObject("CorridorHospital Environment");
                var stage = environment.AddComponent<HospitalStage>(); stage.definitionAsset = gameplay;
                stage.warningCartClip = audioClips[0]; stage.doorChimeClip = audioClips[1]; stage.doorMotorClip = audioClips[2];
                stage.refillClip = audioClips[3]; stage.arrivalClip = audioClips[4];
                var audio = Child(environment.transform, "Dedicated warning audio").gameObject.AddComponent<AudioSource>();
                audio.playOnAwake = false; audio.loop = false; audio.spatialBlend = 0f; audio.volume = .65f; stage.warningAudioSource = audio;
                Transform geometry = Child(environment.transform, "Architecture and furniture");
                Transform templates = Child(environment.transform, "Actor templates");
                Transform cartTemplate = Child(templates, "Cart template"); stage.cartTemplate = cartTemplate;
                var doorRoots = CreateDoors(description.doors, environment.transform);
                BuildMeshes(meshes, description, geometry, cartTemplate, doorRoots, materials, meshFolder);
                HideDoorFrameLabels(geometry);
                templates.gameObject.SetActive(false);
                CreateColliders(description.colliders, environment.transform);
                CreateLights(description.lights, environment.transform);
                CreateProbes(description.modules, environment.transform);
                CreateMarkers(gameplay.text, environment.transform);
                scenePath = output + "/CorridorHospital_Demo.unity";
                var record = ScriptableObject.CreateInstance<HospitalBuildRecord>();
                record.scenePath = scenePath; record.assetFolder = output; record.visualManifestPath = manifestPath; record.lightingSettings = settings;
                SaveAsset(record, output + "/HospitalBuildRecord.asset");
                string prefabPath = output + "/CorridorHospital_Environment.prefab";
                if (!PrefabUtility.SaveAsPrefabAsset(environment, prefabPath)) throw new IOException("Failed to save the environment prefab.");
                CreateDemo(stage, gameplay.text, shader, urp, meshFolder, materialFolder);
                AssetDatabase.SaveAssets();
                if (!EditorSceneManager.SaveScene(temporary, scenePath)) throw new IOException("Failed to save the new demo scene.");
                Debug.Log("Hospital map saved separately: " + scenePath + "\nThe environment prefab has no player, camera, listener or demo HUD. This is an UNBAKED realtime preview. Open the scene by itself, save it, and run menu 2 to bake actual Unity lighting.", record);
            }
            catch (Exception error)
            {
                scenePath = null; Debug.LogException(error);
                EditorUtility.DisplayDialog("Hospital map creation stopped", error.Message + "\n\nThe original map and existing scenes were not replaced. Any newly generated assets were retained for inspection.", "OK");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                if (temporary.IsValid() && temporary.isLoaded) EditorSceneManager.CloseScene(temporary, true);
            }
            if (!string.IsNullOrEmpty(scenePath))
            {
                var scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath);
                Selection.activeObject = scene; EditorGUIUtility.PingObject(scene);
                EditorUtility.DisplayDialog("Hospital map created", "The new scene is selected in Project:\n" + scenePath + "\n\nDouble-click it to open it alone. Then use menu 2 for lighting. Your current scene was kept open.", "OK");
            }
        }
        static string ResolveRoot()
        {
            var roots = new List<string> { CanonicalRoot };
            foreach (string guid in AssetDatabase.FindAssets("CorridorHospitalBuilder t:MonoScript", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid), suffix = "/Editor/CorridorHospitalBuilder.cs";
                if (path.EndsWith(suffix, StringComparison.Ordinal)) roots.Add(path.Substring(0, path.Length - suffix.Length));
            }
            foreach (string root in roots.Distinct())
                if (File.Exists(Absolute(root + "/Data/CorridorHospital.json")) && File.Exists(Absolute(root + "/Data/CorridorHospital.bytes"))) return root;
            throw new FileNotFoundException("Copy the entire Assets/Game/Stages/Hospital/CorridorHospital folder, including Data, Textures, Runtime and Editor.");
        }
        internal static Shader CompatibleShader(out bool urp)
        {
            var pipeline = GraphicsSettings.currentRenderPipeline;
            urp = pipeline && pipeline.GetType().Name.IndexOf("Universal", StringComparison.OrdinalIgnoreCase) >= 0;
            if (pipeline && !urp) throw new InvalidOperationException("Hospital map supports Built-in and URP. The project's pipeline will not be changed.");
            Shader shader = Shader.Find(urp ? "Universal Render Pipeline/Lit" : "Standard");
            if (!shader) throw new InvalidOperationException("The current pipeline's Lit shader could not be found.");
            return shader;
        }
        static void ValidateDescription(Description d)
        {
            if (d == null || d.materials == null || d.materials.Length == 0 || d.colliders == null || d.lights == null || d.lights.Length == 0 || d.modules == null)
                throw new InvalidDataException("Incomplete Hospital map visual manifest.");
            if (d.materials.Select(m => m.name).Distinct().Count() != d.materials.Length) throw new InvalidDataException("Duplicate material names.");
            foreach (var m in d.materials) { C(m.color); if (!Finite(m.roughness) || !Finite(m.metallic) || !Finite(m.alpha) || !Finite(m.emission)) throw new InvalidDataException("Invalid material: " + m.name); }
            foreach (var c in d.colliders) if (V(c.size).x <= 0 || V(c.size).y <= 0 || V(c.size).z <= 0 || !Finite(c.yaw)) throw new InvalidDataException("Invalid collider: " + c.name); else V(c.position);
            foreach (var l in d.lights) { V(l.position); C(l.color); if (!(l.range > 0) || !(l.intensity >= 0) || !Finite(l.range) || !Finite(l.intensity)) throw new InvalidDataException("Invalid light."); }
            foreach (var m in d.modules) if (m.bounds == null || m.bounds.Length != 4 || m.bounds.Any(v => !Finite(v)) || m.bounds[0] >= m.bounds[1] || m.bounds[2] >= m.bounds[3]) throw new InvalidDataException("Invalid room bounds.");
            if (d.doors == null || d.doors.Length == 0 || d.doors.Select(x => x.id).Distinct().Count() != d.doors.Length)
                throw new InvalidDataException("Missing or duplicate hospital sliding doors.");
            foreach (var door in d.doors)
            {
                V(door.position);
                if (string.IsNullOrEmpty(door.id) || !Finite(door.yaw) || !Finite(door.clearWidth) || door.clearWidth < 1.4f || !Finite(door.slideDistance) || door.slideDistance < door.clearWidth * .5f || !Finite(door.leafPlaneOffset))
                    throw new InvalidDataException("Invalid sliding door dimensions: " + door.id);
            }
        }
        static List<MeshData> ReadAndValidateMeshes(string path, Description description)
        {
            string absolute = Absolute(path);
            using (var hash = SHA256.Create()) using (var stream = File.OpenRead(absolute))
            {
                string actual = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (string.IsNullOrEmpty(description.binarySha256) || !string.Equals(actual, description.binarySha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The mesh/manifest SHA-256 pair does not match. Recopy the complete package.");
            }
            var result = new List<MeshData>(); var materialNames = new HashSet<string>(description.materials.Select(m => m.name));
            using (var r = new BinaryReader(File.OpenRead(absolute)))
            {
                if (new string(r.ReadChars(4)) != "CHM2") throw new InvalidDataException("Invalid Hospital map mesh header.");
                int count = r.ReadInt32(); if (count < 1 || count > 10000) throw new InvalidDataException("Invalid mesh group count.");
                for (int k = 0; k < count; k++)
                {
                    var d = new MeshData { room = r.ReadString(), material = r.ReadString() };
                    int nv = r.ReadInt32(), ni = r.ReadInt32();
                    if (nv < 3 || nv > 5000000 || ni < 3 || ni > 15000000 || ni % 3 != 0 || !materialNames.Contains(d.material)) throw new InvalidDataException("Invalid mesh: " + d.room);
                    d.positions = new Vector3[nv]; d.normals = new Vector3[nv]; d.uv = new Vector2[nv]; d.indices = new int[ni];
                    for (int i = 0; i < nv; i++)
                    {
                        d.positions[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); d.normals[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); d.uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                        Vector3 p = d.positions[i], n = d.normals[i]; Vector2 uv = d.uv[i];
                        if (!Finite(p.x) || !Finite(p.y) || !Finite(p.z) || !Finite(n.x) || !Finite(n.y) || !Finite(n.z) || !Finite(uv.x) || !Finite(uv.y)) throw new InvalidDataException("Nonfinite mesh data.");
                    }
                    for (int i = 0; i < ni; i++) { d.indices[i] = r.ReadInt32(); if (d.indices[i] < 0 || d.indices[i] >= nv) throw new InvalidDataException("Invalid triangle index."); }
                    result.Add(d);
                }
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Unexpected trailing mesh bytes.");
            }
            if (!result.Any(m => m.room.StartsWith("CartTemplate_", StringComparison.Ordinal))) throw new InvalidDataException("The authored cart mesh is missing.");
            foreach (var door in description.doors) foreach (string side in new[] { "Left", "Right" })
                if (!result.Any(m => m.room == "Door_" + door.id + "_" + side)) throw new InvalidDataException("Missing sliding leaf: " + door.id + " / " + side);
            if (!result.Any(m => !IsDynamicGroup(m.room))) throw new InvalidDataException("No architectural mesh groups were supplied.");
            return result;
        }
        static bool IsDynamicGroup(string room)
        { return room.StartsWith("CartTemplate_", StringComparison.Ordinal) || room.StartsWith("Door_", StringComparison.Ordinal); }
#pragma warning disable 0649  // JsonUtility 用のデータ
        [Serializable] sealed class DoorDefinition { public DoorSpec[] doors; }
#pragma warning restore 0649
        static void ValidateDoorAgreement(Description description, string json)
        {
            var definition = JsonUtility.FromJson<DoorDefinition>(json);
            if (definition == null || definition.doors == null || definition.doors.Length != description.doors.Length)
                throw new InvalidDataException("Visual and gameplay sliding door counts differ.");
            foreach (DoorSpec expected in definition.doors)
            {
                DoorSpec actual = description.doors.FirstOrDefault(d => d.id == expected.id);
                if (actual == null || Vector3.Distance(V(actual.position), V(expected.position)) > .001f || Mathf.Abs(Mathf.DeltaAngle(actual.yaw, expected.yaw)) > .01f || Mathf.Abs(actual.clearWidth - expected.clearWidth) > .001f || Mathf.Abs(actual.slideDistance - expected.slideDistance) > .001f || Mathf.Abs(actual.leafPlaneOffset - expected.leafPlaneOffset) > .001f)
                    throw new InvalidDataException("Visual and gameplay sliding door dimensions differ: " + expected.id);
            }
        }
        static string TexturePath(string root, MaterialSpec spec, bool normal)
        {
            string explicitPath = normal ? spec.normalAssetPath : spec.albedoAssetPath;
            if (!string.IsNullOrEmpty(explicitPath))
            {
                if (!explicitPath.StartsWith(CanonicalRoot + "/Textures/", StringComparison.Ordinal) || explicitPath.Contains("..")) throw new InvalidDataException("Texture is outside Hospital map: " + explicitPath);
                return root + explicitPath.Substring(CanonicalRoot.Length);
            }
            return string.IsNullOrEmpty(spec.texture) ? null : root + "/Textures/" + spec.texture + (normal ? "_Normal.png" : "_BaseColor.png");
        }
        static void ValidateTextures(string root, MaterialSpec[] specs)
        {
            foreach (var spec in specs) foreach (bool normal in new[] { false, true })
            {
                string path = TexturePath(root, spec, normal);
                if (path != null && !AssetDatabase.LoadAssetAtPath<Texture2D>(path)) throw new FileNotFoundException("Missing texture: " + path);
            }
        }
        static Dictionary<string, Material> CreateMaterials(string root, MaterialSpec[] specs, Shader shader, bool urp, string output, string textureFolder)
        {
            var result = new Dictionary<string, Material>(); var textures = new Dictionary<string, Texture2D>();
            for (int i = 0; i < specs.Length; i++)
            {
                MaterialSpec d = specs[i]; string albedo = TexturePath(root, d, false), normal = TexturePath(root, d, true);
                var material = new Material(shader) { name = d.name };
                Color tint = albedo == null ? C(d.color) : Color.white; tint.a = Mathf.Clamp01(d.alpha);
                material.SetColor(urp ? "_BaseColor" : "_Color", tint);
                material.SetFloat("_Metallic", Mathf.Clamp01(d.metallic)); material.SetFloat(urp ? "_Smoothness" : "_Glossiness", 1f - Mathf.Clamp01(d.roughness));
                bool art = albedo != null && albedo.Contains("/Art/");
                if (albedo != null) material.SetTexture(urp ? "_BaseMap" : "_MainTex", CopyTexture(albedo, false, art, textureFolder, textures));
                if (normal != null) { material.SetTexture("_BumpMap", CopyTexture(normal, true, false, textureFolder, textures)); material.SetFloat("_BumpScale", .2f); material.EnableKeyword("_NORMALMAP"); }
                if (d.alpha < .99f)
                {
                    material.SetOverrideTag("RenderType", "Transparent"); material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha); material.SetFloat("_ZWrite", 0f); material.renderQueue = (int)RenderQueue.Transparent;
                    if (urp) { material.SetFloat("_Surface", 1f); material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); }
                    else { material.SetFloat("_Mode", 2f); material.EnableKeyword("_ALPHABLEND_ON"); }
                    material.SetShaderPassEnabled("ShadowCaster", false);
                }
                if (d.emission > 0 && !art) { material.EnableKeyword("_EMISSION"); material.SetColor("_EmissionColor", C(d.color) * d.emission); material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive; }
                SaveAsset(material, output + "/" + i.ToString("D3") + "_" + SafeName(d.name) + ".mat"); result.Add(d.name, material);
            }
            return result;
        }
        static Texture2D CopyTexture(string source, bool normal, bool art, string folder, Dictionary<string, Texture2D> cache)
        {
            string key = source + ":" + normal + ":" + art;
            if (cache.TryGetValue(key, out Texture2D cached)) return cached;
            string destination = folder + "/" + cache.Count.ToString("D3") + "_" + Path.GetFileName(source);
            if (!AssetDatabase.CopyAsset(source, destination)) throw new IOException("Could not copy texture: " + source);
            var importer = AssetImporter.GetAtPath(destination) as TextureImporter;
            if (!importer) throw new IOException("Texture importer unavailable: " + destination);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !normal; importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = art ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            importer.maxTextureSize = 2048; importer.mipmapEnabled = true; importer.anisoLevel = 4;
            importer.SaveAndReimport();
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(destination);
            if (!texture) throw new IOException("Texture import failed: " + destination);
            cache.Add(key, texture); return texture;
        }
        static Dictionary<string, Transform> CreateDoors(DoorSpec[] specs, Transform environment)
        {
            var leaves = new Dictionary<string, Transform>(); Transform root = Child(environment, "Automatic sliding doors");
            foreach (var spec in specs)
            {
                Transform door = Child(root, spec.id); door.localPosition = V(spec.position); door.localRotation = Quaternion.Euler(0, spec.yaw, 0);
                Transform left = Child(door, "Left leaf"), right = Child(door, "Right leaf");
                left.localPosition = new Vector3(-spec.clearWidth * .25f, 0, spec.leafPlaneOffset);
                right.localPosition = new Vector3(spec.clearWidth * .25f, 0, spec.leafPlaneOffset);
                var controller = door.gameObject.AddComponent<HospitalDoorVisual>();
                controller.doorId = spec.id; controller.leftLeaf = left; controller.rightLeaf = right; controller.slideDistance = spec.slideDistance;
                foreach (Transform leaf in new[] { left, right })
                {
                    // 動く扉板のコライダーは、製品の CharacterController 用の物理的な保険。
                    // デモは扉の手前で止まるので、衝突の応答には頼らない。
                    var collider = leaf.gameObject.AddComponent<BoxCollider>(); collider.center = new Vector3(0, 1.09f, 0);
                    collider.size = new Vector3(spec.leafWidth > 0 ? spec.leafWidth : spec.clearWidth * .5f, 2.18f, spec.leafThickness > 0 ? spec.leafThickness : .055f);
                }
                leaves.Add("Door_" + spec.id + "_Left", left); leaves.Add("Door_" + spec.id + "_Right", right);
            }
            return leaves;
        }
        static void BuildMeshes(List<MeshData> data, Description description, Transform geometry, Transform cartTemplate, Dictionary<string, Transform> doorLeaves, Dictionary<string, Material> materials, string output)
        {
            var rooms = new Dictionary<string, Transform>(); var pivots = new Dictionary<string, Vector3>();
            if (description.templatePivots != null) foreach (var p in description.templatePivots) pivots[p.name] = V(p.position);
            UnwrapParam.SetDefaults(out UnwrapParam unwrap); unwrap.packMargin = 4f / 1024f;
            for (int k = 0; k < data.Count; k++)
            {
                MeshData d = data[k]; bool cart = d.room.StartsWith("CartTemplate_", StringComparison.Ordinal), door = d.room.StartsWith("Door_", StringComparison.Ordinal), dynamic = cart || door;
                if (EditorUtility.DisplayCancelableProgressBar("Create Hospital map", "Meshes and static lightmap UVs: " + d.room, (float)k / data.Count)) throw new OperationCanceledException("Hospital creation cancelled.");
                // UV 展開で頂点が分かれることがあるので、インデックスの前に UInt32 にする。
                var mesh = new Mesh { name = d.room + "_" + d.material, indexFormat = IndexFormat.UInt32 };
                mesh.vertices = d.positions; mesh.normals = d.normals; mesh.uv = d.uv; mesh.triangles = d.indices;
                if (d.normals.Any(n => n.sqrMagnitude < .01f)) mesh.RecalculateNormals();
                if (!dynamic)
                {
                    if (!Unwrapping.GenerateSecondaryUVSet(mesh, unwrap) || mesh.uv2.Length != mesh.vertexCount || mesh.GetIndexCount(0) != (uint)d.indices.Length)
                        throw new InvalidDataException("UV2 generation failed or changed triangle count: " + mesh.name);
                }
                mesh.RecalculateBounds(); mesh.RecalculateTangents(); SaveAsset(mesh, output + "/" + k.ToString("D4") + "_" + SafeName(mesh.name) + ".asset");
                if (!rooms.TryGetValue(d.room, out Transform parent))
                {
                    if (door)
                    {
                        if (!doorLeaves.TryGetValue(d.room, out parent)) throw new InvalidDataException("Unknown sliding door mesh group: " + d.room);
                    }
                    else
                    {
                        parent = Child(cart ? cartTemplate : geometry, d.room);
                        if (cart && pivots.TryGetValue(d.room, out Vector3 pivot)) parent.localPosition = pivot;
                    }
                    rooms.Add(d.room, parent);
                }
                Transform go = Child(parent, d.material); go.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.gameObject.AddComponent<MeshRenderer>(); renderer.sharedMaterial = materials[d.material]; renderer.receiveShadows = true;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                if (dynamic) { renderer.lightProbeUsage = LightProbeUsage.BlendProbes; renderer.receiveGI = ReceiveGI.LightProbes; }
                else
                {
                    GameObjectUtility.SetStaticEditorFlags(go.gameObject, StaticEditorFlags.ContributeGI | StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic);
                    renderer.receiveGI = ReceiveGI.Lightmaps; renderer.scaleInLightmap = 1f;
                }
            }
        }
        static void CreateColliders(ColliderSpec[] specs, Transform environment)
        {
            Transform root = Child(environment, "Architectural colliders");
            foreach (var d in specs)
            {
                Transform go = Child(root, d.room + "_" + d.name); go.localPosition = V(d.position); go.localRotation = Quaternion.Euler(0, d.yaw, 0);
                go.gameObject.AddComponent<BoxCollider>().size = V(d.size);
            }
        }
        static void CreateLights(LightSpec[] specs, Transform environment)
        {
            RenderSettings.skybox = null; RenderSettings.fog = false; RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.51f, .55f, .57f); RenderSettings.ambientEquatorColor = new Color(.39f, .42f, .40f); RenderSettings.ambientGroundColor = new Color(.24f, .25f, .23f); RenderSettings.ambientIntensity = 1f;
            Transform root = Child(environment, "Authored room lights");
            foreach (var d in specs)
            {
                var go = Child(root, d.name); go.localPosition = V(d.position);
                var light = go.gameObject.AddComponent<Light>(); light.type = LightType.Point; light.color = C(d.color); light.range = d.range; light.intensity = d.intensity;
                light.lightmapBakeType = LightmapBakeType.Realtime; light.shadows = LightShadows.None; light.shadowRadius = .2f; light.shadowBias = .025f; light.shadowNormalBias = .15f;
            }
            ConfigurePreviewLights(root);
        }
        // リアルタイムの影を使う点光源は最大2つ（キューブマップ12面）。他の光は軽いまま。
        // 変えるのは生成したシーンだけで、プロジェクトの品質設定やレンダラー設定は変えない。
        internal static void ConfigurePreviewLights(Transform root)
        {
            Light[] lights = root.GetComponentsInChildren<Light>(true);
            for (int i = 0; i < lights.Length; i++)
            {
                Light light = lights[i]; light.enabled = true; light.lightmapBakeType = LightmapBakeType.Realtime;
                light.shadows = i == 0 || i == lights.Length / 2 ? LightShadows.Soft : LightShadows.None;
                light.renderMode = light.shadows == LightShadows.None ? LightRenderMode.Auto : LightRenderMode.ForcePixel;
                light.shadowResolution = LightShadowResolution.Medium; light.shadowStrength = .65f;
                light.shadowBias = .025f; light.shadowNormalBias = .12f;
            }
        }
        static void CreateProbes(Module[] modules, Transform environment)
        {
            var root = Child(environment, "Lighting probes"); var group = root.gameObject.AddComponent<LightProbeGroup>();
            var positions = new List<Vector3>(); var seen = new HashSet<string>(); Collider[] colliders = environment.GetComponentsInChildren<Collider>(); Physics.SyncTransforms();
            foreach (var module in modules)
            {
                if (module.name.StartsWith("Utility", StringComparison.Ordinal) || module.kind == "closed_utility") continue;
                float[] b = module.bounds; float x0 = b[0] + .4f, x1 = b[1] - .4f, z0 = b[2] + .4f, z1 = b[3] - .4f;
                if (x1 <= x0 || z1 <= z0) continue;
                int nx = Mathf.Max(2, Mathf.CeilToInt((x1 - x0) / 2f) + 1), nz = Mathf.Max(2, Mathf.CeilToInt((z1 - z0) / 2f) + 1);
                Vector3? capture = null;
                foreach (float y in new[] { .45f, 1.4f, 2.25f }) for (int x = 0; x < nx; x++) for (int z = 0; z < nz; z++)
                {
                    Vector3 point = new Vector3(Mathf.Lerp(x0, x1, (float)x / (nx - 1)), y, Mathf.Lerp(z0, z1, (float)z / (nz - 1)));
                    if (colliders.Any(c => (c.ClosestPoint(environment.TransformPoint(point)) - environment.TransformPoint(point)).sqrMagnitude < .12f * .12f)) continue;
                    string key = Mathf.RoundToInt(point.x * 50) + ":" + Mathf.RoundToInt(point.y * 50) + ":" + Mathf.RoundToInt(point.z * 50);
                    if (seen.Add(key)) positions.Add(point);
                    if (y == 1.4f && (!capture.HasValue || (point - new Vector3((x0 + x1) * .5f, y, (z0 + z1) * .5f)).sqrMagnitude < (capture.Value - new Vector3((x0 + x1) * .5f, y, (z0 + z1) * .5f)).sqrMagnitude)) capture = point;
                }
                if (!capture.HasValue) continue;
                var go = Child(root, "Reflection - " + module.name); go.localPosition = capture.Value;
                var probe = go.gameObject.AddComponent<ReflectionProbe>(); probe.mode = ReflectionProbeMode.Baked; probe.boxProjection = true;
                probe.center = new Vector3((b[0] + b[1]) * .5f, 1.35f, (b[2] + b[3]) * .5f) - capture.Value;
                probe.size = new Vector3(b[1] - b[0] - .15f, 2.5f, b[3] - b[2] - .15f); probe.blendDistance = .2f; probe.resolution = 128;
                probe.nearClipPlane = .1f; probe.farClipPlane = 30f; probe.hdr = true; probe.clearFlags = ReflectionProbeClearFlags.SolidColor; probe.backgroundColor = new Color(.18f, .17f, .15f);
            }
            if (positions.Count < 4) throw new InvalidDataException("Not enough unoccupied room probe positions.");
            group.probePositions = positions.ToArray();
        }
#pragma warning disable 0649  // JsonUtility 用のデータ
        [Serializable] sealed class MarkerDefinition { public float[] spawn, goal; public float initialYaw; }
#pragma warning restore 0649
        static void CreateMarkers(string json, Transform environment)
        {
            var d = JsonUtility.FromJson<MarkerDefinition>(json);
            if (d == null || d.spawn == null || d.goal == null) throw new InvalidDataException("Gameplay spawn/goal is missing.");
            Transform start = Child(environment, "PlayerStart"); start.localPosition = V(d.spawn); start.localRotation = Quaternion.Euler(0, d.initialYaw, 0);
            Transform goal = Child(environment, "DeliveryGoal"); goal.localPosition = V(d.goal);
        }
        static void CreateDemo(HospitalStage stage, string json, Shader shader, bool urp, string meshFolder, string materialFolder)
        {
            var d = JsonUtility.FromJson<MarkerDefinition>(json); var player = new GameObject("Hospital demo player - replace with existing cup player for integration");
            player.transform.SetPositionAndRotation(stage.transform.TransformPoint(V(d.spawn)), Quaternion.Euler(0, d.initialYaw, 0));
            var walker = player.AddComponent<HospitalAutoWalker>(); walker.stage = stage;
            var cameraObject = Child(player.transform, "Demo camera"); cameraObject.localPosition = Vector3.up * 1.58f; cameraObject.gameObject.tag = "MainCamera";
            var camera = cameraObject.gameObject.AddComponent<Camera>(); camera.nearClipPlane = .025f; camera.farClipPlane = 170f; camera.fieldOfView = 68f;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.65f, .73f, .76f); camera.allowHDR = true;
            cameraObject.gameObject.AddComponent<AudioListener>(); walker.view = cameraObject;
            var hud = new GameObject("Hospital demo UI").AddComponent<HospitalDemoHUD>(); hud.stage = stage; hud.walker = walker;
            CreateDemoCup(cameraObject, hud, shader, urp, meshFolder, materialFolder);
        }
        static void CreateDemoCup(Transform camera, HospitalDemoHUD hud, Shader shader, bool urp, string meshFolder, string materialFolder)
        {
            Transform pivot = Child(camera, "Demo cup - physical device is connected by your project adapter");
            pivot.localPosition = new Vector3(.235f, -.205f, .48f); hud.cupPivot = pivot;
            var glass = DemoMaterial("Demo cup clear glass", shader, urp, new Color(.83f, .94f, 1f, .22f), .92f, true, (int)RenderQueue.Transparent + 10);
            var rim = DemoMaterial("Demo cup polished rim", shader, urp, new Color(.80f, .91f, .94f, .48f), .94f, true, (int)RenderQueue.Transparent + 11);
            var water = DemoMaterial("Demo cup water volume", shader, urp, new Color(.10f, .53f, .70f, .72f), .88f, true, (int)RenderQueue.Transparent);
            var surface = DemoMaterial("Demo cup water surface", shader, urp, new Color(.24f, .71f, .82f, .92f), .94f, true, (int)RenderQueue.Transparent + 1);
            SaveAsset(glass, materialFolder + "/DemoCupGlass.mat"); SaveAsset(rim, materialFolder + "/DemoCupRim.mat");
            SaveAsset(water, materialFolder + "/DemoCupWater.mat"); SaveAsset(surface, materialFolder + "/DemoCupSurface.mat");
            // 単位は m。高さ 160 mm、口の直径 86 mm。外側と内側の面を分けて中空にする。
            Mesh shell = Lathe("Demo hollow cup", new[] { new Vector2(0f, .002f), new Vector2(.033f, .002f), new Vector2(.037f, .006f), new Vector2(.043f, .157f), new Vector2(.0415f, .160f), new Vector2(.0395f, .157f), new Vector2(.034f, .009f), new Vector2(0f, .009f) }, 64);
            SaveAsset(shell, meshFolder + "/DemoCupShell.asset"); CupPart(pivot, "Hollow glass vessel", shell, glass);
            Mesh lip = Lathe("Demo rounded glass lip", Enumerable.Range(0, 13).Select(i => new Vector2(.041f + .0014f * Mathf.Cos(i * Mathf.PI / 6f), .158f + .0014f * Mathf.Sin(i * Mathf.PI / 6f))).ToArray(), 64);
            SaveAsset(lip, meshFolder + "/DemoCupRim.asset"); CupPart(pivot, "Rounded glass lip", lip, rim);
            const float waterHeight = .108f;
            Mesh volume = Lathe("Demo water volume", new[] { new Vector2(0, -waterHeight * .5f), new Vector2(.0334f, -waterHeight * .5f), new Vector2(.0371f, waterHeight * .5f) }, 64);
            SaveAsset(volume, meshFolder + "/DemoCupWater.asset");
            Transform waterVolume = CupPart(pivot, "Water fill volume", volume, water); waterVolume.localPosition = new Vector3(0, .010f + waterHeight * .5f, 0); hud.waterVolume = waterVolume;
            Mesh top = Lathe("Demo water surface", new[] { new Vector2(.0371f, 0), new Vector2(0, 0) }, 64);
            SaveAsset(top, meshFolder + "/DemoCupSurface.asset"); Transform waterSurface = CupPart(pivot, "Water meniscus", top, surface);
            waterSurface.localPosition = new Vector3(0, .010f + waterHeight, 0); hud.waterSurface = waterSurface;
        }
        static Material DemoMaterial(string name, Shader shader, bool urp, Color color, float smoothness, bool transparent, int queue)
        {
            var material = new Material(shader) { name = name }; material.SetColor(urp ? "_BaseColor" : "_Color", color);
            material.SetFloat("_Metallic", 0f); material.SetFloat(urp ? "_Smoothness" : "_Glossiness", smoothness);
            if (transparent)
            {
                material.SetOverrideTag("RenderType", "Transparent"); material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f); material.renderQueue = queue;
                if (urp) { material.SetFloat("_Surface", 1f); material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); }
                else { material.SetFloat("_Mode", 2f); material.EnableKeyword("_ALPHABLEND_ON"); }
                material.SetShaderPassEnabled("ShadowCaster", false);
            }
            return material;
        }
        static Transform CupPart(Transform parent, string name, Mesh mesh, Material material)
        {
            Transform part = Child(parent, name); part.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.gameObject.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false; renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes; return part;
        }
        static Mesh Lathe(string name, Vector2[] profile, int segments)
        {
            var vertices = new Vector3[profile.Length * (segments + 1)]; var uv = new Vector2[vertices.Length];
            for (int ring = 0; ring < profile.Length; ring++) for (int i = 0; i <= segments; i++)
            {
                float angle = i * Mathf.PI * 2f / segments; int v = ring * (segments + 1) + i;
                vertices[v] = new Vector3(profile[ring].x * Mathf.Cos(angle), profile[ring].y, profile[ring].x * Mathf.Sin(angle));
                uv[v] = new Vector2((float)i / segments, (float)ring / (profile.Length - 1));
            }
            var indices = new List<int>();
            for (int ring = 0; ring < profile.Length - 1; ring++) for (int i = 0; i < segments; i++)
            {
                int a = ring * (segments + 1) + i, b = a + segments + 1;
                indices.Add(a); indices.Add(b); indices.Add(a + 1); indices.Add(a + 1); indices.Add(b); indices.Add(b + 1);
            }
            var mesh = new Mesh { name = name, vertices = vertices, uv = uv, triangles = indices.ToArray() };
            mesh.RecalculateNormals();
            Vector3[] normals = mesh.normals;
            for (int ring = 0; ring < profile.Length; ring++)
            {
                int first = ring * (segments + 1), last = first + segments;
                Vector3 normal = (normals[first] + normals[last]).normalized; normals[first] = normals[last] = normal;
            }
            mesh.normals = normals; mesh.RecalculateTangents(); mesh.RecalculateBounds(); return mesh;
        }
        internal static LightingSettings NewLightingSettings(string output)
        {
            var settings = new LightingSettings { name = "Hospital Lighting", autoGenerate = false, bakedGI = true, realtimeGI = false };
            settings.lightmapper = LightingSettings.Lightmapper.ProgressiveCPU; settings.lightmapResolution = 24; settings.lightmapMaxSize = 2048; settings.lightmapPadding = 4;
            settings.directSampleCount = 64; settings.indirectSampleCount = 512; settings.environmentSampleCount = 128; settings.minBounces = 2; settings.maxBounces = 4;
            settings.albedoBoost = 1; settings.indirectScale = 1; settings.ao = true; settings.aoMaxDistance = .45f; settings.aoExponentDirect = 0; settings.aoExponentIndirect = .35f;
            settings.directionalityMode = LightmapsMode.CombinedDirectional;
            SaveAsset(settings, output + "/HospitalLighting.lighting"); return settings;
        }
        internal static Transform Child(Transform parent, string name)
        { var go = new GameObject(name).transform; go.SetParent(parent, false); return go; }

        // 自動ドアの枠の上に入る「自動ドア」の文字（DeepTeal の文字形状）は表示しない。
        internal static int HideDoorFrameLabels(Transform geometry)
        {
            int hidden = 0;
            foreach (Transform part in geometry.GetComponentsInChildren<Transform>(true))
            {
                if (part.name != "DeepTeal" || part.parent == null || !part.parent.name.StartsWith("AutomaticDoorFrame_", StringComparison.Ordinal)) continue;
                part.gameObject.SetActive(false);
                hidden++;
            }
            return hidden;
        }
        internal static void EnsureFolder(string path)
        {
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || path.Contains("..")) throw new IOException("Invalid asset folder: " + path);
            string current = "Assets";
            foreach (string part in path.Substring(7).Split('/')) { if (!AssetDatabase.IsValidFolder(current + "/" + part)) AssetDatabase.CreateFolder(current, part); current += "/" + part; if (!AssetDatabase.IsValidFolder(current)) throw new IOException("Cannot create asset folder: " + current); }
        }
        internal static string UniqueFolder(string parent, string name)
        {
            string path = AssetDatabase.GenerateUniqueAssetPath(parent + "/" + name), guid = AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
            string actual = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(actual) || !AssetDatabase.IsValidFolder(actual)) throw new IOException("Could not create output folder under " + parent);
            return actual;
        }
        internal static void SaveAsset(UnityEngine.Object asset, string path)
        {
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !path.Contains("/Generated/") || !AssetDatabase.IsValidFolder(Path.GetDirectoryName(path).Replace('\\', '/'))) throw new IOException("Unregistered output folder: " + path);
            AssetDatabase.CreateAsset(asset, path);
            if (AssetDatabase.GetAssetPath(asset) != path) throw new IOException("Failed to save asset: " + path);
        }
        static string SafeName(string value)
        { foreach (char c in Path.GetInvalidFileNameChars()) value = value.Replace(c, '_'); return value.Replace('/', '_').Replace('\\', '_'); }
    }
}
