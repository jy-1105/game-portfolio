#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CupCaper.PauseUI.Editor
{
    /// <summary>既存のゲームシーンに一時停止メニューを追加します。</summary>
    public static class PauseMenuBuilder
    {
        private const string FontRoot = "Assets/Game/UI/CupCaperPauseUI/Fonts/";

        [MenuItem("Tools/Cup Game/Setup/Add Pause Menu")]
        public static void AddPauseMenu()
        {
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("Cup Caper", "Play モードを終了してから実行してください。", "OK");
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            PauseMenuController existing = FindInScene<PauseMenuController>(scene);
            if (existing != null)
            {
                Selection.activeGameObject = existing.gameObject;
                EditorGUIUtility.PingObject(existing.gameObject);
                Debug.Log("Cup Caper: このシーンの既存の一時停止メニューを選択しました。", existing);
                return;
            }

            global::GameStateManager gameState = FindInScene<global::GameStateManager>(scene);
            if (gameState == null)
            {
                Debug.LogError("Cup Caper: 現在のシーンに GameStateManager がありません。ゲームプレイ用シーンを開いた状態で実行してください。シーンや既存オブジェクトは変更していません。");
                return;
            }

            Font bold = AssetDatabase.LoadAssetAtPath<Font>(FontRoot + "MPLUSRounded1c-Bold.ttf");
            Font medium = AssetDatabase.LoadAssetAtPath<Font>(FontRoot + "MPLUSRounded1c-Medium.ttf");
            if (bold == null || medium == null)
            {
                Debug.LogError("Cup Caper: CupCaperPauseUI/Fonts の M PLUS Rounded 1c Bold と Medium を確認してください。");
                return;
            }

            EventSystem eventSystem = FindInScene<EventSystem>(scene);
            if (!ValidateEventSystem(eventSystem))
                return;

            Type inputSystemModule = GetInputSystemModuleType();
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            if (eventSystem == null && inputSystemModule == null)
            {
                Debug.LogError("Cup Caper: InputSystemUIInputModule を読み込めません。Input System のインポート完了後に再実行してください。");
                return;
            }
#endif

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Add Cup Caper Pause Menu");

            RectTransform root = CreateRect("Cup Caper Pause UI", null);
            Canvas canvas = Undo.AddComponent<Canvas>(root.gameObject);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            CanvasScaler scaler = Undo.AddComponent<CanvasScaler>(root.gameObject);
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            Undo.AddComponent<GraphicRaycaster>(root.gameObject);

            PauseMenuController controller = Undo.AddComponent<PauseMenuController>(root.gameObject);
            RectTransform overlay = CreateRect("Pause Overlay", root);
            Stretch(overlay);
            AddImage(overlay, new Color(0f, 0f, 0f, 0.64f), true);

            RectTransform panel = CreateRect("Pause Panel", overlay);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
            panel.anchoredPosition = Vector2.zero;
            panel.sizeDelta = new Vector2(680f, 540f);
            AddImage(panel, new Color(23f / 255f, 35f / 255f, 45f / 255f, 0.94f), true);
            AddBorder(panel, 680f, 540f, new Color(1f, 1f, 1f, 0.24f));

            CreateText("Heading", panel, bold, "一時停止", 48, 80f, 48f, 520f, 68f);
            Button retry = CreateButton("Retry", panel, bold, "リトライ", 80f, 204f);
            Button title = CreateButton("Return To Title", panel, bold, "タイトルへ", 80f, 308f);
            Text status = CreateText("Status", panel, medium, string.Empty, 18, 80f, 410f, 520f, 48f);
            status.color = new Color(1f, 1f, 1f, 0.82f);
            Text hint = CreateText("Resume Hint", panel, medium, "Escキーでもどる", 22, 80f, 478f, 520f, 32f);
            hint.color = new Color(1f, 1f, 1f, 0.65f);
            SetNavigation(retry, title);
            SetNavigation(title, retry);

            controller.gameState = gameState;
            controller.menuRoot = overlay.gameObject;
            controller.retryButton = retry;
            controller.titleButton = title;
            controller.statusText = status;
            controller.pauseAudio = true;

            // 入力監視を行う親は有効なまま、表示部分だけを隠す。
            overlay.gameObject.SetActive(false);
            if (eventSystem == null)
                CreateEventSystem(scene, inputSystemModule);

            EditorUtility.SetDirty(controller);
            EditorSceneManager.MarkSceneDirty(scene);
            Undo.CollapseUndoOperations(undoGroup);
            Selection.activeGameObject = root.gameObject;
            Debug.Log("Cup Caper: 一時停止メニューを追加しました。Play 中は Esc で表示・再開できます。GameStateManager の Title Scene Name と Build Settings の登録を確認してください。既存オブジェクトやシーンの保存内容は変更していません。", root);
        }

        private static RectTransform CreateRect(string name, Transform parent)
        {
            GameObject value = new GameObject(name, typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(value, "Create Pause UI Object");
            if (parent != null)
                value.transform.SetParent(parent, false);
            return (RectTransform)value.transform;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void TopLeft(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static Image AddImage(RectTransform rect, Color color, bool raycast)
        {
            Image image = Undo.AddComponent<Image>(rect.gameObject);
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        private static Text CreateText(string name, Transform parent, Font font, string content, int size,
            float x, float y, float width, float height)
        {
            RectTransform rect = CreateRect(name, parent);
            TopLeft(rect, x, y, width, height);
            Text label = Undo.AddComponent<Text>(rect.gameObject);
            label.font = font;
            label.text = content;
            label.fontSize = size;
            label.color = Color.white;
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.raycastTarget = false;
            return label;
        }

        private static Button CreateButton(string name, Transform parent, Font font, string label, float x, float y)
        {
            RectTransform rect = CreateRect(name, parent);
            TopLeft(rect, x, y, 520f, 84f);
            Image image = AddImage(rect, Color.white, true);
            Button button = Undo.AddComponent<Button>(rect.gameObject);
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            ColorBlock colors = button.colors;
            colors.normalColor = new Color(0.62f, 0.77f, 0.83f, 0.14f);
            colors.highlightedColor = new Color(0.70f, 0.84f, 0.90f, 0.35f);
            colors.selectedColor = new Color(0.62f, 0.79f, 0.86f, 0.30f);
            colors.pressedColor = new Color(0.42f, 0.62f, 0.69f, 0.48f);
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.07f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.12f;
            button.colors = colors;
            AddBorder(rect, 520f, 84f, new Color(1f, 1f, 1f, 0.30f));
            CreateText("Label", rect, font, label, 32, 20f, 8f, 480f, 68f);
            return button;
        }

        private static void AddBorder(RectTransform parent, float width, float height, Color color)
        {
            AddLine("Top Border", parent, 0f, 0f, width, 1f, color);
            AddLine("Bottom Border", parent, 0f, height - 1f, width, 1f, color);
            AddLine("Left Border", parent, 0f, 0f, 1f, height, color);
            AddLine("Right Border", parent, width - 1f, 0f, 1f, height, color);
        }

        private static void AddLine(string name, Transform parent, float x, float y, float width, float height, Color color)
        {
            RectTransform rect = CreateRect(name, parent);
            TopLeft(rect, x, y, width, height);
            AddImage(rect, color, false);
        }

        private static void SetNavigation(Selectable control, Selectable other)
        {
            control.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = other,
                selectOnDown = other
            };
        }

        private static Type GetInputSystemModuleType()
        {
#if ENABLE_INPUT_SYSTEM
            return Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
#else
            return null;
#endif
        }

        private static bool ValidateEventSystem(EventSystem system)
        {
            if (system == null)
                return true;
            if (!system.isActiveAndEnabled)
            {
                Debug.LogError("Cup Caper: 既存の EventSystem が無効です。オブジェクトと EventSystem コンポーネントを有効にしてから再実行してください。既存の設定は変更していません。", system);
                return false;
            }

            foreach (BaseInputModule module in system.GetComponents<BaseInputModule>())
            {
                if (!module.isActiveAndEnabled)
                    continue;
                string name = module.GetType().FullName;
                if (name == "UnityEngine.InputSystem.UI.InputSystemUIInputModule")
                {
#if ENABLE_INPUT_SYSTEM
                    return true;
#else
                    continue;
#endif
                }
                if (module is StandaloneInputModule || name == "UnityEngine.EventSystems.TouchInputModule")
                {
#if ENABLE_LEGACY_INPUT_MANAGER || !ENABLE_INPUT_SYSTEM
                    return true;
#else
                    continue;
#endif
                }
                Debug.Log("Cup Caper: 既存の独自 UI 入力モジュールを使用します: " + name + "。Play 中の UI 操作を確認してください。", module);
                return true;
            }

#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Debug.LogError("Cup Caper: 有効な UI 入力モジュールがありません。既存の EventSystem に Input System UI Input Module を設定・有効化してから再実行してください。Standalone Input Module は Input System のみの設定では使用できません。", system);
#elif ENABLE_INPUT_SYSTEM
            Debug.LogError("Cup Caper: 有効な UI 入力モジュールがありません。既存の EventSystem の Input System UI Input Module または Standalone Input Module を有効にしてから再実行してください。", system);
#else
            Debug.LogError("Cup Caper: 有効な UI 入力モジュールがありません。既存の EventSystem に Standalone Input Module を設定・有効化してから再実行してください。", system);
#endif
            return false;
        }

        private static void CreateEventSystem(Scene scene, Type inputSystemModule)
        {
            GameObject value = new GameObject("EventSystem");
            Undo.RegisterCreatedObjectUndo(value, "Create Pause EventSystem");
            SceneManager.MoveGameObjectToScene(value, scene);
            Undo.AddComponent<EventSystem>(value);
            if (inputSystemModule == null)
            {
                Undo.AddComponent<StandaloneInputModule>(value);
                return;
            }
            Component module = Undo.AddComponent(value, inputSystemModule);
            MethodInfo assign = inputSystemModule.GetMethod("AssignDefaultActions", BindingFlags.Instance | BindingFlags.Public);
            if (assign != null)
                assign.Invoke(module, null);
        }

        private static T FindInScene<T>(Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T value = root.GetComponentInChildren<T>(true);
                if (value != null)
                    return value;
            }
            return null;
        }
    }
}
#endif
