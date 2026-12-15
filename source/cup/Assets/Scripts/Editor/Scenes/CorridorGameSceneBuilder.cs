using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using CorridorHome;

// 住宅ステージをシーンとして保存し、プレイヤーとHUDをプレハブ化する。再生成すると既存の生成物を上書きする。
public static class CorridorGameSceneBuilder
{
    const string Root = "Assets/Game";
    const string PrefabFolder = Root + "/Prefabs";
    const string GeneratedFolder = Root + "/Generated";
    const string SettingsFolder = Root + "/Settings";
    const string BalancePath = SettingsFolder + "/GameBalance.asset";
    const string ScenePath = "Assets/Scenes/CorridorHome_Main.unity";
    const string CorridorPrefabPath = "Assets/Game/Stages/Home/CorridorHome/Generated/Corridor/CorridorHome.prefab";
    const string WaterHudTextureFolder = "Assets/Game/UI/CupCaperWaterHUD/Textures";
    const string ChallengeFeedbackSpriteFolder = "Assets/Mizunowa/Sprites";
    const string CupPrefabGuid = "8dfa0d45cd834394f8c62eec3b88c8c4";

    // プロトタイプと操作感を合わせるための初期値。
    const float ForwardSpeed = 4f;

    // 結合メッシュから給水テーブルだけを抜き出し、給水側がキッチン入口を向くように置く。
    static readonly Vector3 TableSourceMin = new Vector3(17.7f, -0.01f, 57.2f);
    static readonly Vector3 TableSourceMax = new Vector3(19.3f, 1.4f, 59.8f);
    static readonly Vector3 TableTargetPosition = new Vector3(16.5f, 0f, 58f);
    const float TableTargetYaw = -90f;
    // キッチンのどの経路からも給水できる最小の余裕幅。
    const float TableApproachMargin = 3f;
    static CupGameFactory.CupRigSettings RigSettings(GameObject cupPrefab) => new CupGameFactory.CupRigSettings
    {
        cupPrefab = cupPrefab,
        cupHolderLocalPosition = new Vector3(0.3f, -0.14f, 1f),
        cupLocalRotationEuler = new Vector3(0f, 90f, 0f),
        showHand = true,
        waterFillWidthRatio = 0.78f,
        waterRestHeightRatio = 0.38f,
        useLiquidShader = true
    };

    [MenuItem("Tools/Cup Game/Scene Build/Build CorridorHome Main Scene")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Cup Game", "Stop Play mode first.", "OK");
            return;
        }

        GameObject corridorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CorridorPrefabPath);
        if (corridorPrefab == null)
        {
            EditorUtility.DisplayDialog("Cup Game", "Map prefab not found:\n" + CorridorPrefabPath, "OK");
            return;
        }

        if (File.Exists(ScenePath) &&
            !EditorUtility.DisplayDialog("Cup Game",
                "Rebuild " + ScenePath + "?\n\nThe scene, Player/HUD prefabs and generated materials are overwritten. " +
                "Changes made by hand inside them will be lost (GameBalance.asset is kept).", "Rebuild", "Cancel"))
            return;

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        EnsureFolder(Root);
        EnsureFolder(PrefabFolder);
        EnsureFolder(GeneratedFolder);
        EnsureFolder(SettingsFolder);

        GameBalance balance = LoadOrCreateBalance();
        GameObject cupPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(CupPrefabGuid));

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        ApplyLightingSettings();

        GameObject map = (GameObject)PrefabUtility.InstantiatePrefab(corridorPrefab, scene);
        Physics.SyncTransforms(); // 編集モードでも最新のコライダー境界を取得する。
        Transform playerStart = map.transform.Find("GameplayMarkers/PlayerStart");
        Vector3 spawn = playerStart != null ? playerStart.position : Vector3.zero;

        // 実行時と同じファクトリでプレイヤー、HUD、進行管理を作る。
        GameObject player = CupGameFactory.BuildPlayer(spawn, ForwardSpeed);
        PlaceOnMarker(player, playerStart);
        CorridorContact contact = player.AddComponent<CorridorContact>();
        contact.cooldown = 1.2f;

        Camera cam = CupGameFactory.BuildCamera(player.transform);
        CupGameFactory.CupVisuals cup = CupGameFactory.BuildCup(cam.transform, RigSettings(cupPrefab));
        HudController hud = CupGameFactory.BuildHud(
            AssetDatabase.LoadAssetAtPath<Sprite>(WaterHudTextureFolder + "/CupHUD_WaterFill.png"),
            AssetDatabase.LoadAssetAtPath<Sprite>(WaterHudTextureFolder + "/CupHUD_Outline.png"));
        AddChallengeFeedback(hud);
        CupGameFactory.SystemRefs systems = CupGameFactory.BuildSystems(player, cup, hud, true, balance);

        CorridorGameBridge bridge = systems.manager.AddComponent<CorridorGameBridge>();
        bridge.waterSystem = systems.water;
        bridge.gameStateManager = systems.state;
        bridge.uiManager = systems.uiManager;
        bridge.balance = balance;
        bridge.contact = contact;
        Transform tableGroup = BuildRefillTableGroup(map, out CorridorRefill movedRefill, out Collider movedTableTop);
        bridge.refill = movedRefill != null ? movedRefill : map.GetComponentInChildren<CorridorRefill>(true);
        bridge.goal = map.GetComponentInChildren<CorridorGoal>(true);
        bridge.player = player.transform;
        bridge.runner = player.GetComponent<AutoRunner90TurnController>();
        bridge.refillPromptText = hud.refillPromptText;
        if (movedTableTop != null)
        {
            bridge.refillTableCollider = movedTableTop;
            bridge.approachMargin = TableApproachMargin;
        }
        else
        {
            Transform table = map.transform.Find("Colliders/Kitchen_Refill table");
            bridge.refillTableCollider = table != null ? table.GetComponent<Collider>() : null;
        }

        CorridorLightBudget lightBudget = map.GetComponentInChildren<CorridorLightBudget>(true);
        if (lightBudget != null)
        {
            lightBudget.viewer = cam.transform;
            PrefabUtility.RecordPrefabInstancePropertyModifications(lightBudget);
        }

        Transform lighting = new GameObject("Lighting").transform;
        if (tableGroup == null && bridge.refillTableCollider != null) // 移設済みのテーブルには照明が付いている。
            BuildTableSpotlight(bridge.refillTableCollider.bounds).transform.SetParent(lighting, true);
        CupGameFactory.BuildReflectionProbe(spawn).transform.SetParent(lighting, true);

        var saved = new Dictionary<Object, Object>();
        PersistGeneratedAssets(player, saved);
        PersistGeneratedAssets(hud.gameObject, saved);
        AssignCountdownAssets(hud.gameObject);

        PrefabUtility.SaveAsPrefabAssetAndConnect(player, PrefabFolder + "/Player.prefab", InteractionMode.AutomatedAction);
        PrefabUtility.SaveAsPrefabAssetAndConnect(hud.gameObject, PrefabFolder + "/HUD.prefab", InteractionMode.AutomatedAction);

        GameResultPresenter results = ResultUIInstaller.Install(scene);
        GameObject resultsRoot = results != null && results.ResultController != null
            ? results.ResultController.transform.root.gameObject : null;
        GameOverPresenter gameOver = ResultUIInstaller.InstallGameOver(scene);
        ResultUIInstaller.InstallMusic(scene);
        GameplaySfxInstaller.Install(scene);
        ChallengeAudioInstaller.InstallChallengeSfx(scene);
        GameObject gameOverRoot = gameOver != null && gameOver.gameOverUI != null
            ? gameOver.gameOverUI.transform.root.gameObject : null;

        OrderRoots(systems.manager, GameObject.Find("Systems"), player, hud.gameObject, resultsRoot, gameOverRoot, map,
            tableGroup != null ? tableGroup.gameObject : null, lighting.gameObject);

        EditorSceneManager.SaveScene(scene, ScenePath);
        AddToBuildSettings(ScenePath);
        AssetDatabase.SaveAssets();

        Selection.activeObject = balance;
        Debug.Log("Cup Game: built " + ScenePath + " (prefabs in " + PrefabFolder + ", tuning in " + BalancePath + ").");
        EditorUtility.DisplayDialog("Cup Game",
            "Built " + ScenePath + "\n\nTuning: " + BalancePath + " (selected)\n" +
            "Real device / keyboard mock: Systems > ImuInput > Imu Input Selector.", "OK");
    }

    // 立て直し判定の画像表示。旧テキストは LED 制御に使われるので残し、見た目だけ差し替える。
    static void AddChallengeFeedback(HudController hud)
    {
        ChallengeFeedbackUI feedback = hud.gameObject.AddComponent<ChallengeFeedbackUI>();
        feedback.hud = hud;
        feedback.warningSprite = AssetDatabase.LoadAssetAtPath<Sprite>(ChallengeFeedbackSpriteFolder + "/Glass_Warning.png");
        feedback.successSprite = AssetDatabase.LoadAssetAtPath<Sprite>(ChallengeFeedbackSpriteFolder + "/Type_Success.png");
        feedback.failSprite = AssetDatabase.LoadAssetAtPath<Sprite>(ChallengeFeedbackSpriteFolder + "/Glass_Fail.png");
        feedback.sparkleSprite = AssetDatabase.LoadAssetAtPath<Sprite>(ChallengeFeedbackSpriteFolder + "/Sparkle.png");
        feedback.dropletSprite = AssetDatabase.LoadAssetAtPath<Sprite>(ChallengeFeedbackSpriteFolder + "/Droplet.png");
    }

    // テーブルのモデル・当たり判定・給水地点・照明を一緒に移す。変更はシーン上のインスタンスに限る。
    static Transform BuildRefillTableGroup(GameObject map, out CorridorRefill refill, out Collider tableTop)
    {
        refill = null;
        tableTop = null;
        Transform topSource = map.transform.Find("Colliders/Kitchen_Refill table");
        Transform baseSource = map.transform.Find("Colliders/Kitchen_Refill table base");
        Transform refillSource = map.transform.Find("Kitchen Refill");
        Transform kitchen = map.transform.Find("Geometry/Kitchen");
        if (topSource == null || baseSource == null || refillSource == null || kitchen == null)
        {
            Debug.LogWarning("Cup Game: refill table parts not found on the map; leaving the table where it is.");
            return null;
        }

        string meshFolder = GeneratedFolder + "/Meshes";
        EnsureFolder(meshFolder);

        Vector3 pivot = new Vector3(topSource.position.x, map.transform.position.y, topSource.position.z);
        Bounds box = new Bounds();
        box.SetMinMax(map.transform.TransformPoint(TableSourceMin), map.transform.TransformPoint(TableSourceMax));

        // 部品同士の位置を保つため、元の位置でまとめてから移動する。
        GameObject group = new GameObject("RefillTableGroup");
        group.transform.SetPositionAndRotation(pivot, Quaternion.identity);
        Transform model = new GameObject("Model").transform;
        model.SetParent(group.transform, false);

        foreach (MeshFilter filter in kitchen.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null) continue;
            if (!SplitMesh(filter.sharedMesh, filter.transform.localToWorldMatrix, box, pivot, out Mesh kept, out Mesh taken))
                continue;

            string baseName = filter.gameObject.name;
            kept.name = "Kitchen_" + baseName + "_WithoutTable";
            taken.name = "RefillTable_" + baseName;
            SaveMesh(kept, meshFolder);
            SaveMesh(taken, meshFolder);

            filter.sharedMesh = kept;
            PrefabUtility.RecordPrefabInstancePropertyModifications(filter);

            GameObject part = new GameObject(baseName);
            part.transform.SetParent(model, false);
            part.AddComponent<MeshFilter>().sharedMesh = taken;
            MeshRenderer sourceRenderer = filter.GetComponent<MeshRenderer>();
            MeshRenderer renderer = part.AddComponent<MeshRenderer>();
            if (sourceRenderer != null) renderer.sharedMaterials = sourceRenderer.sharedMaterials;
        }

        tableTop = CopyBoxCollider(topSource, group.transform);
        CopyBoxCollider(baseSource, group.transform);

        CorridorRefill sourceRefill = refillSource.GetComponent<CorridorRefill>();
        GameObject refillPoint = new GameObject("RefillPoint");
        refillPoint.transform.SetParent(group.transform, false);
        refillPoint.transform.position = refillSource.position;
        refill = refillPoint.AddComponent<CorridorRefill>();
        if (sourceRefill != null)
        {
            refill.amount = sourceRefill.amount;
            refill.range = sourceRefill.range;
            refill.cooldown = sourceRefill.cooldown;
        }

        Physics.SyncTransforms();
        Light spot = BuildTableSpotlight(tableTop.bounds);
        spot.transform.SetParent(group.transform, true);

        foreach (Transform original in new[] { topSource, baseSource, refillSource })
        {
            original.gameObject.SetActive(false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(original.gameObject);
        }

        group.transform.SetPositionAndRotation(
            map.transform.TransformPoint(TableTargetPosition) + Vector3.up * (pivot.y - map.transform.position.y),
            map.transform.rotation * Quaternion.Euler(0f, TableTargetYaw, 0f));
        return group.transform;
    }

    // ワールド座標の範囲に完全に入る三角形だけを取り出し、基準点からの相対座標に直す。
    static bool SplitMesh(Mesh source, Matrix4x4 toWorld, Bounds box, Vector3 pivot, out Mesh kept, out Mesh taken)
    {
        kept = null;
        taken = null;
        Vector3[] vertices = source.vertices;
        Vector3[] normals = source.normals;
        Vector2[] uv = source.uv;
        int[] triangles = source.triangles;

        var inside = new bool[vertices.Length];
        for (int i = 0; i < vertices.Length; i++) inside[i] = box.Contains(toWorld.MultiplyPoint3x4(vertices[i]));

        var keptTriangles = new List<int>();
        var takenTriangles = new List<int>();
        for (int t = 0; t < triangles.Length; t += 3)
        {
            bool all = inside[triangles[t]] && inside[triangles[t + 1]] && inside[triangles[t + 2]];
            List<int> target = all ? takenTriangles : keptTriangles;
            target.Add(triangles[t]);
            target.Add(triangles[t + 1]);
            target.Add(triangles[t + 2]);
        }
        if (takenTriangles.Count == 0) return false;

        kept = new Mesh { indexFormat = source.indexFormat, vertices = vertices, normals = normals, uv = uv };
        kept.triangles = keptTriangles.ToArray();
        kept.RecalculateBounds();
        kept.RecalculateTangents();

        var remap = new Dictionary<int, int>();
        var takenVertices = new List<Vector3>();
        var takenNormals = new List<Vector3>();
        var takenUv = new List<Vector2>();
        var takenIndices = new int[takenTriangles.Count];
        for (int i = 0; i < takenTriangles.Count; i++)
        {
            int v = takenTriangles[i];
            if (!remap.TryGetValue(v, out int index))
            {
                index = takenVertices.Count;
                remap[v] = index;
                takenVertices.Add(toWorld.MultiplyPoint3x4(vertices[v]) - pivot);
                if (normals.Length > 0) takenNormals.Add(toWorld.MultiplyVector(normals[v]).normalized);
                if (uv.Length > 0) takenUv.Add(uv[v]);
            }
            takenIndices[i] = index;
        }
        taken = new Mesh
        {
            indexFormat = takenVertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
            vertices = takenVertices.ToArray()
        };
        if (takenNormals.Count > 0) taken.normals = takenNormals.ToArray();
        if (takenUv.Count > 0) taken.uv = takenUv.ToArray();
        taken.triangles = takenIndices;
        taken.RecalculateBounds();
        taken.RecalculateTangents();
        return true;
    }

    static void SaveMesh(Mesh mesh, string folder)
    {
        string path = folder + "/" + mesh.name + ".asset";
        if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(mesh, path);
    }

    static BoxCollider CopyBoxCollider(Transform source, Transform parent)
    {
        BoxCollider sourceCollider = source.GetComponent<BoxCollider>();
        GameObject copy = new GameObject(source.name);
        copy.transform.SetParent(parent, false);
        copy.transform.SetPositionAndRotation(source.position, source.rotation);
        copy.isStatic = true;
        BoxCollider collider = copy.AddComponent<BoxCollider>();
        if (sourceCollider != null)
        {
            collider.center = sourceCollider.center;
            collider.size = sourceCollider.size;
        }
        return collider;
    }

    // 開始マーカーが足元を表すため、カプセル底面と接触幅の分だけ持ち上げる。
    static void PlaceOnMarker(GameObject player, Transform marker)
    {
        if (marker == null) return;
        CharacterController controller = player.GetComponent<CharacterController>();
        Vector3 position = marker.position;
        if (controller != null)
            position += Vector3.up * (controller.skinWidth - (controller.center.y - controller.height * 0.5f));
        player.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, marker.eulerAngles.y, 0f));
    }

    // 給水テーブルの照明は距離による消灯の対象から外す。
    static Light BuildTableSpotlight(Bounds table)
    {
        GameObject go = new GameObject("RefillTableSpotlight");
        go.transform.position = new Vector3(table.center.x, 2.6f, table.center.z);
        go.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
        Light light = go.AddComponent<Light>();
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

    static void ApplyLightingSettings()
    {
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(.30f, .32f, .35f);
        RenderSettings.ambientEquatorColor = new Color(.24f, .22f, .19f);
        RenderSettings.ambientGroundColor = new Color(.13f, .115f, .10f);
        RenderSettings.ambientIntensity = 1;
        RenderSettings.fog = false;
    }

    // ファクトリで生成した素材は、プレハブに参照を保存する前にアセット化する。
    static void PersistGeneratedAssets(GameObject root, Dictionary<Object, Object> saved)
    {
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            Material[] materials = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] == null || EditorUtility.IsPersistent(materials[i])) continue;
                materials[i] = (Material)Persist(materials[i], renderer.gameObject.name + "_" + i + ".mat", saved);
                changed = true;
            }
            if (changed) renderer.sharedMaterials = materials;
        }

        foreach (Image image in root.GetComponentsInChildren<Image>(true))
        {
            Sprite sprite = image.sprite;
            if (sprite == null || EditorUtility.IsPersistent(sprite)) continue;
            if (!saved.TryGetValue(sprite, out Object persisted))
            {
                // スプライトはテクスチャのサブアセットとして保存し、再生成時は同名のファイルを更新する。
                Texture2D texture = sprite.texture;
                string path = GeneratedFolder + "/" + sprite.name + ".asset";
                if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(texture, path);
                AssetDatabase.AddObjectToAsset(sprite, path);
                saved[sprite] = persisted = sprite;
            }
            image.sprite = (Sprite)persisted;
        }
    }

    static Object Persist(Object obj, string fileName, Dictionary<Object, Object> saved)
    {
        if (saved.TryGetValue(obj, out Object existing)) return existing;
        string path = GeneratedFolder + "/" + fileName;
        if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(obj, path);
        saved[obj] = obj;
        return obj;
    }

    static GameBalance LoadOrCreateBalance()
    {
        GameBalance balance = AssetDatabase.LoadAssetAtPath<GameBalance>(BalancePath);
        if (balance != null) return balance;
        balance = ScriptableObject.CreateInstance<GameBalance>();
        AssetDatabase.CreateAsset(balance, BalancePath);
        return balance;
    }

    static void OrderRoots(params GameObject[] roots)
    {
        int index = 0;
        foreach (GameObject go in roots)
            if (go != null) go.transform.SetSiblingIndex(index++);
    }

    static void AddToBuildSettings(string path)
    {
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        if (scenes.Exists(s => s.path == path)) return;
        scenes.Add(new EditorBuildSettingsScene(path, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    // 実行時ファクトリで読み込めないフォントとSEを、プレハブ保存前に割り当てる。
    static void AssignCountdownAssets(GameObject hud)
    {
        StartCountdown countdown = hud.GetComponent<StartCountdown>();
        if (countdown == null) return;
        countdown.font = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>("Assets/Game/UI/CupCaperResultUI_White/Generated/RoundedMPlusMedium SDF.asset");
        countdown.count3Clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Game/Audio/Shared/Countdown_3.wav");
        countdown.count2Clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Game/Audio/Shared/Countdown_2.wav");
        countdown.count1Clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Game/Audio/Shared/Countdown_1.wav");
        countdown.startClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Game/Audio/Shared/Countdown_Start.wav");
    }
}
