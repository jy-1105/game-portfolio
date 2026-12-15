using System.Collections.Generic;
using CupCaper.GameOverUI;
using CupCaper.MenuUI;
using CupCaper.PauseUI;
using CupCaper.Results;
using CupMenuControls;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// タイトル・ステージ選択・ポーズ・結果画面にカップ操作を接続する。入力サービスはシーンごとに共有する。
public static class CupGestureMenuInstaller
{
    const string ServiceName = "Cup Gesture Menu Service";
    const string HintName = "Cup gesture hint";
    const string EndFrameName = "DesignFrame 1920 x 1080";
    static readonly string[] StageScenes =
    {
        "Assets/Scenes/CorridorHome_Main.unity",
        "Assets/Scenes/CorridorHomeChoices_Gameplay_Quality.unity",
        "Assets/Scenes/CorridorHospital_Gameplay.unity",
        "Assets/Scenes/CorridorHomeChoices_Gameplay.unity",
    };
    const string TitleScene = "Assets/Scenes/Title.unity";

    [MenuItem("Tools/Cup Game/Setup/Install Cup Gesture Menu (Title + Stages)")]
    public static void InstallAllMenu()
    {
        if (EditorApplication.isPlaying) { Debug.LogWarning("Cup Gesture Menu: stop Play Mode first."); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        string previous = SceneManager.GetActiveScene().path;
        var report = new List<string>();
        foreach (string path in new[] { TitleScene }) report.Add(InstallAndSave(path, true));
        foreach (string path in StageScenes) report.Add(InstallAndSave(path, false));
        if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous);
        Debug.Log("Cup Gesture Menu installed:\n" + string.Join("\n", report));
    }

    static string InstallAndSave(string path, bool title)
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null) return path + ": missing, skipped";
        Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        string result = title ? InstallTitle(scene) : InstallEnds(scene);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        return path + ": " + result;
    }

    public static CupGestureMenu EnsureService(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            var existing = root.GetComponentInChildren<CupGestureMenu>(true);
            if (existing) return existing;
        }
        var go = new GameObject(ServiceName);
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<CupGestureInput>();
        return go.AddComponent<CupGestureMenu>();
    }

    public static string InstallTitle(Scene scene)
    {
        CupMenuController menu = Find<CupMenuController>(scene);
        if (!menu || !menu.mainGroup || !menu.startButton || !menu.settingsButton || !menu.quitButton)
            return "no CupMenuController main menu";
        CupGestureMenu service = EnsureService(scene);

        GameObject main = menu.mainGroup.gameObject;
        var binding = main.GetComponent<CupGestureScreenBinding>() ?? main.AddComponent<CupGestureScreenBinding>();
        binding.menu = service;
        binding.titleScreen = true;
        binding.titleButtons = new[] { menu.startButton, menu.settingsButton, menu.quitButton };
        binding.blockingOverlays = Compact(menu.settingsGroup, menu.modalGroup, menu.stageGroup);

        RectTransform frame = menu.mainContentGroup ? (RectTransform)menu.mainContentGroup.transform : (RectTransform)main.transform;
        binding.hint = ExistingHint(frame) ?? CupMenuHint.Create(frame, true, new Vector2(0.222f, 0.207f), Vector2.zero, 1f, false);
        binding.hint.gameObject.SetActive(false);
        Dirty(binding, binding.hint, service);

        // ステージ選択と設定では、カップを振ると選択中のボタンを押す。
        string panels = "";
        if (menu.stageGroup) { BindPanel(menu.stageGroup, service, new Vector2(0.5f, 0.2f), menu.modalGroup); panels += ", stage select"; }
        if (menu.settingsGroup) { BindPanel(menu.settingsGroup, service, new Vector2(0.5f, 0.045f), menu.modalGroup); panels += ", settings"; }
        UseMenuAxes(scene);
        return "title binding on " + main.name + panels;
    }

    static void BindPanel(CanvasGroup group, CupGestureMenu service, Vector2 hintAnchor, params CanvasGroup[] blockers)
    {
        var panel = group.GetComponent<CupShakeSubmitPanel>() ?? group.gameObject.AddComponent<CupShakeSubmitPanel>();
        panel.menu = service;
        panel.panel = group;
        panel.blockers = Compact(blockers);
        Transform frameT = group.transform.Find("Design Frame");
        RectTransform frame = frameT ? (RectTransform)frameT : (RectTransform)group.transform;
        panel.hint = ExistingHint(frame) ?? CupMenuHint.Create(frame, true, hintAnchor, Vector2.zero, 1f, false);
        var rect = (RectTransform)panel.hint.transform;
        rect.anchorMin = rect.anchorMax = hintAnchor;
        panel.hint.gameObject.SetActive(false);
        Dirty(panel, panel.hint);
    }

    const string MenuH = CupGameFactory.MenuHorizontalAxis, MenuV = CupGameFactory.MenuVerticalAxis;

    public static void EnsureMenuAxes()
    {
        var asset = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/InputManager.asset");
        if (asset == null || asset.Length == 0) return;
        var so = new SerializedObject(asset[0]);
        var axes = so.FindProperty("m_Axes");
        AddKeyAxis(axes, MenuH, "left", "right", "a", "d");
        AddKeyAxis(axes, MenuV, "down", "up", "s", "w");
        so.ApplyModifiedProperties();
    }

    static void AddKeyAxis(SerializedProperty axes, string name, string neg, string pos, string altNeg, string altPos)
    {
        for (int i = 0; i < axes.arraySize; i++)
            if (axes.GetArrayElementAtIndex(i).FindPropertyRelative("m_Name").stringValue == name) return;
        axes.InsertArrayElementAtIndex(axes.arraySize);
        var a = axes.GetArrayElementAtIndex(axes.arraySize - 1);
        a.FindPropertyRelative("m_Name").stringValue = name;
        a.FindPropertyRelative("descriptiveName").stringValue = "Menu navigation (keyboard only)";
        a.FindPropertyRelative("descriptiveNegativeName").stringValue = "";
        a.FindPropertyRelative("negativeButton").stringValue = neg;
        a.FindPropertyRelative("positiveButton").stringValue = pos;
        a.FindPropertyRelative("altNegativeButton").stringValue = altNeg;
        a.FindPropertyRelative("altPositiveButton").stringValue = altPos;
        a.FindPropertyRelative("gravity").floatValue = 3f;
        a.FindPropertyRelative("dead").floatValue = 0.001f;
        a.FindPropertyRelative("sensitivity").floatValue = 3f;
        a.FindPropertyRelative("snap").boolValue = true;
        a.FindPropertyRelative("invert").boolValue = false;
        a.FindPropertyRelative("type").intValue = 0;   // キーボードまたはマウスボタン。
        a.FindPropertyRelative("axis").intValue = 0;
        a.FindPropertyRelative("joyNum").intValue = 0;
    }

    // ジョイスティックとしても認識されるキーボードで、フォーカスが二重に動くのを防ぐ。
    public static void UseMenuAxes(Scene scene)
    {
        EnsureMenuAxes();
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (var module in root.GetComponentsInChildren<UnityEngine.EventSystems.StandaloneInputModule>(true))
            {
                module.horizontalAxis = MenuH;
                module.verticalAxis = MenuV;
                Dirty(module);
            }
    }

    public static string InstallEnds(Scene scene)
    {
        // タイトルの結果画面はデモ表示のため、決定操作はステージ側だけに設定する。
        if (!Find<GameStateManager>(scene)) return "no GameStateManager, end screens skipped";
        var done = new List<string>();
        CupGestureMenu service = null;
        ResultSequenceController result = Find<ResultSequenceController>(scene);
        if (result && result.retryButton && result.titleButton)
        {
            service = service ?? EnsureService(scene);
            BindEnd(result.gameObject, service, result.retryButton, result.titleButton);
            done.Add("result");
        }
        GameOverSequenceController gameOver = Find<GameOverSequenceController>(scene);
        if (gameOver && gameOver.retryButton && gameOver.titleButton)
        {
            service = service ?? EnsureService(scene);
            BindEnd(gameOver.gameObject, service, gameOver.retryButton, gameOver.titleButton);
            done.Add("game over");
        }
        PauseMenuController pause = Find<PauseMenuController>(scene);
        if (pause && pause.menuRoot && pause.menuRoot != pause.gameObject)
        {
            service = service ?? EnsureService(scene);
            BindPause(pause, service);
            done.Add("pause (shake)");
        }
        UseMenuAxes(scene);
        return done.Count == 0 ? "no result/game-over UI" : "end bindings: " + string.Join(", ", done);
    }

    // ポーズ直前の手の動きで決定しないよう、受付開始を少し遅らせる。
    static void BindPause(PauseMenuController pause, CupGestureMenu service)
    {
        GameObject overlay = pause.menuRoot;
        var group = overlay.GetComponent<CanvasGroup>();
        if (!group) group = Undo.AddComponent<CanvasGroup>(overlay);
        group.alpha = 1f;
        group.interactable = true;
        group.blocksRaycasts = true;
        var panel = overlay.GetComponent<CupShakeSubmitPanel>();
        if (!panel) panel = Undo.AddComponent<CupShakeSubmitPanel>(overlay);
        panel.menu = service;
        panel.panel = group;
        panel.blockers = new CanvasGroup[0];
        panel.armDelay = 0.6f;
        var frame = (RectTransform)overlay.transform;
        Vector2 anchor = new Vector2(0.5f, 0.16f);
        panel.hint = ExistingHint(frame) ?? CupMenuHint.Create(frame, true, anchor, Vector2.zero, 1f, false);
        var rect = (RectTransform)panel.hint.transform;
        rect.anchorMin = rect.anchorMax = anchor;
        panel.hint.gameObject.SetActive(false);
        Dirty(group, panel, panel.hint, service);
    }

    static void BindEnd(GameObject view, CupGestureMenu service, Button retry, Button title)
    {
        var binding = view.GetComponent<CupGestureScreenBinding>() ?? view.AddComponent<CupGestureScreenBinding>();
        binding.menu = service;
        binding.titleScreen = false;
        binding.titleButtons = new Button[0];
        binding.leftRetry = retry;
        binding.rightTitle = title;
        RectTransform frame = FindFrame(retry, title, view.transform);
        binding.endHintFrame = frame;
        // 案内はクリッピングの外に置き、実行時にボタンを基準として配置する。
        binding.hint = ExistingHint(frame) ?? CupMenuHint.Create(frame, false, new Vector2(.5f, .05f), Vector2.zero, 1f, false);
        binding.hint.gameObject.SetActive(false);
        Dirty(binding, binding.hint, service);
    }

    static RectTransform FindFrame(Button left, Button right, Transform view)
    {
        for (Transform t = left.transform.parent; t; t = t.parent)
            if (t.name == EndFrameName && right.transform.IsChildOf(t)) return (RectTransform)t;
        return (RectTransform)view;
    }

    static CupMenuHint ExistingHint(RectTransform frame)
    {
        if (!frame) return null;
        for (int i = 0; i < frame.childCount; i++)
        {
            Transform child = frame.GetChild(i);
            if (child.name == HintName && child.GetComponent<CupMenuHint>()) return child.GetComponent<CupMenuHint>();
        }
        return null;
    }

    static CanvasGroup[] Compact(params CanvasGroup[] groups)
    {
        var list = new List<CanvasGroup>();
        foreach (var g in groups) if (g) list.Add(g);
        return list.ToArray();
    }

    static T Find<T>(Scene scene) where T : Component
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            T found = root.GetComponentInChildren<T>(true);
            if (found) return found;
        }
        return null;
    }

    static void Dirty(params Object[] objects)
    {
        foreach (var o in objects)
        {
            if (!o) continue;
            EditorUtility.SetDirty(o);
            if (o is Component c && PrefabUtility.IsPartOfPrefabInstance(c)) PrefabUtility.RecordPrefabInstancePropertyModifications(c);
        }
    }
}
