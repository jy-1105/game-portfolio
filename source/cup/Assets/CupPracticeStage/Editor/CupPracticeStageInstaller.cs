using System;
using System.Collections.Generic;
using System.Linq;
using CupCaper.MenuUI;
using CupCaper.PauseUI;
using CupCaper.TitleUI;
using CupMenuControls;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace CupCaper.Practice.Editor
{
    /// <summary>
    /// Connects the practice scene to the main game's UI and adds it as the leftmost slot of the
    /// title's stage select. Safe to run again: every step checks what is already there.
    /// </summary>
    public static class CupPracticeStageInstaller
    {
        public const string PracticeScenePath = "Assets/CupPracticeStage/Scenes/CupPractice.unity";
        const string PracticeSceneName = "CupPractice";
        const string TitleScenePath = "Assets/Scenes/Title.unity";
        const string HouseScenePath = "Assets/Scenes/CorridorHomeChoices_Gameplay_Quality.unity";
        const string MenuPrefabPath = "Assets/Game/UI/CupCaperMenuUI/Generated/CupMenuUI.prefab";
        const string HudPrefabPath = "Assets/Game/Prefabs/HUD.prefab";
        const string SystemsPrefabPath = "Assets/CupPracticeStage/Resources/CupPracticeStage/PracticeSystems.prefab";
        const string TutorialLabel = "チュートリアル";
        const string PauseRootName = "Cup Caper Pause UI";
        const string GestureServiceName = "Cup Gesture Menu Service";
        const string CompleteOverlayName = "Practice Complete Overlay";

        [MenuItem("Tools/Cup Practice/Install Tutorial Stage")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before installing the tutorial stage.");
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            var restore = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                PrepareSystemsPrefab();
                PreparePracticeScene();
                PrepareMenuPrefab();
                PrepareTitleScene();
                EnableScene(PracticeScenePath);
                AssetDatabase.SaveAssets();
                Debug.Log("Cup Practice: tutorial installed as the leftmost stage-select slot.");
            }
            finally
            {
                if (restore != null && restore.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(restore);
            }
        }

        // The pause menu's 「タイトルへ」 reads the title scene from GameStateManager, a serialized field.
        static void PrepareSystemsPrefab()
        {
            var root = PrefabUtility.LoadPrefabContents(SystemsPrefabPath);
            try
            {
                var state = root.GetComponent<GameStateManager>();
                if (!state) state = root.AddComponent<GameStateManager>();
                var so = new SerializedObject(state);
                so.FindProperty("titleSceneName").stringValue = "Title";
                so.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, SystemsPrefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static void PreparePracticeScene()
        {
            var practice = EditorSceneManager.OpenScene(PracticeScenePath, OpenSceneMode.Single);
            var house = EditorSceneManager.OpenScene(HouseScenePath, OpenSceneMode.Additive);
            try
            {
                GameObject service = CopyRoot(house, practice, GestureServiceName);
                GameObject pauseRoot = CopyRoot(house, practice, PauseRootName);
                if (!Roots(practice).Any(r => r.GetComponent<EventSystem>()))
                {
                    var source = Roots(house).First(r => r.GetComponent<EventSystem>());
                    var copy = Object.Instantiate(source);
                    copy.name = source.name;
                    SceneManager.MoveGameObjectToScene(copy, practice);
                }

                var gestureMenu = service.GetComponent<CupGestureMenu>();
                var pause = pauseRoot.GetComponent<PauseMenuController>();
                pause.gameState = null;   // the director assigns the runtime GameStateManager
                var pauseOverlay = pause.menuRoot;
                SetLabel(pause.retryButton, "もう一度");
                SetLabel(pause.titleButton, "タイトルへ");
                foreach (var shake in pauseRoot.GetComponentsInChildren<CupShakeSubmitPanel>(true))
                    shake.menu = gestureMenu;

                // Completion panel: a second copy of the pause overlay, driven by the director.
                Transform existing = pauseRoot.transform.Find(CompleteOverlayName);
                if (existing) Object.DestroyImmediate(existing.gameObject);
                var complete = Object.Instantiate(pauseOverlay, pauseRoot.transform, false);
                complete.name = CompleteOverlayName;
                complete.SetActive(false);
                var completeShake = complete.GetComponent<CupShakeSubmitPanel>();
                if (completeShake)
                {
                    completeShake.menu = gestureMenu;
                    completeShake.panel = complete.GetComponent<CanvasGroup>();
                }
                // While the end panel is open the (disabled) pause overlay never shows, but keep the
                // pause panel from reacting if both were ever visible.
                var pauseShake = pauseOverlay.GetComponent<CupShakeSubmitPanel>();
                if (pauseShake && completeShake)
                    pauseShake.blockers = new[] { complete.GetComponent<CanvasGroup>() };

                Button retry = FindButton(complete, pause.retryButton.name);
                Button title = FindButton(complete, pause.titleButton.name);
                Text heading = FindText(complete, "Heading");
                Text status = pause.statusText ? FindText(complete, pause.statusText.name) : null;
                Text hint = FindText(complete, "Resume Hint");
                if (hint) hint.text = "";
                if (heading) heading.text = "窓辺でひと休み";

                var director = Roots(practice).Select(r => r.GetComponentInChildren<CupPracticeDirector>(true)).First(d => d);
                var so = new SerializedObject(director);
                so.FindProperty("hudPrefab").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(HudPrefabPath);
                so.FindProperty("pauseMenu").objectReferenceValue = pause;
                so.FindProperty("completePanel").objectReferenceValue = complete.GetComponent<CanvasGroup>();
                so.FindProperty("completeHeading").objectReferenceValue = heading;
                so.FindProperty("completeMessage").objectReferenceValue = status;
                so.FindProperty("completeRetry").objectReferenceValue = retry;
                so.FindProperty("completeTitle").objectReferenceValue = title;
                so.ApplyModifiedPropertiesWithoutUndo();

                EditorSceneManager.MarkSceneDirty(practice);
                if (!EditorSceneManager.SaveScene(practice))
                    throw new InvalidOperationException("The practice scene could not be saved.");
            }
            finally { EditorSceneManager.CloseScene(house, true); }
        }

        static GameObject CopyRoot(Scene from, Scene to, string name)
        {
            foreach (var old in Roots(to).Where(r => r.name == name).ToArray()) Object.DestroyImmediate(old);
            var source = Roots(from).FirstOrDefault(r => r.name == name);
            if (!source) throw new InvalidOperationException("Main stage object not found: " + name);
            var copy = Object.Instantiate(source);
            copy.name = name;
            SceneManager.MoveGameObjectToScene(copy, to);
            return copy;
        }

        static void PrepareMenuPrefab()
        {
            var root = PrefabUtility.LoadPrefabContents(MenuPrefabPath);
            try
            {
                var menu = root.GetComponentInChildren<CupMenuController>(true);
                var home = menu.homeStageButton;
                var hospital = menu.hospitalStageButton;
                var tutorial = menu.tutorialStageButton;
                if (!tutorial)
                {
                    tutorial = Object.Instantiate(home, home.transform.parent, false);
                    tutorial.name = TutorialLabel;
                    tutorial.transform.SetSiblingIndex(home.transform.GetSiblingIndex());
                    menu.tutorialStageButton = tutorial;
                }
                // Left to right: チュートリアル, 家, 病院 inside the card's 860 px inner width.
                Place(tutorial, 530f);
                Place(home, 825f);
                Place(hospital, 1120f);
                var label = tutorial.GetComponentInChildren<TMP_Text>(true);
                label.text = TutorialLabel;
                label.fontSize = 28f;
                EditorUtility.SetDirty(menu);
                PrefabUtility.SaveAsPrefabAsset(root, MenuPrefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static void Place(Button button, float x)
        {
            var rect = (RectTransform)button.transform;
            rect.anchoredPosition = new Vector2(x, rect.anchoredPosition.y);
            rect.sizeDelta = new Vector2(270f, rect.sizeDelta.y);
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label) ((RectTransform)label.transform).sizeDelta = new Vector2(230f, rect.sizeDelta.y);
        }

        static void PrepareTitleScene()
        {
            var scene = EditorSceneManager.OpenScene(TitleScenePath, OpenSceneMode.Single);
            var menu = Roots(scene).Select(r => r.GetComponentInChildren<CupMenuController>(true)).First(m => m);
            var title = Roots(scene).Select(r => r.GetComponentInChildren<TitleScreenController>(true)).First(t => t);
            title.tutorialSceneName = PracticeSceneName;
            EditorUtility.SetDirty(title);
            bool wired = false;
            for (int i = 0; i < menu.onStartTutorial.GetPersistentEventCount(); i++)
                wired |= menu.onStartTutorial.GetPersistentTarget(i) == title &&
                         menu.onStartTutorial.GetPersistentMethodName(i) == nameof(TitleScreenController.StartTutorial);
            if (!wired)
            {
                UnityEventTools.AddPersistentListener(menu.onStartTutorial, title.StartTutorial);
                PrefabUtility.RecordPrefabInstancePropertyModifications(menu);
                EditorUtility.SetDirty(menu);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("The Title scene could not be saved.");
        }

        static void EnableScene(string path)
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            int index = scenes.FindIndex(s => s.path == path);
            if (index >= 0 && scenes[index].enabled) return;
            if (index < 0) scenes.Add(new EditorBuildSettingsScene(path, true));
            else scenes[index] = new EditorBuildSettingsScene(path, true);
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        static IEnumerable<GameObject> Roots(Scene scene) => scene.GetRootGameObjects();

        static void SetLabel(Button button, string text)
        {
            var label = button ? button.GetComponentInChildren<Text>(true) : null;
            if (label) label.text = text;
        }

        static Button FindButton(GameObject root, string name) =>
            root.GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.name == name);

        static Text FindText(GameObject root, string name) =>
            root.GetComponentsInChildren<Text>(true).FirstOrDefault(t => t.name == name);
    }
}
