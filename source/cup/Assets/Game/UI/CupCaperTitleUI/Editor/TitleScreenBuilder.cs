#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CupCaper.TitleUI.Editor
{
    /// <summary>専用タイトルシーンに UI を作成するエディター用ツール。</summary>
    public static class TitleScreenBuilder
    {
        private const string AssetRoot = "Assets/Game/UI/CupCaperTitleUI/";
        private static readonly Vector2 ReferenceSize = new Vector2(1920f, 1080f);
        private static readonly Color WaterBlue = new Color(0.494f, 0.647f, 0.706f, 1f);

        [MenuItem("Tools/Cup Game/Setup/Create Title Screen UI")]
        public static void CreateTitleScreen()
        {
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("Cup Caper", "Play モードを終了してから実行してください。", "OK");
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            TitleScreenController existing = FindInScene<TitleScreenController>(scene);
            if (existing != null)
            {
                Selection.activeGameObject = existing.gameObject;
                EditorGUIUtility.PingObject(existing.gameObject);
                Debug.Log("Cup Caper: このシーンにはタイトル UI が既にあります。既存の UI を選択しました。", existing);
                return;
            }

            string[] textureNames =
            {
                "Background", "Title", "Subtitle", "StartLabel", "QuitLabel", "VolumeLabel", "Knob", "Pixel"
            };
            foreach (string textureName in textureNames)
            {
                if (!PrepareTexture(textureName))
                    return;
            }

            Font numberFont = AssetDatabase.LoadAssetAtPath<Font>(AssetRoot + "Fonts/Rubik-Bold.ttf");
            Font japaneseFont = AssetDatabase.LoadAssetAtPath<Font>(AssetRoot + "Fonts/MPLUSRounded1c-Medium.ttf");
            if (numberFont == null || japaneseFont == null)
            {
                Debug.LogError("Cup Caper: Fonts フォルダーの Rubik-Bold.ttf と MPLUSRounded1c-Medium.ttf を確認してください。");
                return;
            }

            EventSystem existingEventSystem = FindInScene<EventSystem>(scene);
            if (!ValidateExistingEventSystem(existingEventSystem))
                return;
            Type inputSystemModuleType = GetInputSystemModuleType();
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            if (existingEventSystem == null && inputSystemModuleType == null)
            {
                Debug.LogError("Cup Caper: InputSystemUIInputModule を読み込めません。Input System のインポート完了後に再実行してください。");
                return;
            }
#endif

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Create Cup Caper Title Screen");

            GameObject root = CreateObject("Cup Caper Title UI", null);
            Canvas canvas = Undo.AddComponent<Canvas>(root);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 0;

            CanvasScaler scaler = Undo.AddComponent<CanvasScaler>(root);
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = ReferenceSize;
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            scaler.referencePixelsPerUnit = 100f;
            Undo.AddComponent<GraphicRaycaster>(root);

            TitleScreenController controller = Undo.AddComponent<TitleScreenController>(root);
            controller.gameplaySceneName = string.Empty;
            controller.defaultVolume = 0.7f;
            controller.confirmClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Game/UI/CupCaperGameOver/Audio/Confirm.wav");

            RectTransform backgroundBounds = CreateRect("Background Bounds", root.transform);
            Stretch(backgroundBounds);
            RectTransform backgroundRect = CreateRect("Background", backgroundBounds);
            Image background = Undo.AddComponent<Image>(backgroundRect.gameObject);
            background.sprite = LoadSprite("Background");
            background.raycastTarget = false;
            background.preserveAspect = false;
            AspectRatioFitter backgroundFit = Undo.AddComponent<AspectRatioFitter>(backgroundRect.gameObject);
            backgroundFit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            backgroundFit.aspectRatio = background.sprite.rect.width / background.sprite.rect.height;

            RectTransform content = CreateRect("Title Content (1920 x 1080)", root.transform);
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(0.5f, 0.5f);
            content.sizeDelta = ReferenceSize;
            content.anchoredPosition = Vector2.zero;
            TitleForegroundFit foregroundFit = Undo.AddComponent<TitleForegroundFit>(root);
            foregroundFit.content = content;
            foregroundFit.referenceSize = ReferenceSize;

            AddImage("Title", content, "Title", 176f, 205f, 650f, 110f);
            AddImage("Subtitle", content, "Subtitle", 180f, 345f, 580f, 40f);
            Button start = CreateButton("Game Start", content, "StartLabel", 176f, 472f, 600f, 88f, 260f, 46f, true);
            Button quit = CreateButton("Game Exit", content, "QuitLabel", 176f, 578f, 600f, 88f, 230f, 46f, false);
            AddImage("Master Volume Label", content, "VolumeLabel", 178f, 748f, 120f, 34f);

            Text volumeValue = CreateText("Volume Value", content, numberFont, 27, TextAnchor.MiddleRight,
                666f, 748f, 110f, 34f);
            volumeValue.text = "70%";
            Slider masterVolume = CreateVolumeSlider(content);
            masterVolume.value = controller.defaultVolume;

            Text status = CreateText("Status", content, japaneseFont, 22, TextAnchor.UpperLeft,
                178f, 872f, 680f, 80f);
            status.color = new Color(1f, 1f, 1f, 0.72f);
            status.text = string.Empty;

            controller.startButton = start;
            controller.quitButton = quit;
            controller.masterVolumeSlider = masterVolume;
            controller.volumeValueText = volumeValue;
            controller.statusText = status;
            SetNavigation(start, masterVolume, quit);
            SetNavigation(quit, start, masterVolume);
            SetNavigation(masterVolume, quit, start);

            if (existingEventSystem == null)
                CreateEventSystem(scene, inputSystemModuleType, start.gameObject);

            // 既存のカメラ・リスナーは変更しない。
            if (FindInScene<AudioListener>(scene) == null)
            {
                GameObject listener = CreateObject("Title Audio Listener", root.transform);
                Undo.AddComponent<AudioListener>(listener);
            }

            EditorUtility.SetDirty(controller);
            Canvas.ForceUpdateCanvases();
            foregroundFit.Refresh();
            EditorSceneManager.MarkSceneDirty(scene);
            Undo.CollapseUndoOperations(undoGroup);
            Selection.activeGameObject = root;
            Debug.Log("Cup Caper: タイトル UI を作成しました。TitleScreenController の Gameplay Scene Name に実際のゲームシーン名を設定してください。タイトルとゲームの両シーンを Build Settings に登録し、シーンを保存してください。シーン名と Build Settings は自動変更していません。", root);
        }

        private static bool PrepareTexture(string name)
        {
            string path = AssetRoot + "Textures/" + name + ".png";
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                Debug.LogError("Cup Caper: 画像が見つかりません: " + path);
                return false;
            }

            bool needsUpdate = importer.textureType != TextureImporterType.Sprite ||
                importer.spriteImportMode != SpriteImportMode.Single || importer.mipmapEnabled ||
                !importer.alphaIsTransparency || importer.textureCompression != TextureImporterCompression.Uncompressed ||
                importer.maxTextureSize < 2048 || importer.filterMode != FilterMode.Bilinear ||
                importer.wrapMode != TextureWrapMode.Clamp;
            if (needsUpdate)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.maxTextureSize = Mathf.Max(2048, importer.maxTextureSize);
                importer.filterMode = FilterMode.Bilinear;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path) != null;
        }

        private static Sprite LoadSprite(string name)
        {
            return AssetDatabase.LoadAssetAtPath<Sprite>(AssetRoot + "Textures/" + name + ".png");
        }

        private static GameObject CreateObject(string name, Transform parent)
        {
            GameObject value = new GameObject(name, typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(value, "Create Title UI Object");
            if (parent != null)
                value.transform.SetParent(parent, false);
            return value;
        }

        private static RectTransform CreateRect(string name, Transform parent)
        {
            return (RectTransform)CreateObject(name, parent).transform;
        }

        private static void SetTopLeftRect(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static Image AddImage(string name, Transform parent, string spriteName,
            float x, float y, float width, float height)
        {
            RectTransform rect = CreateRect(name, parent);
            SetTopLeftRect(rect, x, y, width, height);
            Image image = Undo.AddComponent<Image>(rect.gameObject);
            image.sprite = LoadSprite(spriteName);
            image.preserveAspect = true;
            image.raycastTarget = false;
            return image;
        }

        private static Button CreateButton(string name, Transform parent, string labelSprite,
            float x, float y, float width, float height, float labelWidth, float labelHeight, bool primary)
        {
            RectTransform rect = CreateRect(name, parent);
            SetTopLeftRect(rect, x, y, width, height);
            Image fill = Undo.AddComponent<Image>(rect.gameObject);
            fill.sprite = LoadSprite("Pixel");
            fill.raycastTarget = true;
            Button button = Undo.AddComponent<Button>(rect.gameObject);
            button.targetGraphic = fill;
            button.transition = Selectable.Transition.ColorTint;
            ColorBlock colors = button.colors;
            colors.normalColor = new Color(WaterBlue.r, WaterBlue.g, WaterBlue.b, primary ? 0.20f : 0.09f);
            colors.highlightedColor = new Color(0.70f, 0.83f, 0.88f, 0.36f);
            colors.selectedColor = new Color(0.64f, 0.79f, 0.85f, 0.30f);
            colors.pressedColor = new Color(0.42f, 0.62f, 0.69f, 0.48f);
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.07f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.12f;
            button.colors = colors;
            // ColorTint は CanvasRenderer 側で乗算されるため、元の色は白に保つ。
            fill.color = Color.white;

            AddBorder(rect, width, height, new Color(1f, 1f, 1f, primary ? 0.45f : 0.30f));
            Image label = AddImage("Label", rect, labelSprite,
                (width - labelWidth) * 0.5f, (height - labelHeight) * 0.5f, labelWidth, labelHeight);
            label.preserveAspect = true;
            return button;
        }

        private static void AddBorder(RectTransform parent, float width, float height, Color color)
        {
            AddLine("Top Border", parent, 0f, 0f, width, 1f, color);
            AddLine("Bottom Border", parent, 0f, height - 1f, width, 1f, color);
            AddLine("Left Border", parent, 0f, 0f, 1f, height, color);
            AddLine("Right Border", parent, width - 1f, 0f, 1f, height, color);
        }

        private static Image AddLine(string name, Transform parent, float x, float y, float width, float height, Color color)
        {
            Image line = AddImage(name, parent, "Pixel", x, y, width, height);
            line.preserveAspect = false;
            line.color = color;
            return line;
        }

        private static Text CreateText(string name, Transform parent, Font font, int size, TextAnchor alignment,
            float x, float y, float width, float height)
        {
            RectTransform rect = CreateRect(name, parent);
            SetTopLeftRect(rect, x, y, width, height);
            Text label = Undo.AddComponent<Text>(rect.gameObject);
            label.font = font;
            label.fontSize = size;
            label.alignment = alignment;
            label.color = Color.white;
            label.raycastTarget = false;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            return label;
        }

        private static Slider CreateVolumeSlider(Transform parent)
        {
            RectTransform rect = CreateRect("Master Volume Slider", parent);
            SetTopLeftRect(rect, 178f, 806f, 598f, 24f);
            Image hitArea = Undo.AddComponent<Image>(rect.gameObject);
            hitArea.sprite = LoadSprite("Pixel");
            hitArea.color = Color.clear;
            hitArea.raycastTarget = true;

            AddLine("Track", rect, 10f, 10f, 578f, 4f, new Color(1f, 1f, 1f, 0.20f));
            RectTransform fillArea = CreateRect("Fill Area", rect);
            SetTopLeftRect(fillArea, 10f, 10f, 578f, 4f);
            RectTransform fillRect = CreateRect("Fill", fillArea);
            Stretch(fillRect);
            Image fill = Undo.AddComponent<Image>(fillRect.gameObject);
            fill.sprite = LoadSprite("Pixel");
            fill.color = WaterBlue;
            fill.raycastTarget = false;

            RectTransform handleArea = CreateRect("Handle Slide Area", rect);
            SetTopLeftRect(handleArea, 10f, 2f, 578f, 20f);
            RectTransform handleRect = CreateRect("Handle", handleArea);
            handleRect.anchorMin = handleRect.anchorMax = new Vector2(0.7f, 0.5f);
            handleRect.pivot = new Vector2(0.5f, 0.5f);
            // Slider が Y アンカーを 0～1 に広げるため、高さは親の 20px を使う。
            handleRect.sizeDelta = new Vector2(20f, 0f);
            handleRect.anchoredPosition = Vector2.zero;
            Image handle = Undo.AddComponent<Image>(handleRect.gameObject);
            handle.sprite = LoadSprite("Knob");
            handle.color = Color.white;
            handle.raycastTarget = false;

            Slider slider = Undo.AddComponent<Slider>(rect.gameObject);
            slider.fillRect = fillRect;
            slider.handleRect = handleRect;
            slider.targetGraphic = handle;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.wholeNumbers = false;
            ColorBlock colors = slider.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.80f, 0.93f, 1f, 1f);
            colors.selectedColor = new Color(0.68f, 0.87f, 0.97f, 1f);
            colors.pressedColor = WaterBlue;
            colors.disabledColor = new Color(1f, 1f, 1f, 0.3f);
            colors.fadeDuration = 0.12f;
            slider.colors = colors;
            return slider;
        }

        private static void SetNavigation(Selectable selectable, Selectable previous, Selectable next)
        {
            Navigation navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = previous,
                selectOnDown = next,
                selectOnLeft = null,
                selectOnRight = null
            };
            selectable.navigation = navigation;
        }

        private static Type GetInputSystemModuleType()
        {
#if ENABLE_INPUT_SYSTEM
            return Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
#else
            return null;
#endif
        }

        private static bool ValidateExistingEventSystem(EventSystem system)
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

                string moduleName = module.GetType().FullName;
                if (moduleName == "UnityEngine.InputSystem.UI.InputSystemUIInputModule")
                {
#if ENABLE_INPUT_SYSTEM
                    return true;
#else
                    continue;
#endif
                }

                if (module is StandaloneInputModule || moduleName == "UnityEngine.EventSystems.TouchInputModule")
                {
#if ENABLE_LEGACY_INPUT_MANAGER || !ENABLE_INPUT_SYSTEM
                    return true;
#else
                    continue;
#endif
                }

                // 独自の入力モジュールは実装を変更せず、そのまま使用する。
                Debug.Log("Cup Caper: 既存の独自 UI 入力モジュールを使用します: " + moduleName + "。作成後にクリックとキーボード操作を確認してください。", module);
                return true;
            }

#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            Debug.LogError("Cup Caper: 既存の EventSystem に、この Input System 設定で使用できる有効な UI 入力モジュールがありません。Input System UI Input Module を追加・有効化し、Actions を設定してから再実行してください。Standalone Input Module は Input System のみの設定では使用できません。既存の設定は変更していません。", system);
#elif ENABLE_INPUT_SYSTEM
            Debug.LogError("Cup Caper: 既存の EventSystem に有効な UI 入力モジュールがありません。Input System UI Input Module または Standalone Input Module を追加・有効化してから再実行してください。既存の設定は変更していません。", system);
#else
            Debug.LogError("Cup Caper: 既存の EventSystem に使用できる有効な UI 入力モジュールがありません。Standalone Input Module を追加・有効化してから再実行してください。Input System UI Input Module を使用する場合は Player Settings の Active Input Handling も対応する設定に変更してください。既存の設定は変更していません。", system);
#endif
            return false;
        }

        private static void CreateEventSystem(Scene scene, Type inputModuleType, GameObject firstSelected)
        {
            GameObject eventObject = new GameObject("EventSystem");
            Undo.RegisterCreatedObjectUndo(eventObject, "Create Title EventSystem");
            SceneManager.MoveGameObjectToScene(eventObject, scene);
            EventSystem system = Undo.AddComponent<EventSystem>(eventObject);
            system.firstSelectedGameObject = firstSelected;
            if (inputModuleType != null)
            {
                Component module = Undo.AddComponent(eventObject, inputModuleType);
                MethodInfo assignActions = inputModuleType.GetMethod("AssignDefaultActions", BindingFlags.Instance | BindingFlags.Public);
                if (assignActions != null)
                    assignActions.Invoke(module, null);
            }
            else
            {
                Undo.AddComponent<StandaloneInputModule>(eventObject);
            }
        }

        private static T FindInScene<T>(Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T component = root.GetComponentInChildren<T>(true);
                if (component != null)
                    return component;
            }
            return null;
        }
    }
}
#endif
