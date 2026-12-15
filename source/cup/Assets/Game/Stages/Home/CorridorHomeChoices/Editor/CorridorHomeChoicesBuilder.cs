// テクスチャ付きの、分岐が5つある家の生成器（Unity 2022.3 LTS / Unity 6）。
// 元の CorridorHome・CupStageSample・Build Settings は変更しない。
using System;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CorridorHomeChoices.Editor
{
    public static class CorridorHomeChoicesBuilder
    {
        static string Root;
        [Serializable] class MaterialSpec { public string name, texture; public float[] color; public float roughness, metallic, emission, alpha; }
        [Serializable] class ColliderSpec { public string name, room; public float[] position, size; public float yaw; public bool hazard; }
        [Serializable] class LightSpec { public string name; public float[] position, color; public float range, intensity; }
        [Serializable] class MarkerSpec { public string name; public float[] position, size; public float yaw; }
        [Serializable] class ActorSpec
        {
            public string name, kind; public float[] pointA, pointB, size;
            public float speed, scale, pause, anticipation, startDelay, height, radius;
        }
        [Serializable] class PivotSpec { public string name; public float[] position; }
        [Serializable] class RefillSpec { public float[] position; public float amount, range, holdSeconds; public int maxUses; }
        [Serializable] class GoalSpec { public float[] position, size; }
        [Serializable] class Description
        {
            public MaterialSpec[] materials; public ColliderSpec[] colliders; public LightSpec[] lights;
            public MarkerSpec[] markers, checkpoints; public ActorSpec[] actors; public PivotSpec[] childPivots;
            public RefillSpec refill; public GoalSpec goal;
        }
        static Vector3 V(float[] a)
        {
            if (a == null || a.Length < 3) throw new InvalidDataException("A required three-component position or size is missing.");
            return new Vector3(a[0], a[1], a[2]);
        }
        static Color C(float[] a) { Vector3 v = V(a); return new Color(v.x, v.y, v.z, 1f); }
        static string AbsoluteAssetPath(string path)
        { return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Application.dataPath), path)); }

        static bool ResolveData(out string meshPath, out string error)
        {
            meshPath = null;
            var candidates = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("CorridorHomeChoicesBuilder t:MonoScript", new[] { "Assets" }))
            {
                string script = AssetDatabase.GUIDToAssetPath(guid);
                const string suffix = "/Editor/CorridorHomeChoicesBuilder.cs";
                if (!script.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                string parent = script.Substring(0, script.Length - suffix.Length);
                if (!candidates.Contains(parent)) candidates.Add(parent);
            }
            if (!candidates.Contains("Assets/Game/Stages/Home/CorridorHomeChoices")) candidates.Add("Assets/Game/Stages/Home/CorridorHomeChoices");
            foreach (string candidate in candidates)
            {
                string json = AbsoluteAssetPath(candidate + "/Data/CorridorHomeChoices.json");
                string mesh = AbsoluteAssetPath(candidate + "/Data/CorridorHomeChoices.bytes");
                if (!File.Exists(json) || !File.Exists(mesh)) continue;
                Root = candidate; meshPath = mesh; error = null; return true;
            }
            error = "Copy the entire Assets/Game/Stages/Home/CorridorHomeChoices folder, including Data and Textures.\nRequired: Data/CorridorHomeChoices.json and Data/CorridorHomeChoices.bytes.";
            return false;
        }

        [MenuItem("Tools/Cup Game/Environment/Home Choices/Build Demo")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            { EditorUtility.DisplayDialog("Exit Play Mode", "Build this separate demo from Edit Mode.", "OK"); return; }
            AssetDatabase.Refresh();
            if (!ResolveData(out string meshPath, out string message))
            { EditorUtility.DisplayDialog("Corridor Home Choices - missing data", message, "OK"); return; }
            var pipeline = GraphicsSettings.currentRenderPipeline;
            bool urp = pipeline != null && pipeline.GetType().Name.IndexOf("Universal", StringComparison.OrdinalIgnoreCase) >= 0;
            if (pipeline != null && !urp)
            { EditorUtility.DisplayDialog("Unsupported pipeline", "This sample builder supports Built-in and URP. It does not change your render pipeline.", "OK"); return; }
            Shader shader = Shader.Find(urp ? "Universal Render Pipeline/Lit" : "Standard");
            if (shader == null)
            { EditorUtility.DisplayDialog("Missing shader", "The required Lit shader was not found in this project.", "OK"); return; }

            Scene previous = SceneManager.GetActiveScene();
            Scene temporary = default(Scene);
            string output = null, scenePath = null;
            bool saved = false;
            try
            {
                var desc = JsonUtility.FromJson<Description>(File.ReadAllText(AbsoluteAssetPath(Root + "/Data/CorridorHomeChoices.json")));
                ValidateDescription(desc);
                ValidateTextures(desc);
                // 子のパスを作る前に、親フォルダーをすべて登録しておく。
                EnsureAssetFolder(Root + "/Generated");
                output = CreateAssetFolder(Root + "/Generated", "HomeChoices");
                string meshFolder = CreateAssetFolder(output, "Meshes");
                string materialFolder = CreateAssetFolder(output, "Materials");
                scenePath = output + "/CorridorHomeChoices_Demo.unity";
                var materials = CreateMaterials(desc.materials, shader, urp, materialFolder);

                temporary = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                SceneManager.SetActiveScene(temporary);
                var environment = new GameObject("CorridorHomeChoices Environment");
                var stage = environment.AddComponent<CorridorStageProgress>();
                stage.sectionCount = desc.checkpoints.Length;
                Transform geometry = Child(environment.transform, "Architecture and furniture");
                Transform childTemplate = Child(environment.transform, "Child template");
                Transform vacuumTemplate = Child(environment.transform, "Vacuum template");
                ReadMeshes(meshPath, desc, geometry, childTemplate, vacuumTemplate, materials, meshFolder);
                CreateColliders(desc.colliders, environment.transform);
                stage.movingActors = CreateActors(desc.actors, childTemplate, vacuumTemplate, environment.transform, stage);
                UnityEngine.Object.DestroyImmediate(childTemplate.gameObject);
                UnityEngine.Object.DestroyImmediate(vacuumTemplate.gameObject);
                Transform start = CreateMarkers(desc, environment.transform, stage);
                stage.refill = CreateRefill(desc.refill, environment.transform, stage);
                stage.goal = CreateGoal(desc.goal, environment.transform, stage);
                CreateLighting(desc.lights, environment.transform);

                string prefabPath = output + "/CorridorHomeChoices_Environment.prefab";
                if (!PrefabUtility.SaveAsPrefabAsset(environment, prefabPath))
                    throw new IOException("Could not save environment prefab: " + prefabPath);
                CreateDemo(start, stage);
                EditorUtility.DisplayProgressBar("Corridor Home Choices", "Saving separate demo scene", .96f);
                AssetDatabase.SaveAssets();
                if (!EditorSceneManager.SaveScene(temporary, scenePath))
                    throw new IOException("Unity could not save the demo scene: " + scenePath);
                saved = true;
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorUtility.DisplayDialog("Corridor Home Choices - build stopped", error.Message + "\n\nExisting scenes and Build Settings were not replaced. Check the complete package and retry.", "OK");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                if (temporary.IsValid() && temporary.isLoaded) EditorSceneManager.CloseScene(temporary, true);
            }
            if (!saved) return;
            AssetDatabase.Refresh();
            var asset = AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath);
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
            Debug.Log("Corridor Home Choices created: " + output + ". The environment prefab contains no player, camera, listener, or demo HUD.");
            bool open = EditorUtility.DisplayDialog("Corridor Home Choices is ready", "Saved a separate environment prefab and demo scene:\n" + output + "\n\nOpen the demo by itself? Unity will first offer to save modified scenes.", "Open demo", "Keep current scene");
            if (open && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        }

        static void ValidateDescription(Description d)
        {
            if (d == null || d.materials == null || d.colliders == null || d.markers == null || d.checkpoints == null || d.checkpoints.Length != 5 || d.refill == null || d.goal == null)
                throw new InvalidDataException("The five-choice stage manifest is incomplete.");
            bool start = false;
            foreach (var marker in d.markers) if (marker.name == "PlayerStart") start = true;
            if (!start) throw new InvalidDataException("The stage needs a PlayerStart marker.");
        }
        static void ValidateTextures(Description d)
        {
            foreach (var spec in d.materials)
            {
                if (string.IsNullOrEmpty(spec.texture)) continue;
                foreach (string suffix in new[] { "_BaseColor.png", "_Normal.png" })
                {
                    string path = Root + "/Textures/" + spec.texture + suffix;
                    if (!AssetDatabase.LoadAssetAtPath<Texture2D>(path)) throw new FileNotFoundException("Missing required texture: " + path);
                }
            }
        }
        static Dictionary<string, Material> CreateMaterials(MaterialSpec[] specs, Shader shader, bool urp, string folder)
        {
            var result = new Dictionary<string, Material>();
            for (int i = 0; i < specs.Length; i++)
            {
                var d = specs[i];
                if (result.ContainsKey(d.name)) throw new InvalidDataException("Duplicate material: " + d.name);
                var material = new Material(shader) { name = d.name };
                Color tint = string.IsNullOrEmpty(d.texture) ? C(d.color) : Color.white;
                tint.a = d.alpha;
                material.SetColor(urp ? "_BaseColor" : "_Color", tint);
                if (d.alpha < .99f)
                {
                    material.SetOverrideTag("RenderType", "Transparent");
                    material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                    material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    material.SetFloat("_ZWrite", 0f); material.renderQueue = (int)RenderQueue.Transparent;
                    if (urp) { material.SetFloat("_Surface", 1f); material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); }
                    else { material.SetFloat("_Mode", 2f); material.EnableKeyword("_ALPHABLEND_ON"); }
                    material.SetShaderPassEnabled("ShadowCaster", false);
                }
                material.SetFloat("_Metallic", d.metallic);
                material.SetFloat(urp ? "_Smoothness" : "_Glossiness", 1f - d.roughness);
                if (!string.IsNullOrEmpty(d.texture))
                {
                    material.SetTexture(urp ? "_BaseMap" : "_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "/Textures/" + d.texture + "_BaseColor.png"));
                    string normalPath = Root + "/Textures/" + d.texture + "_Normal.png";
                    var importer = AssetImporter.GetAtPath(normalPath) as TextureImporter;
                    if (importer != null && importer.textureType != TextureImporterType.NormalMap)
                    { importer.textureType = TextureImporterType.NormalMap; importer.SaveAndReimport(); }
                    material.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath));
                    material.SetFloat("_BumpScale", .2f); material.EnableKeyword("_NORMALMAP");
                }
                if (d.emission > 0f)
                {
                    material.EnableKeyword("_EMISSION"); material.SetColor("_EmissionColor", C(d.color) * d.emission);
                    material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                }
                SaveAsset(material, folder + "/" + i.ToString("D3") + "_" + SafeName(d.name) + ".mat");
                result.Add(d.name, material);
                EditorUtility.DisplayProgressBar("Corridor Home Choices", "Textured materials", .04f + .06f * (i + 1) / specs.Length);
            }
            return result;
        }

        static void ReadMeshes(string path, Description desc, Transform geometry, Transform childTemplate, Transform vacuumTemplate, Dictionary<string, Material> materials, string output)
        {
            var roomRoots = new Dictionary<string, Transform>();
            var pivots = new Dictionary<string, Vector3>();
            if (desc.childPivots != null) foreach (var p in desc.childPivots) pivots[p.name] = V(p.position);
            using (var reader = new BinaryReader(File.OpenRead(path)))
            {
                if (new string(reader.ReadChars(4)) != "CHM2") throw new InvalidDataException("Invalid CorridorHomeChoices mesh header.");
                int count = reader.ReadInt32();
                if (count <= 0 || count > 10000) throw new InvalidDataException("Invalid mesh group count.");
                for (int k = 0; k < count; k++)
                {
                    string room = reader.ReadString(), materialName = reader.ReadString();
                    int vertexCount = reader.ReadInt32(), indexCount = reader.ReadInt32();
                    if (vertexCount < 0 || vertexCount > 5000000 || indexCount < 0 || indexCount > 15000000 || indexCount % 3 != 0)
                        throw new InvalidDataException("Invalid mesh size: " + room);
                    var positions = new Vector3[vertexCount]; var normals = new Vector3[vertexCount]; var uv = new Vector2[vertexCount];
                    for (int i = 0; i < vertexCount; i++)
                    {
                        positions[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        normals[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        uv[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                    }
                    var indices = new int[indexCount];
                    for (int i = 0; i < indexCount; i++)
                    {
                        indices[i] = reader.ReadInt32();
                        if (indices[i] < 0 || indices[i] >= vertexCount) throw new InvalidDataException("Invalid triangle index: " + room);
                    }
                    var mesh = new Mesh { name = room + "_" + materialName, indexFormat = vertexCount > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                    mesh.vertices = positions; mesh.normals = normals; mesh.uv = uv; mesh.triangles = indices;
                    mesh.RecalculateBounds(); mesh.RecalculateTangents();
                    SaveAsset(mesh, output + "/" + k.ToString("D4") + "_" + SafeName(mesh.name) + ".asset");
                    bool childPart = room.StartsWith("Child_", StringComparison.Ordinal);
                    bool vacuumPart = room.StartsWith("Vacuum_", StringComparison.Ordinal);
                    if (!roomRoots.TryGetValue(room, out Transform parent))
                    {
                        parent = Child(childPart ? childTemplate : vacuumPart ? vacuumTemplate : geometry, room);
                        if (childPart && pivots.TryGetValue(room, out Vector3 pivot)) parent.localPosition = pivot;
                        roomRoots.Add(room, parent);
                    }
                    if (!materials.TryGetValue(materialName, out Material material)) throw new InvalidDataException("Missing mesh material: " + materialName);
                    Transform go = Child(parent, materialName);
                    go.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = go.gameObject.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material; renderer.receiveShadows = true;
                    if (!childPart && !vacuumPart)
                        GameObjectUtility.SetStaticEditorFlags(go.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
                    EditorUtility.DisplayProgressBar("Corridor Home Choices", "Building " + room, .12f + .63f * (k + 1) / count);
                }
                if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException("Unexpected trailing mesh data.");
            }
        }
        static void CreateColliders(ColliderSpec[] specs, Transform parent)
        {
            var root = Child(parent, "Architectural colliders");
            foreach (var spec in specs)
            {
                var collider = Child(root, spec.room + "_" + spec.name);
                collider.localPosition = V(spec.position); collider.localRotation = Quaternion.Euler(0f, spec.yaw, 0f);
                collider.gameObject.AddComponent<BoxCollider>().size = V(spec.size); collider.gameObject.isStatic = true;
                if (spec.hazard) collider.gameObject.AddComponent<CorridorHazard>();
            }
        }
        static CorridorChild[] CreateActors(ActorSpec[] specs, Transform childTemplate, Transform vacuumTemplate, Transform parent, CorridorStageProgress stage)
        {
            var result = new List<CorridorChild>();
            var root = Child(parent, "Moving obstacles");
            if (specs == null) return result.ToArray();
            foreach (var spec in specs)
            {
                bool vacuum = string.Equals(spec.kind, "vacuum", StringComparison.OrdinalIgnoreCase);
                Transform template = vacuum ? vacuumTemplate : childTemplate;
                if (template.GetComponentsInChildren<MeshRenderer>().Length == 0) throw new InvalidDataException("The actor mesh template is missing: " + spec.kind);
                var go = UnityEngine.Object.Instantiate(template.gameObject, root);
                go.name = spec.name; go.transform.localPosition = V(spec.pointA);
                float scale = spec.scale > 0f ? spec.scale : 1f;
                go.transform.localScale = Vector3.one * scale;
                var body = go.AddComponent<Rigidbody>(); body.isKinematic = true; body.useGravity = false;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                var triggerRoot = Child(go.transform, "Contact trigger");
                if (vacuum)
                {
                    Vector3 size = V(spec.size) / scale;
                    var physical = go.AddComponent<BoxCollider>(); physical.size = size; physical.center = Vector3.up * size.y * .5f;
                    var trigger = triggerRoot.gameObject.AddComponent<BoxCollider>(); trigger.size = size + Vector3.one * .04f;
                    trigger.center = physical.center; trigger.isTrigger = true;
                }
                else
                {
                    float height = (spec.height > 0f ? spec.height : 1.05f) / scale;
                    float radius = (spec.radius > 0f ? spec.radius : .18f) / scale;
                    var physical = go.AddComponent<CapsuleCollider>(); physical.height = height; physical.radius = radius; physical.center = Vector3.up * height * .5f;
                    var trigger = triggerRoot.gameObject.AddComponent<CapsuleCollider>(); trigger.height = height + .04f; trigger.radius = radius + .02f;
                    trigger.center = physical.center; trigger.isTrigger = true;
                }
                go.AddComponent<CorridorHazard>(); triggerRoot.gameObject.AddComponent<CorridorHazard>();
                var movement = go.AddComponent<CorridorChild>(); movement.stage = stage;
                movement.pointA = V(spec.pointA); movement.pointB = V(spec.pointB);
                movement.speed = Mathf.Max(.05f, spec.speed); movement.pause = Mathf.Max(0f, spec.pause);
                movement.anticipation = Mathf.Max(0f, spec.anticipation); movement.startDelay = Mathf.Max(0f, spec.startDelay);
                // モデルの正面は Blender の +Y で、Unity では +Z になる。
                movement.facesNegativeZ = false;
                movement.armL = go.transform.Find("Child_ArmL"); movement.armR = go.transform.Find("Child_ArmR");
                movement.legL = go.transform.Find("Child_LegL"); movement.legR = go.transform.Find("Child_LegR");
                result.Add(movement);
            }
            return result.ToArray();
        }
        static Transform CreateMarkers(Description desc, Transform parent, CorridorStageProgress stage)
        {
            var markers = Child(parent, "Invisible gameplay markers");
            Transform start = null;
            foreach (var spec in desc.markers)
            {
                var marker = Child(markers, spec.name); marker.localPosition = V(spec.position);
                marker.localRotation = Quaternion.Euler(0f, spec.yaw, 0f);
                if (spec.name == "PlayerStart") start = marker;
            }
            for (int i = 0; i < desc.checkpoints.Length; i++)
            {
                var spec = desc.checkpoints[i];
                var marker = Child(markers, "Merge " + (i + 1) + " - " + spec.name);
                // 書き出した AABB の大きさは、回転を含めてすでにワールド軸に揃っている。
                marker.localPosition = V(spec.position);
                var collider = marker.gameObject.AddComponent<BoxCollider>(); collider.size = V(spec.size); collider.isTrigger = true;
                var body = marker.gameObject.AddComponent<Rigidbody>(); body.isKinematic = true; body.useGravity = false;
                var checkpoint = marker.gameObject.AddComponent<CorridorCheckpoint>(); checkpoint.stage = stage; checkpoint.index = i;
            }
            return start;
        }
        static CorridorRefill CreateRefill(RefillSpec spec, Transform parent, CorridorStageProgress stage)
        {
            var marker = Child(parent, "Choice 3 - optional lounge water dispenser"); marker.localPosition = V(spec.position);
            var refill = marker.gameObject.AddComponent<CorridorRefill>(); refill.stage = stage;
            refill.amount = spec.amount; refill.range = spec.range; refill.maxUses = spec.maxUses;
            refill.holdSeconds = Mathf.Max(.1f, spec.holdSeconds);
            return refill;
        }
        static CorridorGoal CreateGoal(GoalSpec spec, Transform parent, CorridorStageProgress stage)
        {
            var marker = Child(parent, "Private room goal"); marker.localPosition = V(spec.position);
            var collider = marker.gameObject.AddComponent<BoxCollider>(); collider.size = V(spec.size); collider.isTrigger = true;
            var body = marker.gameObject.AddComponent<Rigidbody>(); body.isKinematic = true; body.useGravity = false;
            var goal = marker.gameObject.AddComponent<CorridorGoal>(); goal.stage = stage;
            return goal;
        }
        static void CreateLighting(LightSpec[] specs, Transform parent)
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.30f, .32f, .35f);
            RenderSettings.ambientEquatorColor = new Color(.24f, .22f, .19f);
            RenderSettings.ambientGroundColor = new Color(.13f, .115f, .10f);
            RenderSettings.ambientIntensity = 1f; RenderSettings.fog = false;
            var root = Child(parent, "Warm interior lighting");
            var lights = new List<Light>();
            if (specs != null) foreach (var spec in specs)
            {
                var go = Child(root, spec.name); go.localPosition = V(spec.position);
                var light = go.gameObject.AddComponent<Light>(); light.type = LightType.Point; light.color = C(spec.color);
                light.range = spec.range; light.intensity = spec.intensity * 1.35f; light.shadows = LightShadows.None;
                light.shadowBias = .025f; light.shadowNormalBias = .15f; light.lightmapBakeType = LightmapBakeType.Realtime;
                lights.Add(light);
            }
            root.gameObject.AddComponent<CorridorLightBudget>().lights = lights.ToArray();
        }
        static void CreateDemo(Transform start, CorridorStageProgress stage)
        {
            var player = new GameObject("Keyboard demo player - replace for integration");
            player.transform.SetPositionAndRotation(start.position, start.rotation);
            var capsule = player.AddComponent<CharacterController>(); capsule.height = 1.7f; capsule.radius = .25f;
            capsule.center = Vector3.up * .85f; capsule.stepOffset = .05f; capsule.skinWidth = .02f;
            Transform view = Child(player.transform, "Demo camera - eye 1.58 m"); view.localPosition = Vector3.up * 1.58f; view.tag = "MainCamera";
            var camera = view.gameObject.AddComponent<Camera>(); camera.fieldOfView = 65f; camera.nearClipPlane = .035f; camera.farClipPlane = 120f;
            view.gameObject.AddComponent<AudioListener>();
            var movement = player.AddComponent<CorridorWalkthrough>(); movement.view = view; movement.stage = stage;
            var contact = player.AddComponent<CorridorContact>(); contact.stage = stage;
            var demo = player.AddComponent<CorridorDemoWater>(); demo.stage = stage; demo.contact = contact;
            demo.refill = stage.refill; demo.goal = stage.goal; demo.movement = movement;
            demo.startPosition = start.position; demo.startRotation = start.rotation;
        }

        static void EnsureAssetFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || (path != "Assets" && !path.StartsWith("Assets/", StringComparison.Ordinal)))
                throw new InvalidDataException("Output must stay under Assets: " + path);
            if (AssetDatabase.IsValidFolder(path)) return;
            int separator = path.LastIndexOf('/');
            if (separator < 0) throw new DirectoryNotFoundException("Unity Assets folder is unavailable.");
            string parent = path.Substring(0, separator); EnsureAssetFolder(parent);
            string created = CreateAssetFolder(parent, path.Substring(separator + 1));
            if (!string.Equals(created, path, StringComparison.Ordinal)) throw new IOException("A conflicting asset prevents creation of: " + path);
        }
        static string CreateAssetFolder(string parent, string name)
        {
            if (string.IsNullOrEmpty(parent) || (parent != "Assets" && !parent.StartsWith("Assets/", StringComparison.Ordinal)) || !AssetDatabase.IsValidFolder(parent))
                throw new DirectoryNotFoundException("Unity parent folder is not registered: " + parent);
            if (string.IsNullOrEmpty(name) || name == "." || name == ".." || name.IndexOfAny(new[] { '/', '\\' }) >= 0)
                throw new InvalidDataException("Invalid folder name: " + name);
            string guid = AssetDatabase.CreateFolder(parent, name);
            string path = string.IsNullOrEmpty(guid) ? null : AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path) || !path.StartsWith(parent + "/", StringComparison.Ordinal) || !AssetDatabase.IsValidFolder(path))
                throw new IOException("Unity could not create a folder below: " + parent);
            return path;
        }
        static void SaveAsset(UnityEngine.Object asset, string path)
        {
            string folder = path.Substring(0, path.LastIndexOf('/'));
            if (!path.StartsWith(Root + "/Generated/", StringComparison.Ordinal) || !AssetDatabase.IsValidFolder(folder))
                throw new IOException("Output asset folder is not ready: " + path);
            AssetDatabase.CreateAsset(asset, path);
            if (!string.Equals(AssetDatabase.GetAssetPath(asset), path, StringComparison.Ordinal))
                throw new IOException("Unity could not save: " + path);
        }
        static string SafeName(string value)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) value = value.Replace(c, '_');
            return value.Replace('/', '_').Replace('\\', '_');
        }
        static Transform Child(Transform parent, string name)
        { var child = new GameObject(name).transform; child.SetParent(parent, false); return child; }
    }
}
