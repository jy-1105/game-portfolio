#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace CupCaper.LoadingUI.Editor
{
    /// <summary>独立して編集できる読み込み画面を作る。ステージの読み込み処理や既存のメニューは変えない。</summary>
    public sealed class CupLoadingUIBuilder : EditorWindow
    {
        const string Root = "Assets/Game/UI/CupCaperLoadingUI";
        public const string PrefabPath = Root + "/Generated/CupLoadingUI.prefab";
        TMP_Text existingJapaneseText;
        TMP_FontAsset japaneseFont;
        bool insertInCurrentScene = true;

        [MenuItem("Tools/Cup Game/Setup/Loading UI Builder")]
        static void Open() { GetWindow<CupLoadingUIBuilder>("Cup Loading UI"); }

        void OnEnable()
        {
            if (!japaneseFont)
                japaneseFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                    "Assets/Game/UI/CupCaperResultUI_White/Generated/RoundedMPlusMedium SDF.asset");
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("こぼさない一歩 · Loading UI", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Assign an existing Japanese TMP text from Result/GameOver/Menu to reuse its font, shared material and style. " +
                "The generated view starts hidden. Connect it to the existing stage-loading owner; this tool does not create a loader or an EventSystem.",
                MessageType.Info);
            existingJapaneseText = (TMP_Text)EditorGUILayout.ObjectField(
                "Existing Japanese TMP text", existingJapaneseText, typeof(TMP_Text), true);
            if (existingJapaneseText) japaneseFont = existingJapaneseText.font;
            using (new EditorGUI.DisabledScope(existingJapaneseText))
                japaneseFont = (TMP_FontAsset)EditorGUILayout.ObjectField(
                    "Existing Japanese TMP font", japaneseFont, typeof(TMP_FontAsset), false);
            insertInCurrentScene = EditorGUILayout.Toggle("Insert in current scene", insertInCurrentScene);
            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(!japaneseFont))
                if (GUILayout.Button("Create editable loading prefab", GUILayout.Height(38)))
                {
                    try { Build(); }
                    catch (Exception exception)
                    {
                        Debug.LogException(exception);
                        EditorUtility.DisplayDialog("Cup Loading UI", exception.Message, "OK");
                    }
                }
        }

        /// <summary>
        /// スクリプトからの作成。ボタンと同じ処理で、既存の TMP テキストのフォントと共有マテリアルを使う。
        /// 再実行すると同じプレハブを上書きする（GUID は保たれる）。
        /// </summary>
        public static GameObject BuildPrefab(TMP_Text existingText, bool insertInScene)
        {
            CupLoadingUIBuilder builder = CreateInstance<CupLoadingUIBuilder>();
            try
            {
                builder.existingJapaneseText = existingText;
                builder.japaneseFont = existingText ? existingText.font : null;
                builder.insertInCurrentScene = insertInScene;
                return builder.Build();
            }
            finally { DestroyImmediate(builder); }
        }

        GameObject Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play Mode before generating the loading view.");
            if (existingJapaneseText) japaneseFont = existingJapaneseText.font;
            if (!japaneseFont)
                throw new InvalidOperationException("Assign an existing Japanese TMP font or text first.");

            Texture2D background = LoadBackground();
            Sprite cupMask = LoadSprite("Loading_CupMask.png");
            Sprite cupOutline = LoadSprite("Loading_CupOutline.png");
            Sprite whitePixel = LoadSprite("Loading_White.png");
            if (!background || !cupMask || !cupOutline || !whitePixel)
                throw new FileNotFoundException("Import Loading_Background.png, Loading_CupMask.png, Loading_CupOutline.png and Loading_White.png in Art before generating the view.");
            if (!AssetDatabase.IsValidFolder(Root + "/Generated"))
                AssetDatabase.CreateFolder(Root, "Generated");

            GameObject root = new GameObject("CupLoadingUI", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
            try
            {
                Canvas canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32000;
                CanvasScaler scaler = root.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

                CupLoadingOverlay view = root.AddComponent<CupLoadingOverlay>();
                view.group = root.GetComponent<CanvasGroup>();
                view.group.alpha = 0f;
                view.group.interactable = false;
                view.group.blocksRaycasts = false;
                view.persistAcrossScenes = true;

                Image opaqueBase = Full<Image>(root.transform, "Opaque base");
                opaqueBase.color = new Color32(12, 18, 24, 255);
                opaqueBase.raycastTarget = false;
                RawImage backgroundImage = Full<RawImage>(root.transform, "Loading background");
                backgroundImage.texture = background;
                backgroundImage.color = Color.white;
                backgroundImage.raycastTarget = false;
                AspectRatioFitter fitter = backgroundImage.gameObject.AddComponent<AspectRatioFitter>();
                fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                fitter.aspectRatio = (float)background.width / background.height;
                Image dim = Full<Image>(root.transform, "Loading dim and pointer blocker");
                dim.color = new Color(12f / 255f, 18f / 255f, 24f / 255f, .90f);
                dim.raycastTarget = true;

                RectTransform design = CenterFrame(root.transform);
                Label(design, "Game title", "こぼさない一歩", 100, 70, 850, 64, 42, Color.white);
                Label(design, "Section label", "ステージを準備しています", 104, 142, 900, 34, 20,
                    new Color(1, 1, 1, .55f));
                // プレビュー用の値。TryShow が選んだステージ名に置き換える。
                view.stageLabel = Label(design, "Selected stage", "病院", 1420, 86, 400, 48, 26,
                    new Color(1, 1, 1, .85f), TextAlignmentOptions.Right);
                Image divider = Panel(design, "Header divider", 100, 190, 1720, 1,
                    new Color(1, 1, 1, .12f));
                divider.raycastTarget = false;

                // 編集できる uGUI の形。独自のグラフィックが曲がった流れ・しずく・波紋を描く。
                RectTransform streamRect = Rect(design, "Pouring water stream", 0, 0, 1920, 1080);
                CupPourStreamGraphic stream = streamRect.gameObject.AddComponent<CupPourStreamGraphic>();
                stream.startPoint = new Vector2(731, 411);
                stream.firstControlPoint = new Vector2(743, 470);
                stream.secondControlPoint = new Vector2(720, 558);
                stream.endPoint = new Vector2(720, 660);
                stream.color = new Color32(134, 183, 198, 255);
                stream.raycastTarget = false;
                view.pourStream = stream;

                RectTransform cup = Rect(design, "Loading cup", 532, 346, 176, 208);
                // 指定した左上の範囲を保ったまま、中心で回す。
                cup.pivot = new Vector2(.5f, .5f);
                cup.anchoredPosition = new Vector2(620, -450);
                cup.localRotation = Quaternion.Euler(0, 0, -32f);
                view.cupRoot = cup;
                Image maskImage = Full<Image>(cup, "Cup water mask");
                maskImage.sprite = cupMask;
                maskImage.color = Color.white;
                maskImage.raycastTarget = false;
                Mask mask = maskImage.gameObject.AddComponent<Mask>();
                mask.showMaskGraphic = false;
                RectTransform water = Rect(maskImage.transform, "Water", 0, 0, 320, 320);
                water.anchorMin = water.anchorMax = new Vector2(.5f, .5f);
                water.pivot = new Vector2(.5f, 1f);
                // 傾いたカップの中でも水面を水平に保ち、内側のマスクで切り抜く。
                water.localRotation = Quaternion.Inverse(cup.localRotation);
                water.anchoredPosition = water.localRotation * new Vector3(0f, 40f, 0f);
                Image waterImage = water.gameObject.AddComponent<Image>();
                waterImage.color = new Color32(134, 183, 198, 255);
                waterImage.raycastTarget = false;
                view.waterRect = water;
                Image outlineImage = Full<Image>(cup, "Cup outline");
                outlineImage.sprite = cupOutline;
                outlineImage.color = Color.white;
                outlineImage.raycastTarget = false;

                view.statusLabel = Label(design, "Loading status", "読み込み中…", 700, 544, 520, 64,
                    36, Color.white, TextAlignmentOptions.Center);
                Image track = Panel(design, "Progress track", 700, 660, 520, 16,
                    new Color(1, 1, 1, .15f));
                view.progressTrack = track.gameObject;
                Image fill = Panel(track.transform, "Measured progress fill", 0, 0, 520, 16,
                    new Color32(134, 183, 198, 255));
                // Filled の Image にはスプライトが必要。ないと fillAmount に関係なく四角全体を描く。
                fill.sprite = whitePixel;
                fill.type = Image.Type.Filled;
                fill.fillMethod = Image.FillMethod.Horizontal;
                fill.fillOrigin = 0;
                fill.fillAmount = 0f;
                fill.gameObject.SetActive(false);
                view.progressFill = fill;
                Image pulse = Panel(track.transform, "Indeterminate pulse", 0, 0, 110, 16,
                    new Color32(134, 183, 198, 255));
                RectTransform pulseRect = pulse.rectTransform;
                pulseRect.anchorMin = pulseRect.anchorMax = new Vector2(0f, .5f);
                pulseRect.pivot = new Vector2(0f, .5f);
                pulseRect.anchoredPosition = Vector2.zero;
                view.indeterminatePulse = pulseRect;
                view.progressLabel = Label(design, "Measured progress text", "", 700, 704, 520, 40,
                    22, new Color(1, 1, 1, .70f), TextAlignmentOptions.Center);
                view.hintLabel = Label(design, "Loading hint", "ひと息ついて、次の一歩へ。", 400, 900,
                    1120, 48, 24, new Color(1, 1, 1, .80f), TextAlignmentOptions.Center);
                Label(design, "Footer", "次のステージを準備しています。", 640, 962, 640, 32, 18,
                    new Color(1, 1, 1, .50f), TextAlignmentOptions.Center);

                CheckFontCoverage(root);
                // プレハブは1つだけ。同じパスに保存して GUID と参照を保つ。
                string path = PrefabPath;
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                if (!prefab) throw new InvalidOperationException("Unity could not save the loading prefab.");
                if (insertInCurrentScene && UnityEngine.Object.FindObjectOfType<CupLoadingOverlay>(true))
                    Debug.Log("A CupLoadingOverlay already exists in the open scene; no second instance was inserted.");
                else if (insertInCurrentScene)
                {
                    GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                    Undo.RegisterCreatedObjectUndo(instance, "Insert Cup Loading UI");
                    Selection.activeGameObject = instance;
                }
                else Selection.activeObject = prefab;
                Debug.Log("Created " + path + ". The view starts hidden and must be connected to the existing stage-loading owner. No existing scene/menu was replaced and no EventSystem was added.");
                return prefab;
            }
            finally { DestroyImmediate(root); }
        }

        TMP_Text Label(Transform parent, string objectName, string text, float x, float y, float width,
            float height, float size, Color color, TextAlignmentOptions alignment = TextAlignmentOptions.Left)
        {
            RectTransform rect = Rect(parent, objectName, x, y, width, height);
            TextMeshProUGUI label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = japaneseFont;
            if (existingJapaneseText && existingJapaneseText.fontSharedMaterial)
                label.fontSharedMaterial = existingJapaneseText.fontSharedMaterial;
            label.fontStyle = existingJapaneseText ? existingJapaneseText.fontStyle : FontStyles.Normal;
            label.text = text;
            label.fontSize = size;
            label.color = color;
            label.alignment = alignment;
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.raycastTarget = false;
            return label;
        }

        static Image Panel(Transform parent, string name, float x, float y, float width, float height, Color color)
        {
            Image image = Rect(parent, name, x, y, width, height).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        static RectTransform Rect(Transform parent, string name, float x, float y, float width, float height)
        {
            RectTransform rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        static T Full<T>(Transform parent, string name) where T : Component
        {
            RectTransform rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect.gameObject.AddComponent<T>();
        }

        static RectTransform CenterFrame(Transform parent)
        {
            RectTransform frame = new GameObject("Design Frame", typeof(RectTransform)).GetComponent<RectTransform>();
            frame.SetParent(parent, false);
            frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(.5f, .5f);
            frame.anchoredPosition = Vector2.zero;
            frame.sizeDelta = new Vector2(1920, 1080);
            return frame;
        }

        Texture2D LoadBackground()
        {
            // Linear のプロジェクトでは UI もリニア空間で合成されるので、0.90 の暗幕でも sRGB のプレビューより写真が透けて見える。
            // Loading_Background_LinearDim はその分を補正した同じ写真で、#0C1218 / 0.90 の暗幕の下で
            // プレビュー（Source/build_preview.py）と画素単位で一致する。
            string path = Root + (PlayerSettings.colorSpace == ColorSpace.Linear
                ? "/Art/Loading_Background_LinearDim.png" : "/Art/Loading_Background.png");
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (!importer) return null;
            importer.textureType = TextureImporterType.Default;
            ConfigureTexture(importer);
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        Sprite LoadSprite(string name)
        {
            string path = Root + "/Art/" + name;
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (!importer) return null;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.spriteBorder = Vector4.zero;
            ConfigureTexture(importer);
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        static void ConfigureTexture(TextureImporter importer)
        {
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.mipmapEnabled = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            // 元の大きさを保つための上限で、小さい画像を拡大はしない。
            importer.maxTextureSize = 8192;
        }

        void CheckFontCoverage(GameObject root)
        {
            var missing = new HashSet<char>();
            foreach (TMP_Text label in root.GetComponentsInChildren<TMP_Text>(true))
                foreach (char character in label.text)
                    if (!char.IsWhiteSpace(character) && label.font && !label.font.HasCharacter(character))
                        missing.Add(character);
            foreach (char character in "読み込みに失敗しました準備しています…準備ができました0123456789%")
                if (!char.IsWhiteSpace(character) && !japaneseFont.HasCharacter(character)) missing.Add(character);
            if (missing.Count > 0)
                Debug.LogWarning("Loading UI characters not currently cached in the selected font: " +
                    new string(new List<char>(missing).ToArray()) +
                    ". Check the existing dynamic font/fallback setup. No font or shared material was regenerated.");
        }
    }
}
#endif
