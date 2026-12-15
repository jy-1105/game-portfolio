// Unity 2022.3 / TextMesh Pro 3.0 / uGUI。レンダーパイプラインには依存しない。
using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace CupCaper.Results.Editor
{
    /// <summary>配線済みで編集できる結果画面を作る。プレイヤー設定やプロジェクト設定は変えない。</summary>
    public static class CupCaperResultUIBuilder
    {
        private const string Root = "Assets/Game/UI/CupCaperResultUI_White";
        private const string Menu = "Tools/Cup Game/Setup/Create Animated Result UI (Demo)";
        private const string UndoName = "Create Cup Caper Result UI";

        [MenuItem(Menu, false, 100)]
        public static void CreateDemo()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Cup Caper: stop Play mode before creating the result UI.");
                return;
            }

            // TMP の必須リソースがないままフォントアセットを作ると、マテリアルが壊れることがある。
            if (Shader.Find("TextMeshPro/Distance Field") == null &&
                Shader.Find("TextMeshPro/Mobile/Distance Field") == null)
            {
                EditorUtility.DisplayDialog("TextMesh Pro resources required",
                    "Open Window > TextMeshPro > Import TMP Essential Resources, import the resources, " +
                    "then run this menu again. No render-pipeline change is required.", "OK");
                return;
            }

            GameObject canvasObject = null;
            GameObject newEventSystem = null;
            string createdPrefabPath = null;
            int undoGroup = -1;
            try
            {
                ValidateSourceFiles();
                ImportPackageArtAndAudio();
                EnsureFolder(Root + "/Generated");
                EnsureFolder(Root + "/Prefabs");

                var numbers = LoadOrCreateFont("Rubik-Bold.ttf", "RubikBold SDF",
                    "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz%:.,+-!? ");
                var japanese = LoadOrCreateFont("MPLUSRounded1c-Medium.ttf", "RoundedMPlusMedium SDF",
                    "0123456789回スキップリザルトお部屋に到着！総合ランク残った水クリアタイムこぼした補充数チャレンジ成功もう一度タイトルへ自己ベスト更新");

                Undo.IncrementCurrentGroup();
                undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName(UndoName);

                canvasObject = NewRect("CupCaper Animated Result UI", null).gameObject;
                var canvas = canvasObject.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 100;
                canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 |
                    AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
                var scaler = canvasObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                // Expand はキャンバスの両軸を基準以上に保つので、中央の 1920x1080 の枠がどの縦横比でも収まる。
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
                scaler.referencePixelsPerUnit = 100;
                canvasObject.AddComponent<GraphicRaycaster>();
                var controller = canvasObject.AddComponent<ResultSequenceController>();

                var dimmer = NewImage("Dimmer (adjust opacity here)", canvasObject.transform, null);
                Stretch(dimmer.rectTransform);
                dimmer.color = new Color(.10f, .08f, .06f, .44f);
                dimmer.raycastTarget = true;

                var frame = NewRect("DesignFrame 1920 x 1080", canvasObject.transform);
                frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(.5f, .5f);
                frame.sizeDelta = new Vector2(1920, 1080);
                frame.anchoredPosition = Vector2.zero;

                controller.withRefillPlate = Load<Sprite>("Textures/Result_WithRefill_JP_Template.png");
                controller.withoutRefillPlate = Load<Sprite>("Textures/Result_WithoutRefill_JP_Template.png");
                controller.staticPlate = NewImage("Static Japanese labels", frame, controller.withRefillPlate);
                Stretch(controller.staticPlate.rectTransform);

                controller.gaugeFill = NewImage("Water gauge fill", frame, Load<Sprite>("Textures/GaugeFill.png"));
                PlaceRect(controller.gaugeFill.rectTransform, 1040, 599, 520, 10);
                controller.gaugeFill.type = Image.Type.Filled;
                controller.gaugeFill.fillMethod = Image.FillMethod.Horizontal;
                controller.gaugeFill.fillOrigin = (int)Image.OriginHorizontal.Left;
                controller.gaugeFill.fillAmount = 0;

                controller.cupFill = NewImage("Cup fill", frame, Load<Sprite>("Textures/CupFill.png"));
                PlaceRect(controller.cupFill.rectTransform, 1404, 419, 112, 146);
                controller.cupFill.type = Image.Type.Filled;
                controller.cupFill.fillMethod = Image.FillMethod.Vertical;
                controller.cupFill.fillOrigin = (int)Image.OriginVertical.Bottom;
                controller.cupFill.fillAmount = 0;

                controller.rankLabel = NewText("Rank", frame, numbers, "A", 605, 476, 430, 320, 228);
                controller.waterDigits = NewText("Water remaining percent", frame, numbers, "0", 1200, 476, 255, 260, 190);
                // 3桁の 100 が、別に置いた % 記号と重ならないようにする。
                controller.waterDigits.enableAutoSizing = true;
                controller.waterDigits.fontSizeMin = 130;
                controller.waterDigits.fontSizeMax = 190;
                // 元のプレビューは2桁の例で x=1340 だった。少し間を空け、100% でもカップに触れないようにする。
                NewText("Percent symbol", frame, numbers, "%", 1356, 518, 90, 105, 68);

                controller.timeValue = NewText("Clear time", frame, numbers, "00:00", 520, 818, 370, 110, 64);
                controller.timeValue.enableAutoSizing = true;
                controller.timeValue.fontSizeMin = 28;
                controller.timeValue.fontSizeMax = 64;
                controller.spilledValue = NewText("Spilled amount", frame, numbers, "0", 929, 818, 158, 110, 64);
                controller.spilledValue.enableAutoSizing = true;
                controller.spilledValue.fontSizeMin = 14;
                controller.spilledValue.fontSizeMax = 64;
                controller.spilledUnit = NewText("Spilled unit", frame, numbers, "%", 1032, 825, 90, 70, 30);
                controller.challengeValue = NewText("Challenge success count", frame, numbers, "0", 1378, 818, 68, 110, 64);
                controller.challengeValue.enableAutoSizing = true;
                controller.challengeValue.fontSizeMin = 14;
                controller.challengeValue.fontSizeMax = 64;
                controller.challengeUnit = NewText("Challenge success unit", frame, japanese, "回", 1428, 826, 75, 70, 32);

                var bestRoot = NewRect("Personal best badge", frame);
                PlaceCenter(bestRoot, 960, 662, 600, 70);
                controller.personalBestBadge = bestRoot.gameObject.AddComponent<CanvasGroup>();
                controller.personalBestBadge.alpha = 0;
                controller.personalBestBadge.interactable = false;
                controller.personalBestBadge.blocksRaycasts = false;
                var bestImage = NewImage("Personal best white label", bestRoot, Load<Sprite>("Textures/PersonalBestLabel.png"));
                Stretch(bestImage.rectTransform);

                controller.retryButton = NewButton("Retry button", frame, 614, 930, 270, 72);
                controller.titleButton = NewButton("Title button", frame, 1030, 930, 300, 72);
                controller.skipButton = NewButton("Skip reveal button", frame, 1590, 54, 218, 62);
                var skipText = NewText("Skip label", controller.skipButton.transform, japanese,
                    "スキップ", 109, 31, 190, 56, 24);
                skipText.color = new Color(1, 1, 1, .72f);
                // ボタンは実行時にコントローラーが結び付ける。ここで永続リスナーも加えると、Retry / Title / Skip が2回呼ばれる。

                var audio = new GameObject("Result UI audio");
                audio.transform.SetParent(canvasObject.transform, false);
                controller.uiAudioSource = audio.AddComponent<AudioSource>();
                controller.uiAudioSource.playOnAwake = false;
                controller.uiAudioSource.loop = false;
                controller.uiAudioSource.spatialBlend = 0;
                controller.uiAudioSource.ignoreListenerPause = true;
                controller.uiAudioSource.volume = .7f;
                controller.countTickClip = Load<AudioClip>("Audio/CountTick.wav");
                controller.gaugeFillClip = Load<AudioClip>("Audio/GaugeFill.wav");
                controller.rankRevealClip = Load<AudioClip>("Audio/RankReveal.wav");
                controller.rankUpClip = Load<AudioClip>("Audio/Result_RankUp.wav");
                controller.personalBestClip = Load<AudioClip>("Audio/PersonalBest.wav");
                controller.confirmClip = Load<AudioClip>("Audio/Confirm.wav");
                controller.skipClip = Load<AudioClip>("Audio/Skip.wav");

                var demo = canvasObject.AddComponent<ResultDemo>();
                demo.controller = controller;
                demo.playOnStart = true;
                demo.showChallengeCount = true;
                demo.previewPersonalBest = false;

                // 既存の入力設定（無効なものも含む）を上書き・重複させない。
                var existingEventSystem = UnityEngine.Object.FindObjectOfType<EventSystem>(true);
                if (existingEventSystem == null)
                {
                    newEventSystem = new GameObject("CupCaper EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
                    newEventSystem.AddComponent<InputSystemUIInputModule>();
#else
                    newEventSystem.AddComponent<StandaloneInputModule>();
#endif
                    Undo.RegisterCreatedObjectUndo(newEventSystem, UndoName);
                }
                else if (!existingEventSystem.isActiveAndEnabled)
                {
                    Debug.LogWarning("Cup Caper: an inactive EventSystem already exists. Activate your intended " +
                        "EventSystem for UI interaction; the builder did not create a duplicate.", existingEventSystem);
                }

                Undo.RegisterCreatedObjectUndo(canvasObject, UndoName);
                createdPrefabPath = AssetDatabase.GenerateUniqueAssetPath(Root + "/Prefabs/CupCaperAnimatedResults.prefab");
                var prefab = PrefabUtility.SaveAsPrefabAssetAndConnect(canvasObject, createdPrefabPath,
                    InteractionMode.AutomatedAction);
                if (prefab == null)
                    throw new InvalidOperationException("Unity could not save the result UI prefab.");

                AssetDatabase.SaveAssets();
                EditorSceneManager.MarkSceneDirty(canvasObject.scene);
                Undo.CollapseUndoOperations(undoGroup);
                Selection.activeGameObject = canvasObject;
                EditorGUIUtility.PingObject(prefab);
                Debug.Log("Cup Caper: result UI created at " + createdPrefabPath +
                    ". Press Play for a preview. ResultDemo uses sample values and never writes personal records. " +
                    "Before game integration, disable/remove ResultDemo and connect the controller's On Retry / " +
                    "On Title events. The current scene has not been saved automatically.", canvasObject);
            }
            catch (Exception exception)
            {
                // 今回作ったオブジェクトと重ならない名前のプレハブだけを消す。作成済みのフォントは再利用でき、既存のアセットは消さない。
                if (canvasObject != null) UnityEngine.Object.DestroyImmediate(canvasObject);
                if (newEventSystem != null) UnityEngine.Object.DestroyImmediate(newEventSystem);
                if (!string.IsNullOrEmpty(createdPrefabPath)) AssetDatabase.DeleteAsset(createdPrefabPath);
                if (undoGroup >= 0) Undo.CollapseUndoOperations(undoGroup);
                Debug.LogException(exception);
                EditorUtility.DisplayDialog("Cup Caper result UI", exception.Message +
                    "\n\nCheck the Console for details. Copy the complete Assets/Game/UI/CupCaperResultUI_White " +
                    "folder from the ZIP into this project's Assets folder.", "OK");
            }
        }

        [MenuItem(Menu, true)]
        private static bool CanCreateDemo() { return !EditorApplication.isPlayingOrWillChangePlaymode; }

        private static void ValidateSourceFiles()
        {
            string[] required =
            {
                "Fonts/Rubik-Bold.ttf", "Fonts/MPLUSRounded1c-Medium.ttf",
                "Textures/Result_WithRefill_JP_Template.png", "Textures/Result_WithoutRefill_JP_Template.png",
                "Textures/GaugeFill.png", "Textures/CupFill.png", "Textures/PersonalBestLabel.png",
                "Audio/CountTick.wav", "Audio/GaugeFill.wav", "Audio/RankReveal.wav",
                "Audio/PersonalBest.wav", "Audio/Confirm.wav", "Audio/Skip.wav", "Audio/Result_RankUp.wav"
            };
            foreach (string relative in required)
                if (!File.Exists(Root + "/" + relative))
                    throw new FileNotFoundException("Missing Cup Caper asset: " + Root + "/" + relative);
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

        private static TMP_FontAsset LoadOrCreateFont(string fileName, string assetName, string characters)
        {
            string path = Root + "/Generated/" + assetName + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            if (existing != null) return existing;

            var source = Load<Font>("Fonts/" + fileName);
            var font = TMP_FontAsset.CreateFontAsset(source, 90, 9, GlyphRenderMode.SDFAA,
                1024, 1024, AtlasPopulationMode.Dynamic, true);
            if (font == null || font.material == null)
                throw new InvalidOperationException("Could not create TMP font for " + fileName +
                    ". Import TMP Essential Resources and retry.");
            font.name = assetName;
            font.material.name = assetName + " Material";
            if (!font.TryAddCharacters(characters, out string missing))
                Debug.LogWarning("Cup Caper: the font did not provide these characters: " + missing);
            AssetDatabase.CreateAsset(font, path);
            if (!AssetDatabase.Contains(font.material)) AssetDatabase.AddObjectToAsset(font.material, font);
            for (int i = 0; i < font.atlasTextures.Length; i++)
            {
                var atlas = font.atlasTextures[i];
                if (atlas == null) continue;
                atlas.name = assetName + " Atlas " + i;
                if (!AssetDatabase.Contains(atlas)) AssetDatabase.AddObjectToAsset(atlas, font);
            }
            EditorUtility.SetDirty(font);
            AssetDatabase.SaveAssets();
            return font;
        }

        private static T Load<T>(string relative) where T : UnityEngine.Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(Root + "/" + relative);
            if (asset == null) throw new InvalidOperationException("Could not load " + typeof(T).Name +
                ": " + Root + "/" + relative);
            return asset;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/');
            if (slash < 0) throw new ArgumentException("Expected a folder within Assets: " + path);
            string parent = path.Substring(0, slash);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;  // Unity 標準の UI レイヤー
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

        private static TextMeshProUGUI NewText(string name, Transform parent, TMP_FontAsset font,
            string value, float x, float y, float width, float height, float size)
        {
            var rect = NewRect(name, parent);
            PlaceCenter(rect, x, y, width, height);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = size;
            text.enableAutoSizing = false;
            text.fontStyle = FontStyles.Normal;
            text.color = Color.white;
            text.text = value;
            text.alignment = TextAlignmentOptions.MidlineGeoAligned;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
            text.richText = false;
            text.raycastTarget = false;
            text.margin = Vector4.zero;
            return text;
        }

        private static Button NewButton(string name, Transform parent, float x, float y, float width, float height)
        {
            var image = NewImage(name, parent, null);
            PlaceRect(image.rectTransform, x, y, width, height);
            image.raycastTarget = true;
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            var colors = button.colors;
            colors.normalColor = new Color(1, 1, 1, 0);
            colors.highlightedColor = new Color(1, 1, 1, .07f);
            colors.selectedColor = new Color(1, 1, 1, .1f);
            colors.pressedColor = new Color(1, 1, 1, .16f);
            colors.disabledColor = new Color(1, 1, 1, 0);
            colors.colorMultiplier = 1;
            colors.fadeDuration = .12f;
            button.colors = colors;
            return button;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(.5f, .5f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void PlaceRect(RectTransform rect, float x, float y, float width, float height)
        {
            PlaceCenter(rect, x + width * .5f, y + height * .5f, width, height);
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
