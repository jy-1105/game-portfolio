// Unity 2022.3 の uGUI。日本語の文字は画像なので TextMesh Pro に依存しない。
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace CupCaper.GameOverUI.Editor
{
    public static class GameOverUIBuilder
    {
        private const string Root = "Assets/Game/UI/CupCaperGameOver";
        private const string Menu = "Tools/Cup Game/Setup/Create Game Over UI (Demo)";
        private const string UndoName = "Create Cup Caper Game Over UI";

        [MenuItem(Menu, false, 110)]
        public static void CreateDemo()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Cup Caper: stop Play mode before creating the Game Over UI.");
                return;
            }

            GameObject canvasObject = null;
            GameObject newEventSystem = null;
            string createdPrefabPath = null;
            int undoGroup = -1;
            try
            {
                ValidateFiles();
                ImportPackageArtAndAudio();
                EnsureFolder(Root + "/Prefabs");
                Undo.IncrementCurrentGroup();
                undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName(UndoName);

                canvasObject = NewRect("CupCaper Game Over UI", null).gameObject;
                var canvas = canvasObject.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 110;
                var scaler = canvasObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                // 画面の縦横比が違っても、中央に 16:9 のデザインを保つ。
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
                scaler.referencePixelsPerUnit = 100;
                canvasObject.AddComponent<GraphicRaycaster>();
                var controller = canvasObject.AddComponent<GameOverSequenceController>();

                controller.dimmer = NewImage("Dimmer (opacity is set on the controller)", canvasObject.transform, null);
                Stretch(controller.dimmer.rectTransform);
                controller.dimmer.color = new Color(.10f, .08f, .06f, .56f);
                controller.dimmerOpacity = .56f;
                controller.dimmer.raycastTarget = true;

                var frame = NewRect("DesignFrame 1920 x 1080", canvasObject.transform);
                frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(.5f, .5f);
                frame.sizeDelta = new Vector2(1920, 1080);
                frame.anchoredPosition = Vector2.zero;

                var rules = NewImage("Fine white rules", frame, Load<Sprite>("Textures/GameOver_Frame.png"));
                Stretch(rules.rectTransform);

                controller.titleGroup = NewGroup("Game Over title", frame, 960, 215, 1100, 170);
                var title = NewImage("GAME OVER", controller.titleGroup.transform,
                    Load<Sprite>("Textures/GameOver_Title.png"));
                Stretch(title.rectTransform);
                controller.subtitleGroup = NewGroup("Japanese subtitle", frame, 960, 337, 600, 64);
                var subtitle = NewImage("Japanese subtitle sprite", controller.subtitleGroup.transform,
                    Load<Sprite>("Textures/GameOver_Subtitle.png"));
                Stretch(subtitle.rectTransform);

                // メッシュの座標は中央が原点で、上が +Y。白い輪郭より前の順にして、縁が隠れないようにする。
                var spillRect = NewRect("Animated water, stream and droplets", frame);
                Stretch(spillRect);
                // カップは 1920x1080 の中央。水のメッシュは中央から (-100, 10) のカップ用に作られているので、
                // 絵全体（水・流れ・しずく・波紋）を (+100, -10) ずらす。
                spillRect.anchoredPosition = new Vector2(100, -10);
                controller.spillGraphic = spillRect.gameObject.AddComponent<CupSpillGraphic>();
                controller.spillGraphic.raycastTarget = false;
                controller.spillGraphic.cupCenter = new Vector2(-100, 10);
                controller.spillGraphic.cupScale = 1.666667f;
                controller.spillGraphic.waterColor = new Color32(126, 165, 180, 245);
                controller.spillGraphic.highlightColor = new Color32(185, 209, 218, 153);

                controller.cupPivot = NewRect("Cup rotation pivot", frame);
                PlaceCenter(controller.cupPivot, 960, 540, 240, 300);
                controller.cupOutline = NewImage("Cup white outline", controller.cupPivot,
                    Load<Sprite>("Textures/CupOutline.png"));
                Stretch(controller.cupOutline.rectTransform);

                var buttonsRect = NewRect("Actions", frame);
                Stretch(buttonsRect);
                controller.buttonsGroup = buttonsRect.gameObject.AddComponent<CanvasGroup>();
                controller.retryButton = NewButton("Retry button", buttonsRect, 790, 930, 320, 90,
                    Load<Sprite>("Textures/RetryLabel.png"));
                controller.titleButton = NewButton("Title button", buttonsRect, 1130, 930, 320, 90,
                    Load<Sprite>("Textures/TitleLabel.png"));
                var divider = NewImage("Action divider", buttonsRect, null);
                PlaceCenter(divider.rectTransform, 960, 930, 1.5f, 28);
                divider.color = new Color(1, 1, 1, .35f);

                controller.skipButton = NewButton("Skip animation button", frame, 1710, 90, 180, 58,
                    Load<Sprite>("Textures/SkipLabel.png"));
                // Button.onClick は GameOverSequenceController が結び付けるので、ここで2つ目の永続リスナーを加えない。
                // On Retry / On Title はゲーム側で使う。

                var audioObject = new GameObject("Game Over UI audio");
                audioObject.transform.SetParent(canvasObject.transform, false);
                controller.uiAudioSource = audioObject.AddComponent<AudioSource>();
                controller.uiAudioSource.playOnAwake = false;
                controller.uiAudioSource.loop = false;
                controller.uiAudioSource.spatialBlend = 0;
                controller.uiAudioSource.ignoreListenerPause = true;
                controller.uiAudioSource.volume = .7f;
                controller.revealClip = Load<AudioClip>("Audio/GameOverReveal.wav");
                controller.pourClip = Load<AudioClip>("Audio/WaterPour.wav");
                controller.lastDropsClip = Load<AudioClip>("Audio/LastDrops.wav");
                controller.confirmClip = Load<AudioClip>("Audio/Confirm.wav");
                controller.skipClip = Load<AudioClip>("Audio/Skip.wav");

                // 自動再生のプレビュー（GameOverDemo）は削除済み。ゲームは GameOverPresenter から Show() を呼ぶ。

                var eventSystem = UnityEngine.Object.FindObjectOfType<EventSystem>(true);
                if (eventSystem == null)
                {
                    newEventSystem = new GameObject("CupCaper EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
                    newEventSystem.AddComponent<InputSystemUIInputModule>();
#else
                    newEventSystem.AddComponent<StandaloneInputModule>();
#endif
                    Undo.RegisterCreatedObjectUndo(newEventSystem, UndoName);
                }
                else if (!eventSystem.isActiveAndEnabled)
                {
                    Debug.LogWarning("Cup Caper: an inactive EventSystem already exists. Activate your " +
                        "intended EventSystem for UI interaction. No duplicate was created.", eventSystem);
                }

                Undo.RegisterCreatedObjectUndo(canvasObject, UndoName);
                createdPrefabPath = AssetDatabase.GenerateUniqueAssetPath(Root + "/Prefabs/CupCaperGameOver.prefab");
                var prefab = PrefabUtility.SaveAsPrefabAssetAndConnect(canvasObject, createdPrefabPath,
                    InteractionMode.AutomatedAction);
                if (prefab == null)
                    throw new InvalidOperationException("Unity could not save the Game Over UI prefab.");
                AssetDatabase.SaveAssets();
                EditorSceneManager.MarkSceneDirty(canvasObject.scene);
                Undo.CollapseUndoOperations(undoGroup);
                Selection.activeGameObject = canvasObject;
                EditorGUIUtility.PingObject(prefab);
                Debug.Log("Cup Caper: created " + createdPrefabPath +
                    ". Call Show at the actual failure event and connect On Retry / On Title " +
                    "(Tools > Cup Game > Install Game Over UI In Open Scene does both). " +
                    "The scene has not been saved automatically.", canvasObject);
            }
            catch (Exception exception)
            {
                // 今回の実行で作った物と、重ならない名前のプレハブだけを元に戻す。
                if (canvasObject != null) UnityEngine.Object.DestroyImmediate(canvasObject);
                if (newEventSystem != null) UnityEngine.Object.DestroyImmediate(newEventSystem);
                if (!string.IsNullOrEmpty(createdPrefabPath)) AssetDatabase.DeleteAsset(createdPrefabPath);
                if (undoGroup >= 0) Undo.CollapseUndoOperations(undoGroup);
                Debug.LogException(exception);
                EditorUtility.DisplayDialog("Cup Caper Game Over UI", exception.Message +
                    "\n\nCheck the Console. Copy the complete Assets/Game/UI/CupCaperGameOver folder from the ZIP " +
                    "into this project's Assets folder.", "OK");
            }
        }

        [MenuItem(Menu, true)]
        private static bool CanCreateDemo() { return !EditorApplication.isPlayingOrWillChangePlaymode; }

        private static void ValidateFiles()
        {
            string[] files =
            {
                "Textures/GameOver_Title.png", "Textures/GameOver_Subtitle.png", "Textures/GameOver_Frame.png",
                "Textures/CupOutline.png",
                "Textures/RetryLabel.png", "Textures/TitleLabel.png", "Textures/SkipLabel.png",
                "Audio/GameOverReveal.wav", "Audio/WaterPour.wav", "Audio/LastDrops.wav",
                "Audio/Confirm.wav", "Audio/Skip.wav"
            };
            foreach (string file in files)
                if (!File.Exists(Root + "/" + file))
                    throw new FileNotFoundException("Missing Cup Caper asset: " + Root + "/" + file);
        }

        private static void ImportPackageArtAndAudio()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Root + "/Textures" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) continue;
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = true;
                importer.sRGBTexture = true;
                importer.mipmapEnabled = false;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.maxTextureSize = 2048;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spritePixelsPerUnit = 100;
                importer.SetTextureSettings(settings);
                var platform = importer.GetDefaultPlatformTextureSettings();
                platform.maxTextureSize = 2048;
                platform.format = TextureImporterFormat.RGBA32;
                platform.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SetPlatformTextureSettings(platform);
                importer.SaveAndReimport();
            }
            foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { Root + "/Audio" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) continue;
                var importer = AssetImporter.GetAtPath(path) as AudioImporter;
                if (importer == null) continue;
                var settings = importer.defaultSampleSettings;
                settings.loadType = AudioClipLoadType.DecompressOnLoad;
                settings.compressionFormat = AudioCompressionFormat.PCM;
                settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
                settings.preloadAudioData = true;
                importer.defaultSampleSettings = settings;
                importer.loadInBackground = false;
                importer.forceToMono = false;
                importer.SaveAndReimport();
            }
        }

        private static T Load<T>(string relative) where T : UnityEngine.Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(Root + "/" + relative);
            if (asset == null)
                throw new InvalidOperationException("Could not load " + typeof(T).Name + ": " + Root + "/" + relative);
            return asset;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/');
            if (slash < 0) throw new ArgumentException("Expected an Assets subfolder: " + path);
            string parent = path.Substring(0, slash);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            var rect = (RectTransform)go.transform;
            if (parent != null) rect.SetParent(parent, false);
            rect.localScale = Vector3.one;
            return rect;
        }

        private static Image NewImage(string name, Transform parent, Sprite sprite)
        {
            var image = NewRect(name, parent).gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = Color.white;
            image.raycastTarget = false;
            image.preserveAspect = false;
            return image;
        }

        private static CanvasGroup NewGroup(string name, Transform parent,
            float x, float y, float width, float height)
        {
            var rect = NewRect(name, parent);
            PlaceCenter(rect, x, y, width, height);
            var group = rect.gameObject.AddComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;
            return group;
        }

        private static Button NewButton(string name, Transform parent,
            float x, float y, float width, float height, Sprite label)
        {
            var image = NewImage(name, parent, null);
            PlaceCenter(image.rectTransform, x, y, width, height);
            image.raycastTarget = true;
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            var colors = button.colors;
            colors.normalColor = new Color(1, 1, 1, 0);
            colors.highlightedColor = new Color(1, 1, 1, .07f);
            colors.selectedColor = new Color(1, 1, 1, .10f);
            colors.pressedColor = new Color(1, 1, 1, .16f);
            colors.disabledColor = new Color(1, 1, 1, 0);
            colors.colorMultiplier = 1;
            colors.fadeDuration = .12f;
            button.colors = colors;
            var labelImage = NewImage(name + " label", image.transform, label);
            labelImage.rectTransform.anchorMin = labelImage.rectTransform.anchorMax = new Vector2(.5f, .5f);
            labelImage.rectTransform.pivot = new Vector2(.5f, .5f);
            labelImage.rectTransform.anchoredPosition = Vector2.zero;
            labelImage.rectTransform.sizeDelta = label.rect.size;
            return button;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(.5f, .5f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void PlaceCenter(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }
    }
}
