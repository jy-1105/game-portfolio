using System;
using System.Collections.Generic;
using System.Linq;
using CorridorHome;
using CupCaper.GameplaySFX;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// 水音と足音をステージに設定する。再実行時は既存のコンポーネントを利用し、未設定のクリップだけを補う。
public static class GameplaySfxInstaller
{
    const string AudioRoot = "Assets/Game/Audio/CupCaperGameplaySFX/Audio/";
    const string PackageMenuRootName = "CupCaper Gameplay SFX (connect to your player)";
    const string FootstepObjectName = "Footstep SFX";

    // 当たり判定のない床材の範囲。座標は住宅マップのルートを基準とする。
    static readonly FootstepSurfaceResolver.Zone[] MapZones =
    {
        Zone("Bedroom rug", FootstepSfxPlayer.Surface.Carpet, 12.806f, 17.194f, 14.181f, 18.619f),
        Zone("Living rug", FootstepSfxPlayer.Surface.Carpet, 29.206f, 34.794f, 35.181f, 40.819f),
        Zone("Kitchen stone floor", FootstepSfxPlayer.Surface.Tile, 12.176f, 15.824f, 59.876f, 61.724f),
        Zone("YourRoom rug", FootstepSfxPlayer.Surface.Carpet, 15.756f, 20.244f, 95.506f, 98.494f),
    };

    [MenuItem("Tools/Cup Game/Setup/Install Gameplay SFX In Open Scene")]
    public static void InstallMenu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Cup Game", "Stop Play mode first.", "OK");
            return;
        }
        Scene scene = SceneManager.GetActiveScene();
        CupWaterSfxBridge bridge = Install(scene);
        if (bridge == null) return;
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = bridge.gameObject;
        Debug.Log("Cup Game: gameplay SFX wired in " + scene.name + " (GameManager > GameplaySFX, Player > Footstep SFX, " +
            "each child > Footstep SFX). Save the scene.", bridge);
    }

    public static CupWaterSfxBridge Install(Scene scene)
    {
        GameStateManager state = FindInScene<GameStateManager>(scene);
        if (state == null)
        {
            Debug.LogError("Cup Game: no GameStateManager in " + scene.name + "; gameplay SFX not installed.");
            return null;
        }
        EnsureClipImport();

        WaterSystem water = state.GetComponent<WaterSystem>();
        if (water == null) water = FindInScene<WaterSystem>(scene);
        AutoRunner90TurnController runner = FindInScene<AutoRunner90TurnController>(scene);
        CorridorGameBridge corridor = FindInScene<CorridorGameBridge>(scene);
        CorridorGoal goal = FindInScene<CorridorGoal>(scene);
        GameObject packageRoot = scene.GetRootGameObjects().FirstOrDefault(g => g.name == PackageMenuRootName);

        CupWaterSfxPlayer waterSfx = FindInScene<CupWaterSfxPlayer>(scene);
        GameObject sfxRoot;
        if (waterSfx == null)
        {
            sfxRoot = new GameObject("GameplaySFX");
            Undo.RegisterCreatedObjectUndo(sfxRoot, "Install Gameplay SFX");
            sfxRoot.transform.SetParent(state.transform, false);
            waterSfx = sfxRoot.AddComponent<CupWaterSfxPlayer>();
        }
        else if (packageRoot != null && waterSfx.transform.IsChildOf(packageRoot.transform))
        {
            Undo.SetTransformParent(waterSfx.transform, state.transform, "Install Gameplay SFX");
            waterSfx.transform.localPosition = Vector3.zero;
            waterSfx.gameObject.name = "GameplaySFX";
        }
        sfxRoot = waterSfx.gameObject;
        Undo.RecordObject(waterSfx, "Install Gameplay SFX");
        FillWaterClips(waterSfx);
        waterSfx.volume = 0.9f;

        CupWaterSfxBridge bridge = GetOrAdd<CupWaterSfxBridge>(sfxRoot);
        Undo.RecordObject(bridge, "Install Gameplay SFX");
        bridge.sfx = waterSfx;
        bridge.gameStateManager = state;
        bridge.waterSystem = water;
        bridge.judge = FindInScene<CupCorrectionJudge>(scene);
        bridge.cupController = FindInScene<CupController>(scene);
        bridge.calibration = FindInScene<ImuCalibration>(scene);
        bridge.refill = corridor != null && corridor.refill != null ? corridor.refill : FindInScene<CorridorRefill>(scene);
        bridge.player = runner != null ? runner.transform : null;

        FootstepSurfaceResolver surfaces = GetOrAdd<FootstepSurfaceResolver>(sfxRoot);
        Undo.RecordObject(surfaces, "Install Gameplay SFX");
        surfaces.defaultSurface = FootstepSfxPlayer.Surface.Wood;
        if (goal != null && goal.transform.parent != null) surfaces.space = goal.transform.parent;
        if (surfaces.zones == null || surfaces.zones.Length == 0) surfaces.zones = (FootstepSurfaceResolver.Zone[])MapZones.Clone();

        // プレイヤー自身の足音は2Dで鳴らす。
        if (runner != null)
        {
            FootstepSfxPlayer reuse = runner.GetComponentInChildren<FootstepSfxPlayer>(true);
            if (reuse == null && packageRoot != null) reuse = packageRoot.GetComponentInChildren<FootstepSfxPlayer>(true);
            FootstepSfxDriver driver = InstallFootsteps(runner.transform, reuse, state, surfaces);
            Undo.RecordObject(driver.sfx, "Install Gameplay SFX");
            driver.sfx.volume = 0.4f;
            driver.sfx.spatialBlend = 0f;
            driver.sfx.pitchMin = 0.95f;
            driver.sfx.pitchMax = 1.05f;
            Undo.RecordObject(driver, "Install Gameplay SFX");
            driver.walkSpeed = 1.5f;
            driver.runSpeed = 4f;
            driver.walkStride = 0.7f;
            driver.runStride = 1.0f;
            driver.walkStrength = 0.6f;
            driver.runStrength = 0.9f;
            driver.maxAudibleDistance = 0f;
        }
        else Debug.LogWarning("Cup Game: no AutoRunner90TurnController (player) in " + scene.name + "; player footsteps not installed.");

        // 走る子どもの足音は各キャラクターの位置から鳴らす。
        foreach (CorridorChild child in FindAllInScene<CorridorChild>(scene))
        {
            FootstepSfxDriver driver = InstallFootsteps(child.transform, child.GetComponentInChildren<FootstepSfxPlayer>(true), state, surfaces);
            Undo.RecordObject(driver.sfx, "Install Gameplay SFX");
            driver.sfx.volume = 0.8f;
            driver.sfx.spatialBlend = 1f;
            driver.sfx.minDistance = 1.5f;
            driver.sfx.maxDistance = 15f;
            driver.sfx.pitchMin = 1.04f;
            driver.sfx.pitchMax = 1.14f;
            Undo.RecordObject(driver, "Install Gameplay SFX");
            // 脚のアニメーションに合わせた一歩の距離は π/8m（約0.39m）。
            driver.walkSpeed = 1f;
            driver.runSpeed = 2f;
            driver.walkStride = 0.39f;
            driver.runStride = 0.39f;
            driver.walkStrength = 0.75f;
            driver.runStrength = 0.85f;
            driver.minMoveSpeed = 0.3f;
            driver.maxAudibleDistance = 16f;
            // プレハブ由来の部品には、変更をインスタンスのオーバーライドとして記録する。
            if (PrefabUtility.IsPartOfPrefabInstance(driver)) PrefabUtility.RecordPrefabInstancePropertyModifications(driver);
            if (PrefabUtility.IsPartOfPrefabInstance(driver.sfx)) PrefabUtility.RecordPrefabInstancePropertyModifications(driver.sfx);
        }

        if (packageRoot != null && packageRoot.GetComponentsInChildren<Component>(true).All(c => c is Transform))
            Undo.DestroyObjectImmediate(packageRoot); // 音源の移設後に空のルートを片付ける。
        return bridge;
    }

    static FootstepSfxDriver InstallFootsteps(Transform character, FootstepSfxPlayer reuse,
        GameStateManager state, FootstepSurfaceResolver surfaces)
    {
        GameObject go;
        if (reuse != null)
        {
            go = reuse.gameObject;
            if (go.transform.parent != character && go.transform != character)
                Undo.SetTransformParent(go.transform, character, "Install Gameplay SFX");
        }
        else
        {
            go = new GameObject(FootstepObjectName);
            Undo.RegisterCreatedObjectUndo(go, "Install Gameplay SFX");
            go.transform.SetParent(character, false);
        }
        if (go.transform != character)
        {
            go.name = FootstepObjectName;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
        }

        FootstepSfxPlayer sfx = GetOrAdd<FootstepSfxPlayer>(go);
        Undo.RecordObject(sfx, "Install Gameplay SFX");
        FillFootstepClips(sfx);

        FootstepSfxDriver driver = GetOrAdd<FootstepSfxDriver>(go);
        Undo.RecordObject(driver, "Install Gameplay SFX");
        driver.sfx = sfx;
        driver.body = character;
        driver.gameStateManager = state;
        driver.surfaces = surfaces;
        return driver;
    }

    static void FillWaterClips(CupWaterSfxPlayer w)
    {
        if (!HasAny(w.lightSloshClips)) w.lightSloshClips = Bank("Water/Slosh_Light_", 3);
        if (!HasAny(w.heavySloshClips)) w.heavySloshClips = Bank("Water/Slosh_Heavy_", 3);
        if (!HasAny(w.smallSpillClips)) w.smallSpillClips = Bank("Water/Spill_Small_", 3);
        if (!HasAny(w.largeSpillClips)) w.largeSpillClips = Bank("Water/Spill_Large_", 3);
        if (!HasAny(w.spillEndClips)) w.spillEndClips = Bank("Water/Spill_End_", 2);
        if (!HasAny(w.cupTouchClips)) w.cupTouchClips = Bank("Water/Cup_Touch_", 2);
        if (w.spillLoopClip == null) w.spillLoopClip = Clip("Water/Spill_Loop.wav");
        if (w.refillLoopClip == null) w.refillLoopClip = Clip("Water/Refill_Loop.wav");
    }

    static void FillFootstepClips(FootstepSfxPlayer f)
    {
        if (!HasAny(f.woodClips)) f.woodClips = Bank("Footsteps/Run_Wood_", 6);
        if (!HasAny(f.tileClips)) f.tileClips = Bank("Footsteps/Run_Tile_", 4);
        if (!HasAny(f.carpetClips)) f.carpetClips = Bank("Footsteps/Run_Carpet_", 4);
    }

    static bool HasAny(AudioClip[] clips) => clips != null && clips.Any(c => c != null);

    static AudioClip[] Bank(string prefix, int count)
    {
        var clips = new AudioClip[count];
        for (int i = 0; i < count; i++) clips[i] = Clip(prefix + (i + 1).ToString("00") + ".wav");
        return clips;
    }

    static AudioClip Clip(string path)
    {
        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioRoot + path);
        if (clip == null) Debug.LogWarning("Cup Game: gameplay SFX clip missing: " + AudioRoot + path);
        return clip;
    }

    // 短い効果音を遅延なく鳴らすため、PCMで事前展開する。設定が変わるクリップだけ再インポートする。
    static void EnsureClipImport()
    {
        foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { AudioRoot.TrimEnd('/') }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) continue;
            if (!(AssetImporter.GetAtPath(path) is AudioImporter importer)) continue;
            AudioImporterSampleSettings s = importer.defaultSampleSettings;
            if (s.loadType == AudioClipLoadType.DecompressOnLoad && s.compressionFormat == AudioCompressionFormat.PCM &&
                s.preloadAudioData && !importer.loadInBackground) continue;
            s.loadType = AudioClipLoadType.DecompressOnLoad;
            s.compressionFormat = AudioCompressionFormat.PCM;
            s.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            s.preloadAudioData = true;
            importer.defaultSampleSettings = s;
            importer.loadInBackground = false;
            importer.SaveAndReimport();
        }
    }

    static FootstepSurfaceResolver.Zone Zone(string name, FootstepSfxPlayer.Surface surface,
        float minX, float maxX, float minZ, float maxZ)
    {
        return new FootstepSurfaceResolver.Zone
        {
            name = name, surface = surface, min = new Vector2(minX, minZ), max = new Vector2(maxX, maxZ)
        };
    }

    static T GetOrAdd<T>(GameObject go) where T : Component
    {
        T existing = go.GetComponent<T>();
        return existing != null ? existing : Undo.AddComponent<T>(go);
    }

    static T FindInScene<T>(Scene scene) where T : Component
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            T found = root.GetComponentInChildren<T>(true);
            if (found != null) return found;
        }
        return null;
    }

    static List<T> FindAllInScene<T>(Scene scene) where T : Component
    {
        var all = new List<T>();
        foreach (GameObject root in scene.GetRootGameObjects()) all.AddRange(root.GetComponentsInChildren<T>(true));
        return all;
    }
}
