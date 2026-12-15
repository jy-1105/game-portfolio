using System.Collections.Generic;
using System.IO;
using System.Linq;
using CorridorHospital;
using CupCaper.TitleUI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// 分岐付き住宅シーンを複製し、プレイヤー・UI・音声を引き継いで病院ステージを作る。
public static class CorridorHospitalGameplayBuilder
{
    const string SourceScenePath = "Assets/Scenes/CorridorHomeChoices_Gameplay.unity";
    public const string TargetScenePath = "Assets/Scenes/CorridorHospital_Gameplay.unity";
    const string TargetSceneName = "CorridorHospital_Gameplay";
    const string TitleScenePath = "Assets/Scenes/Title.unity";
    const string EnvironmentPrefabPath = "Assets/Game/Stages/Hospital/CorridorHospital/Generated/Hospital/CorridorHospital_Environment.prefab";
    const string StageId = "CorridorHospital";
    const string TitleFontPath = "Assets/Game/UI/CupCaperTitleUI/Fonts/MPLUSRounded1c-Bold.ttf";
    const string HospitalButtonName = "Hospital Start";

    [MenuItem("Tools/Cup Game/Scene Build/Build CorridorHospital Gameplay Scene")]
    static void BuildFromMenu()
    {
        if (File.Exists(TargetScenePath) &&
            !EditorUtility.DisplayDialog("Cup Game", "Rebuild " + TargetScenePath + "?\nChanges made by hand and its bake link will be lost.", "Rebuild", "Cancel"))
            return;
        Build();
    }

    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogError("CorridorHospital: stop Play mode first.");
            return;
        }

        var environmentPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(EnvironmentPrefabPath);
        if (environmentPrefab == null || !File.Exists(SourceScenePath))
        {
            Debug.LogError("CorridorHospital: missing source. Run Tools > Corridor Hospital > 1 Build New Demo Scene first.");
            return;
        }

        if (Enumerable.Range(0, SceneManager.sceneCount).Any(i => SceneManager.GetSceneAt(i).isDirty))
        {
            Debug.LogError("CorridorHospital: save the open scene first.");
            return;
        }

        File.Copy(SourceScenePath, TargetScenePath, true);
        AssetDatabase.ImportAsset(TargetScenePath, ImportAssetOptions.ForceSynchronousImport);
        Scene scene = EditorSceneManager.OpenScene(TargetScenePath, OpenSceneMode.Single);

        var state = Object.FindObjectOfType<GameStateManager>(true);
        var runner = Object.FindObjectOfType<AutoRunner90TurnController>(true);
        var oldBridge = Object.FindObjectOfType<CorridorChoicesGameBridge>(true);
        var oldStage = Object.FindObjectOfType<CorridorHomeChoices.CorridorStageProgress>(true);
        if (state == null || runner == null || oldBridge == null || oldStage == null)
        {
            Debug.LogError("CorridorHospital: the copied scene is missing GameStateManager, the runner, the bridge or the house map.");
            return;
        }

        GameObject player = runner.gameObject;
        GameObject manager = state.gameObject;
        Text guide = oldBridge.refillPromptText;

        var environment = (GameObject)PrefabUtility.InstantiatePrefab(environmentPrefab, scene);
        environment.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        environment.transform.localScale = Vector3.one; // 病院の寸法はメートル単位で作られている。
        var stage = environment.GetComponent<HospitalStage>();
        SeparateCoplanarFaces(stage.transform.Find("Architecture and furniture"), LightingFolder + "/TrimMeshes");
        AddDispenserLight(stage);

        // 住宅用の経路補助を外し、A/Dで自由に曲がれるようにする。
        var controller = player.GetComponent<CharacterController>();
        float rootHeight = controller.skinWidth - (controller.center.y - controller.height * 0.5f);

        runner.routeAssist = null;
        Record(runner);

        foreach (var assist in player.GetComponents<ChoiceRouteAssist>()) Object.DestroyImmediate(assist);
        foreach (var contact in player.GetComponents<CorridorHomeChoices.CorridorContact>()) Object.DestroyImmediate(contact);

        var bridge = manager.AddComponent<HospitalGameBridge>();
        bridge.waterSystem = manager.GetComponent<WaterSystem>();
        bridge.gameStateManager = state;
        bridge.uiManager = manager.GetComponent<UIManager>();
        bridge.runner = runner;
        bridge.disturbance = Object.FindObjectOfType<CupDisturbanceSystem>(true);
        bridge.cupController = Object.FindObjectOfType<CupController>(true);
        bridge.haptics = Object.FindObjectOfType<HapticFeedbackController>(true);
        bridge.stage = stage;
        bridge.player = player.transform;
        bridge.guideText = guide;
        ConfigureForHospital(guide);
        UseHospitalBalance(bridge.waterSystem.balance);
        bridge.playerRootHeight = rootHeight;
        bridge.minWaterRatioToClear = oldBridge.minWaterRatioToClear;

        var doorCloser = manager.GetComponent<HospitalChoiceDoorCloser>();
        if (doorCloser == null) doorCloser = manager.AddComponent<HospitalChoiceDoorCloser>();
        doorCloser.stage = stage;
        doorCloser.player = player.transform;
        doorCloser.closeClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Game/Stages/Hospital/CorridorHospital/Audio/DoorMotor.wav");

        var judge = Object.FindObjectOfType<CupCorrectionJudge>(true);
        judge.SetExternalTiltSource(bridge);
        EditorUtility.SetDirty(judge);

        var results = manager.GetComponent<GameResultPresenter>();
        if (results != null)
        {
            var resultSettings = new SerializedObject(results);
            resultSettings.FindProperty("corridorBridge").objectReferenceValue = null;
            resultSettings.FindProperty("choicesBridge").objectReferenceValue = null;
            resultSettings.FindProperty("hospitalBridge").objectReferenceValue = bridge;
            // 自己ベストはステージごとに記録する。
            resultSettings.FindProperty("stageId").stringValue = StageId;
            resultSettings.ApplyModifiedProperties();
        }

        foreach (var surfaces in Object.FindObjectsOfType<FootstepSurfaceResolver>(true))
        {
            surfaces.space = environment.transform;
            surfaces.zones = new FootstepSurfaceResolver.Zone[0];
            EditorUtility.SetDirty(surfaces);
        }

        // 住宅ステージ固有の環境と照明を外す。
        Object.DestroyImmediate(oldBridge);
        Object.DestroyImmediate(PrefabUtility.GetOutermostPrefabInstanceRoot(oldStage.gameObject));
        var lighting = GameObject.Find("Lighting");
        if (lighting != null) Object.DestroyImmediate(lighting);

        Lightmapping.lightingDataAsset = null;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, TargetScenePath);
        AddToBuildSettings();
        AddTitleButton();
        AssetDatabase.SaveAssets();
        Report(scene, stage);
    }

    sealed class PlaneFace
    {
        public int renderer, material, triangle, rank;
        public float box;
        public Vector3 normal;
        public Vector2 min, max;
    }

    // 壁や枠の面が重なってちらつくのを防ぐ。元メッシュを複製し、重なる三角形の頂点だけを法線方向にずらす。
    public static string SeparateCoplanarFaces(Transform root, string meshFolder, float offset = 0.002f)
    {
        MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(true)
            .Where(r => r.gameObject.isStatic && r.GetComponent<MeshFilter>() != null && r.GetComponent<MeshFilter>().sharedMesh != null)
            .ToArray();
        var planes = new Dictionary<long, List<PlaneFace>>();

        for (int r = 0; r < renderers.Length; r++)
        {
            Mesh mesh = renderers[r].GetComponent<MeshFilter>().sharedMesh;
            Vector3[] vertices = mesh.vertices;
            Matrix4x4 toWorld = renderers[r].localToWorldMatrix;
            for (int i = 0; i < vertices.Length; i++) vertices[i] = toWorld.MultiplyPoint3x4(vertices[i]);

            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                string name = MaterialName(renderers[r], s);
                int rank = name.Contains("Wall") || name.Contains("Plaster") || name.Contains("Ceiling") ? 0 : 1;
                int[] triangles = mesh.GetTriangles(s);
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    Vector3 a = vertices[triangles[t]], b = vertices[triangles[t + 1]], c = vertices[triangles[t + 2]];
                    Vector3 cross = Vector3.Cross(b - a, c - a);
                    if (cross.magnitude * 0.5f < 0.0002f) continue;
                    Vector3 normal = cross.normalized;
                    int axis = FindAlignedAxis(normal);
                    if (axis < 0) continue;

                    int u = (axis + 1) % 3, v = (axis + 2) % 3;
                    long key = ((long)(axis * 2 + (normal[axis] > 0f ? 1 : 0)) << 40) + Mathf.RoundToInt(a[axis] / 0.0005f) + (1L << 30);
                    var min = new Vector2(Mathf.Min(a[u], b[u], c[u]), Mathf.Min(a[v], b[v], c[v]));
                    var max = new Vector2(Mathf.Max(a[u], b[u], c[u]), Mathf.Max(a[v], b[v], c[v]));
                    if (!planes.TryGetValue(key, out var list))
                    {
                        list = new List<PlaneFace>();
                        planes[key] = list;
                    }
                    list.Add(new PlaneFace
                    {
                        renderer = r,
                        material = s,
                        triangle = t,
                        rank = rank,
                        normal = normal,
                        min = min,
                        max = max,
                        box = (max.x - min.x) * (max.y - min.y)
                    });
                }
            }
        }

        var lifted = new Dictionary<long, Vector3>();
        var touched = new HashSet<int>();
        int deepest = 0;

        static bool Overlaps(PlaneFace f, PlaneFace g)
        {
            float width = Mathf.Min(f.max.x, g.max.x) - Mathf.Max(f.min.x, g.min.x);
            float height = Mathf.Min(f.max.y, g.max.y) - Mathf.Max(f.min.y, g.min.y);
            return width > 0f && height > 0f && width * height >= 0.001f;
        }

        // 壁を最下層に置き、重なる面を一層ずつ浮かせる。
        foreach (var direction in planes.GroupBy(entry => entry.Key >> 40))
        {
            long[] keys = direction.Select(entry => entry.Key).OrderBy(key => key).ToArray();
            for (int start = 0; start < keys.Length;)
            {
                int end = start + 1;
                while (end < keys.Length && keys[end] == keys[end - 1] + 1) end++;

                var faces = keys.Skip(start).Take(end - start).SelectMany(key => planes[key])
                    .OrderBy(face => face.rank).ThenByDescending(face => face.box)
                    .ThenBy(face => face.renderer).ThenBy(face => face.material).ToList();
                var layers = new int[faces.Count];
                for (int i = 0; i < faces.Count; i++)
                {
                    // 小さな面はずらすと段差が目立つため、そのまま残す。
                    if (faces[i].box < 0.01f || Mathf.Max(faces[i].max.x - faces[i].min.x, faces[i].max.y - faces[i].min.y) < 0.4f) continue;
                    for (int j = 0; j < i; j++)
                    {
                        if (faces[i].renderer == faces[j].renderer && faces[i].material == faces[j].material) continue;
                        if (layers[j] >= layers[i] && Overlaps(faces[i], faces[j])) layers[i] = layers[j] + 1;
                    }
                    if (layers[i] == 0) continue;
                    deepest = Mathf.Max(deepest, layers[i]);
                    lifted[((long)faces[i].renderer << 44) | ((long)faces[i].material << 32) | (uint)faces[i].triangle] = faces[i].normal * layers[i];
                    touched.Add(faces[i].renderer);
                }
                start = end;
            }
        }

        if (touched.Count > 0 && !AssetDatabase.IsValidFolder(meshFolder))
            AssetDatabase.CreateFolder(Path.GetDirectoryName(meshFolder).Replace('\\', '/'), Path.GetFileName(meshFolder));

        int liftedCount = 0;
        foreach (int r in touched)
        {
            MeshRenderer renderer = renderers[r];
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            Mesh copy = Object.Instantiate(filter.sharedMesh);

            var vertices = new List<Vector3>(copy.vertices);
            var normals = new List<Vector3>(copy.normals);
            var tangents = new List<Vector4>(copy.tangents);
            var colors = new List<Color>(copy.colors);
            var uvs = new List<Vector4>[4];
            for (int k = 0; k < 4; k++)
            {
                uvs[k] = new List<Vector4>();
                copy.GetUVs(k, uvs[k]);
            }

            int Clone(int index, Vector3 shift)
            {
                vertices.Add(vertices[index] + shift);
                if (normals.Count > 0) normals.Add(normals[index]);
                if (tangents.Count > 0) tangents.Add(tangents[index]);
                if (colors.Count > 0) colors.Add(colors[index]);
                foreach (var uv in uvs) if (uv.Count > 0) uv.Add(uv[index]);
                return vertices.Count - 1;
            }

            var result = new List<int>[copy.subMeshCount];
            for (int s = 0; s < copy.subMeshCount; s++)
            {
                int[] triangles = copy.GetTriangles(s);
                var output = new List<int>(triangles.Length);
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    long key = ((long)r << 44) | ((long)s << 32) | (uint)t;
                    if (lifted.TryGetValue(key, out Vector3 normal))
                    {
                        Vector3 shift = renderer.transform.InverseTransformVector(normal * offset);
                        output.Add(Clone(triangles[t], shift));
                        output.Add(Clone(triangles[t + 1], shift));
                        output.Add(Clone(triangles[t + 2], shift));
                        liftedCount++;
                        continue;
                    }
                    output.Add(triangles[t]);
                    output.Add(triangles[t + 1]);
                    output.Add(triangles[t + 2]);
                }
                result[s] = output;
            }

            copy.indexFormat = vertices.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : copy.indexFormat;
            copy.SetVertices(vertices);
            if (normals.Count > 0) copy.SetNormals(normals);
            if (tangents.Count > 0) copy.SetTangents(tangents);
            if (colors.Count > 0) copy.SetColors(colors);
            for (int k = 0; k < 4; k++) if (uvs[k].Count > 0) copy.SetUVs(k, uvs[k]);
            for (int s = 0; s < result.Length; s++) copy.SetTriangles(result[s], s, false);
            copy.RecalculateBounds();

            string path = meshFolder + "/Trim_" + r.ToString("D3") + ".asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(copy, path);
            filter.sharedMesh = copy;
            EditorUtility.SetDirty(filter);
            Record(filter);
        }
        AssetDatabase.SaveAssets();

        string report = "meshes " + touched.Count + "/" + renderers.Length + ", faces lifted " + liftedCount + ", deepest layer " + deepest;
        Debug.Log("Coplanar faces: " + report);
        return report;
    }

    static int FindAlignedAxis(Vector3 normal)
    {
        const float axisAlignment = 0.999f;
        if (Mathf.Abs(normal.x) > axisAlignment) return 0;
        if (Mathf.Abs(normal.y) > axisAlignment) return 1;
        if (Mathf.Abs(normal.z) > axisAlignment) return 2;
        return -1;
    }

    static string MaterialName(MeshRenderer renderer, int subMesh)
    {
        Material[] materials = renderer.sharedMaterials;
        return materials[Mathf.Min(subMesh, materials.Length - 1)].name;
    }

    const string StageBalancePath = "Assets/Game/Settings/GameBalance_CorridorHospital.asset";

    // 住宅側の設定に影響しないよう、病院シーンの参照を専用のバランス設定に差し替える。
    public static void UseHospitalBalance(GameBalance source)
    {
        var balance = AssetDatabase.LoadAssetAtPath<GameBalance>(StageBalancePath);
        if (balance == null)
        {
            AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(source), StageBalancePath);
            balance = AssetDatabase.LoadAssetAtPath<GameBalance>(StageBalancePath);
            balance.turnCost = 3f;
            EditorUtility.SetDirty(balance);
            AssetDatabase.SaveAssets();
        }

        Scene scene = SceneManager.GetActiveScene();
        foreach (MonoBehaviour behaviour in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true)))
        {
            if (behaviour == null) continue;
            var serialized = new SerializedObject(behaviour);
            SerializedProperty property = serialized.GetIterator();
            bool changed = false;
            while (property.NextVisible(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference || !(property.objectReferenceValue is GameBalance)) continue;
                property.objectReferenceValue = balance;
                changed = true;
            }
            if (changed) serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    public static Light AddDispenserLight(HospitalStage stage)
    {
        HospitalDefinition definition = HospitalDefinition.Parse(stage.definitionAsset.text);
        HospitalRefill refill = definition.refill;
        Vector3 dispenser = stage.transform.TransformPoint(HospitalDefinition.Vector(refill.dispenserPosition));
        Vector3 service = stage.transform.TransformPoint(definition.Route(refill.routeId).Sample(refill.distanceAlongRoute, out _));
        Vector3 toRoom = (service - dispenser).normalized;

        GameObject existing = GameObject.Find("DispenserSpotlight");
        if (existing != null) Object.DestroyImmediate(existing);

        var go = new GameObject("DispenserSpotlight");
        go.transform.position = new Vector3(dispenser.x + toRoom.x * 0.4f, 2.6f, dispenser.z + toRoom.z * 0.4f);
        go.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
        var light = go.AddComponent<Light>();
        light.type = LightType.Spot;
        light.spotAngle = 70f;
        light.innerSpotAngle = 40f;
        light.color = new Color(0.72f, 0.88f, 1f);
        light.intensity = 8f;
        light.range = 5f;
        light.shadows = LightShadows.None;
        light.renderMode = LightRenderMode.ForcePixel;
        light.lightmapBakeType = LightmapBakeType.Realtime;
        return light;
    }

    // 明るい床の上でも案内文が読めるようにする。
    public static void ConfigureForHospital(Text guide)
    {
        if (guide == null) return;
        var outline = guide.GetComponent<Outline>();
        if (outline == null) outline = guide.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(0f, 0.08f, 0.12f, 0.9f);
        outline.effectDistance = new Vector2(2f, -2f);
        EditorUtility.SetDirty(outline);
    }

    const string SourceLightingPath = "Assets/Game/Stages/Hospital/CorridorHospital/Generated/Hospital/HospitalLighting.lighting";
    const string LightingFolder = "Assets/Game/Stages/Hospital/CorridorHospital/Generated/Gameplay";
    const string LightingPath = LightingFolder + "/CorridorHospital_Gameplay.lighting";
    public static string BakeStatusPath => Path.Combine(Application.dataPath, "..", "Temp", "hospital_bake.status");
    static bool bakeWatching;

    // 扉やカートが動く場所は混合ライトを使い、可動物の影を残す。
    [MenuItem("Tools/Cup Game/Scene Build/Bake CorridorHospital Gameplay Lighting")]
    public static void Bake()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || Lightmapping.isRunning ||
            SceneManager.sceneCount != 1 || scene.path != TargetScenePath)
        {
            Debug.LogError("CorridorHospital: open only " + TargetScenePath + " in Edit mode, with no bake running.");
            return;
        }

        var stage = Object.FindObjectOfType<HospitalStage>(true);

        if (!AssetDatabase.IsValidFolder(LightingFolder))
            AssetDatabase.CreateFolder("Assets/Game/Stages/Hospital/CorridorHospital/Generated", "Gameplay");
        if (!File.Exists(LightingPath)) AssetDatabase.CopyAsset(SourceLightingPath, LightingPath);
        var settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(LightingPath);
        settings.autoGenerate = false;
        settings.ao = true;
        settings.aoMaxDistance = 0.6f;
        settings.aoExponentIndirect = 1.2f;
        settings.aoExponentDirect = 0f;
        // 壁パネルの継ぎ目に色むらが出るため、Optixは使わない。
        settings.filteringMode = LightingSettings.FilterMode.Advanced;
        settings.denoiserTypeDirect = LightingSettings.DenoiserType.OpenImage;
        settings.denoiserTypeIndirect = LightingSettings.DenoiserType.OpenImage;
        settings.denoiserTypeAO = LightingSettings.DenoiserType.OpenImage;
        EditorUtility.SetDirty(settings);
        Lightmapping.SetLightingSettingsForScene(scene, settings);

        RenderSettings.skybox = null;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.51f, 0.55f, 0.57f);
        RenderSettings.ambientEquatorColor = new Color(0.39f, 0.42f, 0.40f);
        RenderSettings.ambientGroundColor = new Color(0.24f, 0.25f, 0.23f);

        var camera = Object.FindObjectOfType<AutoRunner90TurnController>(true).GetComponentInChildren<Camera>(true);
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.65f, 0.73f, 0.76f);
        Record(camera);

        Light[] lights = stage.transform.Find("Authored room lights").GetComponentsInChildren<Light>(true);
        foreach (Light light in lights)
        {
            light.enabled = true;
            light.lightmapBakeType = LightmapBakeType.Baked;
            light.shadows = LightShadows.Soft;
            light.shadowRadius = 0.2f;
            light.shadowStrength = 1f;
        }
        foreach (Vector3 point in MovingActorPoints(stage))
        {
            Light nearest = lights.OrderBy(l => (l.transform.position - point).sqrMagnitude).First();
            nearest.lightmapBakeType = LightmapBakeType.Mixed;
        }
        foreach (Light light in lights)
        {
            EditorUtility.SetDirty(light);
            Record(light);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        AssetDatabase.SaveAssets();
        EditorSceneManager.SaveScene(scene);

        File.WriteAllText(BakeStatusPath, "RUNNING");
        Lightmapping.bakeCompleted -= OnBakeCompleted;
        Lightmapping.bakeCompleted += OnBakeCompleted;
        if (!Lightmapping.BakeAsync())
        {
            File.WriteAllText(BakeStatusPath, "NOT_STARTED");
            return;
        }
        bakeWatching = true;
        EditorApplication.update -= WatchBake;
        EditorApplication.update += WatchBake;
    }

    static System.Collections.Generic.IEnumerable<Vector3> MovingActorPoints(HospitalStage stage)
    {
        HospitalDefinition definition = HospitalDefinition.Parse(stage.definitionAsset.text);
        foreach (HospitalDoor door in definition.doors)
            yield return stage.transform.TransformPoint(HospitalDefinition.Vector(door.position));
        foreach (HospitalEncounter e in definition.encounters)
        {
            float distance = e.crossingDistanceAlongRoute > 0f ? e.crossingDistanceAlongRoute : e.impactDistanceAlongRoute;
            yield return stage.transform.TransformPoint(definition.Route(e.routeId).Sample(distance, out _));
        }
    }

    static void OnBakeCompleted()
    {
        Lightmapping.bakeCompleted -= OnBakeCompleted;
        bakeWatching = false;
        EditorApplication.update -= WatchBake;
        Scene scene = SceneManager.GetActiveScene();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        File.WriteAllText(BakeStatusPath, "COMPLETED");
    }

    static void WatchBake()
    {
        if (!bakeWatching || Lightmapping.isRunning) return;
        bakeWatching = false;
        EditorApplication.update -= WatchBake;
        if (File.ReadAllText(BakeStatusPath) == "RUNNING") File.WriteAllText(BakeStatusPath, "STOPPED_WITHOUT_COMPLETION");
    }

    static void AddTitleButton()
    {
        Scene active = SceneManager.GetActiveScene();
        Scene title = EditorSceneManager.OpenScene(TitleScenePath, OpenSceneMode.Additive);
        TitleScreenController controller = title.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<TitleScreenController>(true)).FirstOrDefault();

        if (controller == null || controller.startButton == null || controller.quitButton == null)
        {
            Debug.LogError("CorridorHospital: TitleScreenController or its buttons were not found.");
        }
        else
        {
            controller.hospitalSceneName = TargetSceneName;
            if (controller.hospitalButton == null) controller.hospitalButton = CloneStartButton(controller.startButton);
            LayoutTitleButtons(controller);
            EditorUtility.SetDirty(controller);
            EditorSceneManager.MarkSceneDirty(title);
            EditorSceneManager.SaveScene(title);
        }

        SceneManager.SetActiveScene(active);
        EditorSceneManager.CloseScene(title, true);
    }

    static Button CloneStartButton(Button start)
    {
        GameObject clone = Object.Instantiate(start.gameObject, start.transform.parent);
        clone.name = HospitalButtonName;
        clone.transform.SetSiblingIndex(start.transform.GetSiblingIndex() + 1);

        Transform label = clone.transform.Find("Label");
        var image = label.GetComponent<Image>();
        Color color = image.color;
        Object.DestroyImmediate(image);
        var text = label.gameObject.AddComponent<Text>();
        text.font = AssetDatabase.LoadAssetAtPath<Font>(TitleFontPath);
        text.text = "病院ステージ";
        text.fontSize = 36;
        text.color = color;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow; // 行の高さがラベルの46pxを超える。
        text.raycastTarget = false;
        return clone.GetComponent<Button>();
    }

    // 音量欄の位置は維持し、上部に3行を収める。
    static void LayoutTitleButtons(TitleScreenController controller)
    {
        const float top = -462f, step = 86f, height = 76f;
        Button[] rows = { controller.startButton, controller.hospitalButton, controller.quitButton };
        for (int i = 0; i < rows.Length; i++)
        {
            var rect = (RectTransform)rows[i].transform;
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, top - step * i);
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, height);
            foreach (RectTransform child in rect)
            {
                if (child.name == "Left Border" || child.name == "Right Border")
                    child.sizeDelta = new Vector2(child.sizeDelta.x, height);
                else if (child.name == "Bottom Border")
                    child.anchoredPosition = new Vector2(child.anchoredPosition.x, 1f - height);
                else if (child.name == "Label")
                    child.anchoredPosition = new Vector2(child.anchoredPosition.x, -(height - child.rect.height) * 0.5f);
            }
            EditorUtility.SetDirty(rect);
        }

        Selectable slider = controller.masterVolumeSlider;
        SetNavigation(controller.startButton, slider, controller.hospitalButton);
        SetNavigation(controller.hospitalButton, controller.startButton, controller.quitButton);
        SetNavigation(controller.quitButton, controller.hospitalButton, slider);
        if (slider != null)
        {
            Navigation nav = slider.navigation;
            nav.selectOnUp = controller.quitButton;
            nav.selectOnDown = controller.startButton;
            slider.navigation = nav;
            EditorUtility.SetDirty(slider);
        }
    }

    static void SetNavigation(Selectable target, Selectable up, Selectable down)
    {
        Navigation nav = target.navigation;
        nav.mode = Navigation.Mode.Explicit;
        nav.selectOnUp = up;
        nav.selectOnDown = down;
        target.navigation = nav;
        EditorUtility.SetDirty(target);
    }

    static void AddToBuildSettings()
    {
        var scenes = EditorBuildSettings.scenes.ToList();
        if (scenes.Any(s => s.path == TargetScenePath)) return;
        scenes.Add(new EditorBuildSettingsScene(TargetScenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    static void Record(Object target)
    {
        if (PrefabUtility.IsPartOfPrefabInstance(target))
            PrefabUtility.RecordPrefabInstancePropertyModifications(target);
    }

    static void Report(Scene scene, HospitalStage stage)
    {
        var objects = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>(true)).ToArray();
        int missingScripts = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
            .Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject));

        int missingReferences = 0;
        foreach (MonoBehaviour behaviour in objects.Where(b => b != null))
        {
            SerializedProperty property = new SerializedObject(behaviour).GetIterator();
            while (property.NextVisible(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference ||
                    property.objectReferenceValue != null || property.objectReferenceInstanceIDValue == 0) continue;
                missingReferences++;
                Debug.LogError("CorridorHospital: missing reference " + behaviour.GetType().Name + "." + property.propertyPath + " on " + behaviour.name, behaviour);
            }
        }

        Debug.Log("CorridorHospital: built " + TargetScenePath +
                  " | root scale " + stage.transform.localScale +
                  " | Cameras " + Object.FindObjectsOfType<Camera>(true).Length +
                  ", AudioListeners " + Object.FindObjectsOfType<AudioListener>(true).Length +
                  ", EventSystems " + Object.FindObjectsOfType<EventSystem>(true).Length +
                  ", GameStateManagers " + Object.FindObjectsOfType<GameStateManager>(true).Length +
                  ", ResultPresenters " + Object.FindObjectsOfType<GameResultPresenter>(true).Length +
                  ", Bridges " + Object.FindObjectsOfType<HospitalGameBridge>(true).Length +
                  ", HospitalStages " + Object.FindObjectsOfType<HospitalStage>(true).Length +
                  ", DemoHUD " + Object.FindObjectsOfType<HospitalDemoHUD>(true).Length +
                  ", AutoWalkers " + Object.FindObjectsOfType<HospitalAutoWalker>(true).Length +
                  " | missing scripts " + missingScripts + ", missing references " + missingReferences);
    }
}
