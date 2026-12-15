using System.Linq;
using CupCaper.GameOverUI;
using CupCaper.Results;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// 結果・ゲームオーバー画面を進行管理に接続する。再実行時も既存のインスタンスを利用する。
public static class ResultUIInstaller
{
    const string ResultPrefabPath = "Assets/Game/UI/CupCaperResultUI_White/Prefabs/CupCaperAnimatedResults.prefab";
    const string GameOverPrefabPath = "Assets/Game/UI/CupCaperGameOver/Prefabs/CupCaperGameOver.prefab";
    const string MusicClipPath = "Assets/Game/Audio/Shared/Cup_Caper_Loop.wav";
    const string ClearMusicClipPath = "Assets/Game/Audio/Shared/CupCaperClearMusic/Audio/Clear_Loop.wav";
    const string GameOverIntroClipPath = "Assets/Game/Audio/Shared/BGM/GameOver_LastDrop.wav";
    const string BlurShaderPath = "Assets/Scripts/Shaders/ResultBackgroundBlur.shader";

    [MenuItem("Tools/Cup Game/Setup/Install Result UI In Open Scene")]
    public static void InstallMenu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Cup Game", "Stop Play mode first.", "OK");
            return;
        }
        Scene scene = SceneManager.GetActiveScene();
        GameResultPresenter presenter = Install(scene);
        if (presenter == null) return;
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = presenter.gameObject;
        Debug.Log("Cup Game: result UI wired in " + scene.name + " (GameManager > Game Result Presenter). Save the scene.", presenter);
    }

    [MenuItem("Tools/Cup Game/Setup/Install Game Over UI In Open Scene")]
    public static void InstallGameOverMenu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Cup Game", "Stop Play mode first.", "OK");
            return;
        }
        Scene scene = SceneManager.GetActiveScene();
        GameOverPresenter presenter = InstallGameOver(scene);
        if (presenter == null) return;
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = presenter.gameObject;
        Debug.Log("Cup Game: game-over UI wired in " + scene.name + " (GameManager > Game Over Presenter). Save the scene.", presenter);
    }

    public static GameOverPresenter InstallGameOver(Scene scene)
    {
        GameStateManager state = FindInScene<GameStateManager>(scene);
        if (state == null)
        {
            Debug.LogError("Cup Game: no GameStateManager in " + scene.name + "; game-over UI not installed.");
            return null;
        }

        GameOverSequenceController controller = FindInScene<GameOverSequenceController>(scene);
        if (controller == null)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GameOverPrefabPath);
            if (prefab == null)
            {
                Debug.LogError("Cup Game: game-over UI prefab not found: " + GameOverPrefabPath);
                return null;
            }
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            Undo.RegisterCreatedObjectUndo(instance, "Install Game Over UI");
            controller = instance.GetComponentInChildren<GameOverSequenceController>(true);
        }
        Undo.RecordObject(controller.gameObject, "Install Game Over UI");
        controller.gameObject.SetActive(false);

        GameOverPresenter presenter = state.GetComponent<GameOverPresenter>();
        if (presenter == null) presenter = Undo.AddComponent<GameOverPresenter>(state.gameObject);
        Undo.RecordObject(presenter, "Install Game Over UI");
        presenter.gameStateManager = state;
        presenter.gameOverUI = controller;
        if (presenter.hud == null) presenter.hud = FindInScene<HudController>(scene);
        if (presenter.backgroundBlur == null) presenter.backgroundBlur = FindOrCreateBlur(controller.transform);

        CupGameFactory.EnsureEventSystem();
        CupGestureMenuInstaller.InstallEnds(scene);
        return presenter;
    }

    [MenuItem("Tools/Cup Game/Setup/Install Background Music In Open Scene")]
    public static void InstallMusicMenu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Cup Game", "Stop Play mode first.", "OK");
            return;
        }
        Scene scene = SceneManager.GetActiveScene();
        BackgroundMusicController music = InstallMusic(scene);
        if (music == null) return;
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = music.gameObject;
        Debug.Log("Cup Game: background music wired in " + scene.name + " (GameManager > BackgroundMusic). Save the scene.", music);
    }

    // 再圧縮による劣化を避けるため、BGMの元ファイルにはWAVを使う。
    public static BackgroundMusicController InstallMusic(Scene scene)
    {
        GameStateManager state = FindInScene<GameStateManager>(scene);
        if (state == null)
        {
            Debug.LogError("Cup Game: no GameStateManager in " + scene.name + "; background music not installed.");
            return null;
        }
        BackgroundMusicController music = FindInScene<BackgroundMusicController>(scene);
        if (music == null)
        {
            var go = new GameObject("BackgroundMusic");
            Undo.RegisterCreatedObjectUndo(go, "Install Background Music");
            go.transform.SetParent(state.transform, false);
            AudioSource source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 0f;
            music = go.AddComponent<BackgroundMusicController>();
        }
        Undo.RecordObject(music, "Install Background Music");
        music.gameStateManager = state;
        if (music.music == null) music.music = AssetDatabase.LoadAssetAtPath<AudioClip>(MusicClipPath);
        if (music.music == null) Debug.LogWarning("Cup Game: " + MusicClipPath + " not found; assign the clip on BackgroundMusic.", music);
        if (music.clearMusic == null) music.clearMusic = AssetDatabase.LoadAssetAtPath<AudioClip>(ClearMusicClipPath);
        if (music.clearMusic == null) Debug.LogWarning("Cup Game: " + ClearMusicClipPath + " not found; assign Clear Music on BackgroundMusic.", music);
        if (music.gameOverIntroMusic == null) music.gameOverIntroMusic = AssetDatabase.LoadAssetAtPath<AudioClip>(GameOverIntroClipPath);
        if (music.gameOverIntroMusic == null) Debug.LogWarning("Cup Game: " + GameOverIntroClipPath + " not found; assign Game Over Intro Music on BackgroundMusic.", music);
        GameOverPresenter presenter = state.GetComponent<GameOverPresenter>();
        if (presenter != null)
        {
            Undo.RecordObject(presenter, "Install Background Music");
            presenter.music = music;
        }
        return music;
    }

    public static GameResultPresenter Install(Scene scene)
    {
        GameStateManager state = FindInScene<GameStateManager>(scene);
        if (state == null)
        {
            Debug.LogError("Cup Game: no GameStateManager in " + scene.name + "; result UI not installed.");
            return null;
        }

        ResultSequenceController controller = FindInScene<ResultSequenceController>(scene);
        if (controller == null)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ResultPrefabPath);
            if (prefab == null)
            {
                Debug.LogError("Cup Game: result UI prefab not found: " + ResultPrefabPath);
                return null;
            }
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            Undo.RegisterCreatedObjectUndo(instance, "Install Result UI");
            controller = instance.GetComponentInChildren<ResultSequenceController>(true);
        }

        foreach (ResultDemo demo in controller.GetComponentsInChildren<ResultDemo>(true))
        {
            Undo.RecordObject(demo, "Install Result UI");
            demo.playOnStart = false;
            demo.enabled = false;
            PrefabUtility.RecordPrefabInstancePropertyModifications(demo);
        }
        Undo.RecordObject(controller.gameObject, "Install Result UI");
        controller.gameObject.SetActive(false);

        GameResultPresenter presenter = state.GetComponent<GameResultPresenter>();
        if (presenter == null) presenter = Undo.AddComponent<GameResultPresenter>(state.gameObject);
        var settings = new SerializedObject(presenter);
        settings.FindProperty("gameStateManager").objectReferenceValue = state;
        settings.FindProperty("resultController").objectReferenceValue = controller;

        // 再設定時はシーンで割り当てた参照を残し、未設定の項目だけ補う。
        var water = settings.FindProperty("waterSystem");
        var corridor = settings.FindProperty("corridorBridge");
        var hud = settings.FindProperty("hud");
        var blur = settings.FindProperty("backgroundBlur");
        if (water.objectReferenceValue == null) water.objectReferenceValue = FindInScene<WaterSystem>(scene);
        if (corridor.objectReferenceValue == null) corridor.objectReferenceValue = FindInScene<CorridorGameBridge>(scene);
        if (hud.objectReferenceValue == null) hud.objectReferenceValue = FindInScene<HudController>(scene);
        if (blur.objectReferenceValue == null) blur.objectReferenceValue = FindOrCreateBlur(controller.transform);
        settings.ApplyModifiedProperties();

        CupGameFactory.EnsureEventSystem();
        CupGestureMenuInstaller.InstallEnds(scene);
        return presenter;
    }

    // 暗幕の背後にぼかし画像を置く。追加先はシーン上のインスタンスだけ。
    static ResultBackgroundBlur FindOrCreateBlur(Transform canvasRoot)
    {
        ResultBackgroundBlur blur = canvasRoot.GetComponentInChildren<ResultBackgroundBlur>(true);
        if (blur == null)
        {
            var go = new GameObject("Background blur", typeof(RectTransform));
            go.layer = 5;
            Undo.RegisterCreatedObjectUndo(go, "Install Result UI");
            var rect = (RectTransform)go.transform;
            rect.SetParent(canvasRoot, false);
            rect.SetSiblingIndex(0);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = go.AddComponent<RawImage>();
            image.color = Color.white;
            image.raycastTarget = false;
            image.enabled = false;
            blur = go.AddComponent<ResultBackgroundBlur>();
        }
        if (blur.blurShader == null)
        {
            Undo.RecordObject(blur, "Install Result UI");
            blur.blurShader = AssetDatabase.LoadAssetAtPath<Shader>(BlurShaderPath);
        }
        return blur;
    }

    static T FindInScene<T>(Scene scene) where T : Component
    {
        return Object.FindObjectsOfType<T>(true).FirstOrDefault(c => c.gameObject.scene == scene);
    }
}
