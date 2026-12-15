using System.Collections.Generic;
using System.IO;
using CorridorHomeChoices;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

// 住宅シーンを複製し、プレイヤーやUIを引き継いで分岐ステージに差し替える。
public static class CorridorChoicesGameplayBuilder
{
    const string SourceScenePath = "Assets/Scenes/CorridorHome_Main.unity";
    const string TargetScenePath = "Assets/Scenes/CorridorHomeChoices_Gameplay.unity";
    const string TitleScenePath = "Assets/Scenes/Title.unity";
    const string TargetSceneName = "CorridorHomeChoices_Gameplay";
    const string EnvironmentPrefabPath = "Assets/Game/Stages/Home/CorridorHomeChoices/Generated/HomeChoices/CorridorHomeChoices_Environment.prefab";
    const string SourceBalancePath = "Assets/Game/Settings/GameBalance.asset";
    const string StageBalancePath = "Assets/Game/Settings/GameBalance_CorridorHomeChoices.asset";
    const string StageId = "CorridorHomeChoices";
    const string ClearMusicClipPath = "Assets/Game/Audio/Shared/CupCaperClearMusic/Audio/Clear_Loop.wav";

    // 全長約110mを約45秒で歩く速さ。
    const float StageForwardSpeed = 2.5f;
    // 21回曲がったときの消費量を元のステージに合わせる。
    const float StageTurnCost = 3f;
    // 客室の机の脇を通れるカプセル半径と接触幅。
    const float StageCapsuleRadius = 0.25f;
    const float StageCapsuleSkin = 0.03f;

    static readonly Vector3 DispenserPosition = new Vector3(4.65f, 0f, 36.6f);

    [MenuItem("Tools/Cup Game/Scene Build/Build CorridorHomeChoices Gameplay Scene")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogError("CorridorChoices: stop Play mode first.");
            return;
        }

        GameObject environmentPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(EnvironmentPrefabPath);
        GameBalance sourceBalance = AssetDatabase.LoadAssetAtPath<GameBalance>(SourceBalancePath);
        if (environmentPrefab == null || sourceBalance == null || !File.Exists(SourceScenePath))
        {
            Debug.LogError("CorridorChoices: missing source. Run Tools > Corridor Home Choices > Build Demo first.");
            return;
        }

        if (File.Exists(TargetScenePath) && !Application.isBatchMode &&
            !EditorUtility.DisplayDialog("Cup Game", "Rebuild " + TargetScenePath + "?\nChanges made by hand in that scene will be lost.", "Rebuild", "Cancel"))
            return;

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        GameBalance stageBalance = LoadOrCreateStageBalance(sourceBalance);

        File.Copy(SourceScenePath, TargetScenePath, true);
        AssetDatabase.ImportAsset(TargetScenePath, ImportAssetOptions.ForceSynchronousImport);
        Scene scene = EditorSceneManager.OpenScene(TargetScenePath, OpenSceneMode.Single);

        var state = Object.FindObjectOfType<GameStateManager>(true);
        var runner = Object.FindObjectOfType<AutoRunner90TurnController>(true);
        var oldBridge = Object.FindObjectOfType<CorridorGameBridge>(true);
        var oldGoal = Object.FindObjectOfType<CorridorHome.CorridorGoal>(true);
        if (state == null || runner == null || oldBridge == null || oldGoal == null)
        {
            Debug.LogError("CorridorChoices: the copied scene is missing GameStateManager, the runner, CorridorGameBridge or the old map. Nothing was changed in the source scene.");
            return;
        }

        var player = runner.gameObject;
        var camera = player.GetComponentInChildren<Camera>(true);
        var refillPrompt = oldBridge.refillPromptText;

        var environment = (GameObject)PrefabUtility.InstantiatePrefab(environmentPrefab, scene);
        environment.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        environment.transform.localScale = Vector3.one;
        var stage = environment.GetComponent<CorridorStageProgress>();
        Transform start = environment.transform.Find("Invisible gameplay markers/PlayerStart");

        // プレイヤーは元のリグを使い、経路と当たり判定を合わせる。
        var controller = player.GetComponent<CharacterController>();
        controller.radius = StageCapsuleRadius;
        controller.skinWidth = StageCapsuleSkin;
        Record(controller);

        runner.forwardSpeed = StageForwardSpeed;
        var assist = player.AddComponent<ChoiceRouteAssist>();
        assist.space = environment.transform;
        assist.nodes = BuildRouteNodes();
        runner.routeAssist = assist;
        Record(runner);

        PlaceOnMarker(player, controller, start);

        var oldContact = player.GetComponent<CorridorHome.CorridorContact>();
        if (oldContact != null)
        {
            oldContact.enabled = false;
            Record(oldContact);
        }
        var contact = player.AddComponent<CorridorContact>();
        contact.stage = stage;
        contact.cooldown = 1.2f;

        GameObject manager = state.gameObject;
        var bridge = manager.AddComponent<CorridorChoicesGameBridge>();
        bridge.waterSystem = manager.GetComponent<WaterSystem>();
        bridge.gameStateManager = state;
        bridge.uiManager = manager.GetComponent<UIManager>();
        bridge.balance = stageBalance;
        bridge.stage = stage;
        bridge.contact = contact;
        bridge.refill = stage.refill;
        bridge.goal = stage.goal;
        bridge.player = player.transform;
        bridge.runner = runner;
        bridge.refillPromptText = refillPrompt;
        bridge.refillKey = oldBridge.refillKey;
        bridge.maxRefills = stageBalance.maxRefills;
        bridge.minWaterRatioToClear = oldBridge.minWaterRatioToClear;
        bridge.resumeDelay = oldBridge.resumeDelay;
        bridge.faceTurnSpeed = oldBridge.glideTurnSpeed;
        bridge.dispenserPoint = environment.transform.TransformPoint(DispenserPosition);
        bridge.goalArrivalClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Game/Stages/Hospital/CorridorHospital/Audio/Arrival.wav");

        // 合流点を通過したら左右の部屋を閉じる。
        var doorCloser = manager.AddComponent<ChoiceRoomDoorCloser>();
        doorCloser.player = player.transform;
        doorCloser.stage = stage;
        doorCloser.closeClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Game/Stages/Hospital/CorridorHospital/Audio/DoorMotor.wav");

        var results = manager.GetComponent<GameResultPresenter>();
        if (results != null)
        {
            var resultSettings = new SerializedObject(results);
            resultSettings.FindProperty("corridorBridge").objectReferenceValue = null;
            resultSettings.FindProperty("choicesBridge").objectReferenceValue = bridge;
            // 自己ベストはステージごとに記録する。
            resultSettings.FindProperty("stageId").stringValue = StageId;
            resultSettings.ApplyModifiedProperties();
        }

        foreach (var sfx in Object.FindObjectsOfType<CupWaterSfxBridge>(true)) sfx.refill = null; // 旧マップ専用の補充ポイントを外す。
        foreach (var surfaces in Object.FindObjectsOfType<FootstepSurfaceResolver>(true))
        {
            surfaces.space = environment.transform;
            surfaces.zones = new FootstepSurfaceResolver.Zone[0]; // 旧マップの座標を使う足音エリアは引き継がない。
        }

        var clearMusic = AssetDatabase.LoadAssetAtPath<AudioClip>(ClearMusicClipPath);
        foreach (var music in Object.FindObjectsOfType<BackgroundMusicController>(true))
            if (music.clearMusic == null) music.clearMusic = clearMusic;

        var lightBudget = environment.GetComponentInChildren<CorridorLightBudget>(true);
        if (lightBudget != null && camera != null)
        {
            lightBudget.viewer = camera.transform;
            Record(lightBudget);
        }

        // 共有するマネージャーを残し、旧マップだけを取り除く。
        Object.DestroyImmediate(oldBridge);
        Object.DestroyImmediate(PrefabUtility.GetOutermostPrefabInstanceRoot(oldGoal.gameObject));
        var oldTable = GameObject.Find("RefillTableGroup");
        if (oldTable != null) Object.DestroyImmediate(oldTable);

        var probe = Object.FindObjectOfType<ReflectionProbe>(true);
        if (probe != null) probe.transform.position = start.position + Vector3.up * 1.6f;
        var lighting = GameObject.Find("Lighting");
        var spot = BuildDispenserSpotlight(environment.transform.TransformPoint(DispenserPosition));
        if (lighting != null) spot.transform.SetParent(lighting.transform, true);

        int balanceSwaps = SwapReferences(scene, sourceBalance, stageBalance);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, TargetScenePath);
        AddToBuildSettings(TargetScenePath);
        PointTitleAtStage();
        AssetDatabase.SaveAssets();

        Report(scene, balanceSwaps);
    }

    static ChoiceRouteAssist.Node[] BuildRouteNodes()
    {
        const ChoiceRouteAssist.Exit N = ChoiceRouteAssist.Exit.North, E = ChoiceRouteAssist.Exit.East,
            S = ChoiceRouteAssist.Exit.South, W = ChoiceRouteAssist.Exit.West;
        const float eastLane = 42.4f;

        var nodes = new List<ChoiceRouteAssist.Node>();
        void Add(string name, float x, float z, ChoiceRouteAssist.Exit exits) =>
            nodes.Add(new ChoiceRouteAssist.Node { name = name, position = new Vector2(x, z), exits = exits });

        void NorthSection(int number, float zIn, float zOut, float xLeft, float xRight)
        {
            Add(number + " Junction", 0f, zIn, W | E);
            Add(number + " Left in", xLeft, zIn, N);
            Add(number + " Left out", xLeft, zOut, E);
            Add(number + " Right in", xRight, zIn, N);
            Add(number + " Right out", xRight, zOut, W);
            Add(number + " Merge", 0f, zOut, N);
        }
        void EastSection(int number, float xIn, float xOut, float zLeft, float zRight)
        {
            Add(number + " Junction", xIn, eastLane, N | S);
            Add(number + " Left in", xIn, zLeft, E);
            Add(number + " Left out", xOut, zLeft, S);
            Add(number + " Right in", xIn, zRight, E);
            Add(number + " Right out", xOut, zRight, N);
            Add(number + " Merge", xOut, eastLane, E);
        }

        NorthSection(1, 10.6f, 14.6f, -3.3f, 3.8f);
        NorthSection(2, 22.6f, 26.6f, -2.4f, 3.4f);
        NorthSection(3, 34.6f, 38.6f, -3.0f, 3.4f); // 右の通路は給水地点を通る。
        Add("Corner", 0f, eastLane, E);
        EastSection(4, 9.6f, 13.6f, 45.7f, 39.97f);
        EastSection(5, 21.6f, 25.6f, 46.3f, 38.2f);
        return nodes.ToArray();
    }

    static GameBalance LoadOrCreateStageBalance(GameBalance source)
    {
        var existing = AssetDatabase.LoadAssetAtPath<GameBalance>(StageBalancePath);
        if (existing != null) return existing;

        AssetDatabase.CopyAsset(SourceBalancePath, StageBalancePath);
        var balance = AssetDatabase.LoadAssetAtPath<GameBalance>(StageBalancePath);
        balance.turnCost = StageTurnCost;
        EditorUtility.SetDirty(balance);
        AssetDatabase.SaveAssets();
        return balance;
    }

    // 開始マーカーは足元を表すので、カプセルの底面を合わせる。
    static void PlaceOnMarker(GameObject player, CharacterController controller, Transform marker)
    {
        Vector3 position = marker.position + Vector3.up * (controller.skinWidth - (controller.center.y - controller.height * 0.5f));
        player.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, marker.eulerAngles.y, 0f));
        Record(player.transform);
    }

    static Light BuildDispenserSpotlight(Vector3 dispenser)
    {
        var go = new GameObject("DispenserSpotlight");
        go.transform.position = new Vector3(dispenser.x - 0.4f, 2.6f, dispenser.z);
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

    static int SwapReferences(Scene scene, Object from, Object to)
    {
        int swaps = 0;
        foreach (MonoBehaviour behaviour in AllBehaviours(scene))
        {
            var serialized = new SerializedObject(behaviour);
            SerializedProperty property = serialized.GetIterator();
            bool changed = false;
            while (property.NextVisible(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference || property.objectReferenceValue != from) continue;
                property.objectReferenceValue = to;
                changed = true;
                swaps++;
            }
            if (changed) serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        return swaps;
    }

    static IEnumerable<MonoBehaviour> AllBehaviours(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour != null) yield return behaviour;
    }

    static void PointTitleAtStage()
    {
        Scene active = SceneManager.GetActiveScene();
        Scene title = EditorSceneManager.OpenScene(TitleScenePath, OpenSceneMode.Additive);
        bool changed = false;
        foreach (MonoBehaviour behaviour in AllBehaviours(title))
        {
            var serialized = new SerializedObject(behaviour);
            SerializedProperty target = serialized.FindProperty("gameplaySceneName");
            if (target == null) continue;
            target.stringValue = TargetSceneName;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            changed = true;
        }
        if (changed) EditorSceneManager.SaveScene(title);
        else Debug.LogError("CorridorChoices: no gameplaySceneName found in the Title scene.");
        SceneManager.SetActiveScene(active);
        EditorSceneManager.CloseScene(title, true);
    }

    static void AddToBuildSettings(string path)
    {
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        if (scenes.Exists(s => s.path == path)) return;
        scenes.Add(new EditorBuildSettingsScene(path, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    static void Record(Object target)
    {
        if (PrefabUtility.IsPartOfPrefabInstance(target))
            PrefabUtility.RecordPrefabInstancePropertyModifications(target);
    }

    static void Report(Scene scene, int balanceSwaps)
    {
        int missingScripts = 0, missingReferences = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                missingScripts += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);

        foreach (MonoBehaviour behaviour in AllBehaviours(scene))
        {
            SerializedProperty property = new SerializedObject(behaviour).GetIterator();
            while (property.NextVisible(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference ||
                    property.objectReferenceValue != null || property.objectReferenceInstanceIDValue == 0) continue;
                missingReferences++;
                Debug.LogError("CorridorChoices: missing reference " + behaviour.GetType().Name + "." + property.propertyPath + " on " + behaviour.name, behaviour);
            }
        }

        Debug.Log("CorridorChoices: built " + TargetScenePath +
            " | Cameras " + Object.FindObjectsOfType<Camera>(true).Length +
            ", AudioListeners " + Object.FindObjectsOfType<AudioListener>(true).Length +
            ", EventSystems " + Object.FindObjectsOfType<EventSystem>(true).Length +
            ", GameStateManagers " + Object.FindObjectsOfType<GameStateManager>(true).Length +
            ", UDP bridges " + Object.FindObjectsOfType<AtomUdpBridge>(true).Length +
            ", BGM " + Object.FindObjectsOfType<BackgroundMusicController>(true).Length +
            " | balance refs swapped " + balanceSwaps +
            " | missing scripts " + missingScripts + ", missing references " + missingReferences);
    }
}
