#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace CupCaper.MenuUI.Editor
{
    /// <summary>独立して編集できるプレハブを作る。既存のメニューやシーンは置き換えない。</summary>
    public sealed class CupMenuBuilder : EditorWindow
    {
        const string Root = "Assets/Game/UI/CupCaperMenuUI";
        TMP_FontAsset font, numberFont;
        TMP_Text resultJapaneseText, resultNumberText;
        bool insertInScene = true;
        Sprite rounded, circle, outline;
        readonly Color white = Color.white, panelWhite = new Color(1f, 1f, 1f, .06f);
        readonly Color activeWhite = new Color(1f, 1f, 1f, .20f), idleWhite = new Color(1f, 1f, 1f, .10f);
        readonly Color muted = new Color(1f, 1f, 1f, .80f), pale = new Color(1f, 1f, 1f, .08f);
        readonly Color line = new Color(1f, 1f, 1f, .25f);
        Texture2D menuBackground;

        /// <summary>現在のシーンに作成し、追加したインスタンスを返す。</summary>
        public static GameObject BuildInScene(TMP_Text japaneseText, TMP_Text numberText)
        {
            CupMenuBuilder builder = CreateInstance<CupMenuBuilder>();
            try
            {
                builder.resultJapaneseText = japaneseText;
                builder.resultNumberText = numberText;
                builder.insertInScene = true;
                builder.Build();
                return Selection.activeGameObject;
            }
            finally { DestroyImmediate(builder); }
        }

        [MenuItem("Tools/Cup Game/Setup/Menu UI Builder")]
        static void Open() { GetWindow<CupMenuBuilder>("Cup Menu UI"); }
        void OnEnable()
        {
            // 結果画面のビルダーが作るフォントのパスをそのまま使う。
            if (!font) font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Game/UI/CupCaperResultUI_White/Generated/RoundedMPlusMedium SDF.asset");
            if (!numberFont) numberFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Game/UI/CupCaperResultUI_White/Generated/RubikBold SDF.asset");
        }
        void OnGUI()
        {
            EditorGUILayout.LabelField("こぼさない一歩 · Menu UI", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("White translucent menu. Prefer existing Result/GameOver TMP text references: their font, shared material and style are reused exactly. Known Result font assets are located automatically when present. No fonts or materials are duplicated.", MessageType.Info);
            resultJapaneseText = (TMP_Text)EditorGUILayout.ObjectField("Result Japanese text", resultJapaneseText, typeof(TMP_Text), true);
            resultNumberText = (TMP_Text)EditorGUILayout.ObjectField("Result number text", resultNumberText, typeof(TMP_Text), true);
            if (resultJapaneseText) font = resultJapaneseText.font;
            if (resultNumberText) numberFont = resultNumberText.font;
            using (new EditorGUI.DisabledScope(resultJapaneseText))
                font = (TMP_FontAsset)EditorGUILayout.ObjectField("Existing Japanese TMP font", font, typeof(TMP_FontAsset), false);
            using (new EditorGUI.DisabledScope(resultNumberText))
                numberFont = (TMP_FontAsset)EditorGUILayout.ObjectField("Existing number TMP font", numberFont, typeof(TMP_FontAsset), false);
            insertInScene = EditorGUILayout.Toggle("Insert in current scene", insertInScene);
            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(!font || !numberFont))
                if (GUILayout.Button("Create editable menu prefab", GUILayout.Height(38)))
                {
                    try { Build(); }
                    catch (Exception exception) { Debug.LogException(exception); EditorUtility.DisplayDialog("Menu UI", exception.Message, "OK"); }
                }
        }
        void Build()
        {
            if (resultJapaneseText) font = resultJapaneseText.font;
            if (resultNumberText) numberFont = resultNumberText.font;
            if (!font || !numberFont) throw new InvalidOperationException("Assign the existing Japanese and number TMP fonts from Result/GameOver first.");
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play Mode before building the menu prefab.");
            Texture2D background = LoadMenuBackground();
            if (!background) throw new FileNotFoundException("Import Art/Menu_Background.png before building the UI.");
            menuBackground = background;
            Texture2D menuShade = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "/Art/UI_MenuShade.png");
            if (!menuShade) throw new FileNotFoundException("Import Art/UI_MenuShade.png before building the UI.");
            rounded = LoadSprite("UI_Rounded.png", true); circle = LoadSprite("UI_Circle.png", false); outline = LoadSprite("UI_RoundedOutline.png", true);
            if (!rounded || !circle || !outline) throw new FileNotFoundException("Import UI_Rounded.png, UI_Circle.png and UI_RoundedOutline.png before building the UI.");
            string[] directories = { Root + "/Generated" };
            foreach (string path in directories) if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(Root, "Generated");

            GameObject go = new GameObject("CupMenuUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            try
            {
                Canvas canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 50;
                CanvasScaler scaler = go.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080); scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
                RawImage bg = Full<RawImage>(go.transform, "Menu background"); bg.texture = background; bg.raycastTarget = false;
                AspectRatioFitter backgroundAspect = bg.gameObject.AddComponent<AspectRatioFitter>();
                backgroundAspect.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                backgroundAspect.aspectRatio = (float)background.width / background.height;
                RawImage mainShade = Full<RawImage>(go.transform, "Left menu contrast shade");
                mainShade.texture = menuShade; mainShade.color = Color.white; mainShade.raycastTarget = false;
                CupMenuController controller = go.AddComponent<CupMenuController>();
                controller.settings = go.AddComponent<MenuSettingsService>();
                controller.selectedColor = activeWhite; controller.idleColor = idleWhite;
                controller.mainGroup = Frame(go.transform, "Main menu");
                controller.settingsGroup = Frame(go.transform, "Settings");
                controller.modalGroup = Frame(go.transform, "Confirm modal");
                controller.stageGroup = Frame(go.transform, "Stage select");
                Main(controller); Settings(controller); ModalView(controller); StageView(controller);
                CheckFontCoverage(go);
                controller.settingsGroup.gameObject.SetActive(false); controller.modalGroup.gameObject.SetActive(false); controller.stageGroup.gameObject.SetActive(false);

                string path = AssetDatabase.GenerateUniqueAssetPath(Root + "/Generated/CupMenuUI.prefab");
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
                if (!prefab) throw new InvalidOperationException("Unity could not save the menu prefab.");
                if (insertInScene)
                {
                    GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                    Undo.RegisterCreatedObjectUndo(instance, "Insert Cup Menu UI");
                    EnsureEventSystem(); Selection.activeGameObject = instance;
                    // カップ操作のメニュー：W/A/S/D でフォーカス、振って決定。
                    global::CupGestureMenuInstaller.InstallTitle(instance.scene);
                }
                else Selection.activeObject = prefab;
                Debug.Log("Created " + path + ". Connect AudioMixer, existing start flow and CupDeviceSource. No scene was replaced.");
            }
            finally { DestroyImmediate(go); }
        }

        void Main(CupMenuController c)
        {
            Transform p = c.mainGroup.transform.Find("Design Frame");
            Label(p, "こぼさない一歩", 140, 218, 820, 118, 76, white, FontStyles.Bold, titleWeight: true);
            c.startButton = MainTextButton(p, "スタート", 145, 488);
            c.settingsButton = MainTextButton(p, "設定", 145, 596);
            c.quitButton = MainTextButton(p, "終了", 145, 704);
            c.mainDeviceStatus = Label(p, "カップ · 未接続", 167, 918, 400, 36, 22, muted);
        }
        Button MainTextButton(Transform parent, string text, float x, float y)
        {
            RectTransform root = Rect(parent, text, x, y, 520, 88);
            Image hitArea = root.gameObject.AddComponent<Image>();
            hitArea.color = Color.clear; hitArea.raycastTarget = true;
            Button button = root.gameObject.AddComponent<Button>();
            button.targetGraphic = hitArea; button.transition = Selectable.Transition.None; button.navigation = AutoNavigation();
            TMP_Text label = Label(root, text, 20, 0, 480, 88, 32, muted, FontStyles.Normal, TextAlignmentOptions.Center);
            GameObject left = MainFocusChevron(root, "Left focus marker", 130, true);
            GameObject right = MainFocusChevron(root, "Right focus marker", 390, false);
            MainMenuTextFeedback feedback = root.gameObject.AddComponent<MainMenuTextFeedback>();
            feedback.label = label; feedback.leftMarker = left; feedback.rightMarker = right;
            left.SetActive(false); right.SetActive(false);
            return button;
        }
        GameObject MainFocusChevron(Transform parent, string name, float centerX, bool pointsRight)
        {
            RectTransform marker = Rect(parent, name, centerX - 6, 38, 12, 12);
            for (int i = 0; i < 2; i++)
            {
                Image stroke = Panel(marker, "Stroke " + i, 0, 0, 10, 2, white, false);
                RectTransform r = stroke.rectTransform; r.pivot = new Vector2(.5f, .5f);
                r.anchoredPosition = new Vector2(6, i == 0 ? -3 : -9);
                float angle = i == 0 ? -36.87f : 36.87f;
                r.localRotation = Quaternion.Euler(0, 0, pointsRight ? angle : -angle);
            }
            return marker.gameObject;
        }
        void Settings(CupMenuController c)
        {
            Transform p = c.settingsGroup.transform.Find("Design Frame");
            Image backdrop = Full<Image>(c.settingsGroup.transform, "Backdrop dim");
            backdrop.color = new Color(.03f, .03f, .03f, .34f); backdrop.raycastTarget = true; backdrop.transform.SetAsFirstSibling();
            // 結果画面・ゲームオーバー画面と同じぼかしを、メニューの絵にかける。
            RawImage blurred = Full<RawImage>(c.settingsGroup.transform, "Background blur");
            blurred.raycastTarget = false; blurred.transform.SetAsFirstSibling();
            AspectRatioFitter blurAspect = blurred.gameObject.AddComponent<AspectRatioFitter>();
            blurAspect.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            blurAspect.aspectRatio = (float)menuBackground.width / menuBackground.height;
            ResultBackgroundBlur blur = blurred.gameObject.AddComponent<ResultBackgroundBlur>();
            blur.stillSource = menuBackground;
            blur.blurShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Scripts/Shaders/ResultBackgroundBlur.shader");
            c.settingsContentGroup = p.gameObject.AddComponent<CanvasGroup>();
            Image settingsPanel = Panel(p, "Settings panel", 240, 112, 1440, 888, panelWhite, true);
            settingsPanel.pixelsPerUnitMultiplier = 1.5f;
            settingsPanel.transform.Find("White outline").GetComponent<Image>().pixelsPerUnitMultiplier = 1.5f;
            Label(p, "設定", 304, 158, 460, 76, 52, white, FontStyles.Bold);
            c.tabButtons = new Button[4]; c.tabPages = new GameObject[4]; c.tabUnderlines = new GameObject[4];
            string[] tabs = { "サウンド", "画面", "デバイス", "操作" };
            for (int i = 0; i < 4; i++)
            {
                c.tabButtons[i] = Button(p, tabs[i], 304 + i * 328, 248, 308, 60, false, 25);
                c.tabUnderlines[i] = Panel(c.tabButtons[i].transform, "Selected underline", 18, 56, 272, 3, white, false).gameObject;
                c.tabPages[i] = Rect(p, "Page " + tabs[i], 0, 0, 1920, 1080).gameObject;
            }
            Panel(p, "Header divider", 304, 332, 1312, 2, line, false);
            SoundPage(c, c.tabPages[0].transform); ScreenPage(c, c.tabPages[1].transform);
            DevicePage(c, c.tabPages[2].transform); ControlsPage(c, c.tabPages[3].transform);
            Panel(p, "Footer divider", 304, 866, 1312, 2, line, false);
            c.backButton = Button(p, "戻る", 304, 906, 200, 54, false, 23);
            c.resetButton = Button(p, "初期化", 1416, 906, 200, 54, false, 22);
        }
        void SoundPage(CupMenuController c, Transform p)
        {
            c.masterSlider = VolumeRow(p, "全体", 414, .8f, out c.masterValue);
            c.bgmSlider = VolumeRow(p, "BGM", 534, .6f, out c.bgmValue);
            c.sfxSlider = VolumeRow(p, "効果音", 654, .8f, out c.sfxValue);
            c.previewButton = Button(p, "試聴", 1380, 772, 200, 56, true, 24);
        }
        Slider VolumeRow(Transform p, string title, float y, float value, out TMP_Text valueLabel)
        {
            Label(p, title, 340, y, 280, 48, 28, white);
            valueLabel = Label(p, Mathf.RoundToInt(value * 100) + "%", 1420, y, 160, 48, 28, white, FontStyles.Normal, TextAlignmentOptions.Right, useNumberFont: true);
            RectTransform root = Rect(p, title + " Slider", 680, y + 3, 680, 38);
            Slider slider = root.gameObject.AddComponent<Slider>(); slider.minValue = 0; slider.maxValue = 1; slider.wholeNumbers = false;
            Image track = Panel(root, "Track", 0, 13, 680, 12, line, true); track.raycastTarget = true;
            RectTransform fillArea = Rect(root, "Fill Area", 0, 13, 680, 12);
            Image fill = Full<Image>(fillArea, "Fill"); fill.sprite = rounded; fill.type = Image.Type.Sliced; fill.color = white; fill.raycastTarget = false;
            RectTransform handleArea = Rect(root, "Handle Area", 0, 0, 680, 38);
            RectTransform handle = Rect(handleArea, "Handle", 0, 0, 34, 34); handle.pivot = new Vector2(.5f, .5f);
            handle.anchorMin = handle.anchorMax = new Vector2(0f, .5f); handle.anchoredPosition = Vector2.zero;
            Image thumb = handle.gameObject.AddComponent<Image>(); thumb.sprite = circle; thumb.color = white;
            slider.fillRect = fill.rectTransform; slider.handleRect = handle; slider.targetGraphic = thumb;
            slider.direction = Slider.Direction.LeftToRight; slider.value = value; slider.navigation = AutoNavigation();
            ColorBlock colors = slider.colors; colors.normalColor = Color.white; colors.highlightedColor = Color.white; colors.selectedColor = Color.white; colors.pressedColor = new Color(1f, 1f, 1f, .7f); slider.colors = colors;
            Panel(p, title + " row divider", 340, y + 80, 1240, 2, new Color(1f, 1f, 1f, .20f), false);
            return slider;
        }
        void ScreenPage(CupMenuController c, Transform p)
        {
            Label(p, "画面モード", 340, 414, 280, 48, 28, white);
            c.windowButton = Button(p, "ウィンドウ", 680, 404, 430, 78, false, 28);
            c.fullscreenButton = Button(p, "フルスクリーン", 1130, 404, 450, 78, true, 28);
            c.screenModeText = Label(p, "現在：フルスクリーン", 680, 562, 900, 48, 27, white, FontStyles.Bold);
            Label(p, "15秒で元に戻ります", 680, 628, 900, 48, 24, muted);
        }
        void DevicePage(CupMenuController c, Transform p)
        {
            Label(p, "カップ", 340, 414, 280, 48, 28, white);
            Panel(p, "Connection chip", 680, 410, 240, 54, pale, true);
            c.deviceStatus = Label(p, "未接続", 704, 417, 190, 40, 25, white, FontStyles.Bold);
            Label(p, "水平補正", 340, 554, 280, 48, 28, white);
            c.calibrationMessage = Label(p, "カップを接続してください。", 680, 554, 500, 48, 22, muted);
            c.calibrationMessage.enableWordWrapping = false;
            Panel(p, "Calibration progress track", 680, 630, 500, 12, line, true);
            c.calibrationProgress = Panel(p, "Calibration progress fill", 680, 630, 500, 12, white, false);
            c.calibrationProgress.sprite = rounded;
            c.calibrationProgress.type = Image.Type.Filled; c.calibrationProgress.fillMethod = Image.FillMethod.Horizontal; c.calibrationProgress.fillOrigin = 0; c.calibrationProgress.fillAmount = 0;
            c.calibrateButton = Button(p, "水平補正", 680, 704, 300, 64, true, 25);
            c.calibrationButtonLabel = c.calibrateButton.GetComponentInChildren<TMP_Text>();
            c.tiltHeading = Label(p, "傾き", 1320, 414, 260, 44, 24, white, FontStyles.Bold, TextAlignmentOptions.Center);
            RectTransform level = Rect(p, "Level preview", 1325, 465, 230, 230);
            Image disc = level.gameObject.AddComponent<Image>(); disc.sprite = circle; disc.color = new Color(1, 1, 1, .08f); disc.raycastTarget = false;
            Panel(level, "Horizontal axis", 28, 114, 174, 2, line, false);
            Panel(level, "Vertical axis", 114, 28, 2, 174, line, false);
            c.levelDot = new GameObject("Measured tilt", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            c.levelDot.SetParent(level, false); c.levelDot.anchorMin = c.levelDot.anchorMax = c.levelDot.pivot = new Vector2(.5f, .5f); c.levelDot.sizeDelta = new Vector2(28, 28);
            Image dot = c.levelDot.GetComponent<Image>(); dot.sprite = circle; dot.color = white; dot.raycastTarget = false;
            c.tiltText = Label(p, "前後  —    左右  —", 1290, 730, 310, 40, 21, muted, FontStyles.Normal, TextAlignmentOptions.Center);
        }
        void ControlsPage(CupMenuController c, Transform p)
        {
            string[] labels = { c.cupGuide, c.turnGuide, c.pauseGuide };
            string[] keys = { c.cupKey, c.turnKey, c.pauseKey };
            c.guideLabels = new TMP_Text[labels.Length]; c.guideKeyLabels = new TMP_Text[keys.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                float y = 420 + i * 130;
                Panel(p, "Guide row " + i, 340, y, 1240, 100, pale, true);
                Panel(p, "Guide key " + i, 366, y + 23, 220, 54, idleWhite, true);
                c.guideKeyLabels[i] = Label(p, keys[i], 366, y + 23, 220, 54, 24, white, FontStyles.Normal, TextAlignmentOptions.Center);
                c.guideLabels[i] = Label(p, labels[i], 640, y + 23, 900, 54, 27, white, FontStyles.Normal, TextAlignmentOptions.Left);
            }
        }
        void ModalView(CupMenuController c)
        {
            Transform p = c.modalGroup.transform.Find("Design Frame");
            Image blocker = Full<Image>(c.modalGroup.transform, "Modal blocker");
            blocker.color = new Color(.03f, .03f, .03f, .60f); blocker.raycastTarget = true; blocker.transform.SetAsFirstSibling();
            Panel(p, "Modal card", 470, 306, 980, 470, panelWhite, true);
            c.modalTitle = Label(p, "確認", 526, 352, 870, 72, 36, white, FontStyles.Bold, TextAlignmentOptions.Center);
            c.modalMessage = Label(p, "", 544, 455, 830, 130, 26, muted, FontStyles.Normal, TextAlignmentOptions.Center);
            c.modalCancelButton = Button(p, "戻る", 530, 646, 390, 76, false, 25);
            c.modalConfirmButton = Button(p, "決定", 1000, 646, 390, 76, true, 25);
            c.modalCancelLabel = c.modalCancelButton.GetComponentInChildren<TMP_Text>();
            c.modalConfirmLabel = c.modalConfirmButton.GetComponentInChildren<TMP_Text>();
        }
        void StageView(CupMenuController c)
        {
            Transform p = c.stageGroup.transform.Find("Design Frame");
            Image blocker = Full<Image>(c.stageGroup.transform, "Modal blocker");
            blocker.color = new Color(.03f, .03f, .03f, .60f); blocker.raycastTarget = true; blocker.transform.SetAsFirstSibling();
            Panel(p, "Modal card", 470, 306, 980, 470, panelWhite, true);
            Label(p, "ステージ選択", 526, 352, 870, 72, 36, white, FontStyles.Bold, TextAlignmentOptions.Center);
            // 左から チュートリアル・家・病院。カードの内側 860px を3枠で分ける。
            c.tutorialStageButton = Button(p, "チュートリアル", 530, 480, 270, 110, true, 28);
            c.homeStageButton = Button(p, "家", 825, 480, 270, 110, true, 32);
            c.hospitalStageButton = Button(p, "病院", 1120, 480, 270, 110, true, 32);
            // 病院ボタンの左上、ボタンの外側に斜めの「おすすめ」。枠と重ならない位置（ボタン上端の 6px 上）。
            TMP_Text recommended = Label(p, "おすすめ", 0, 0, 170, 38, 28, new Color32(0xFF, 0xD5, 0x4A, 0xFF), FontStyles.Normal, TextAlignmentOptions.Center);
            recommended.name = "Hospital recommended"; recommended.raycastTarget = false;
            RectTransform recommendedRect = recommended.rectTransform;
            recommendedRect.pivot = new Vector2(.5f, .5f);
            recommendedRect.anchoredPosition = new Vector2(1162f, -448f);
            recommendedRect.localEulerAngles = new Vector3(0f, 0f, 15f);
            c.stageBackButton = Button(p, "戻る", 765, 646, 390, 76, false, 25);
        }
        Button Button(Transform parent, string text, float x, float y, float w, float h, bool primary, int size = 30)
        {
            Image image = Panel(parent, text, x, y, w, h, primary ? activeWhite : idleWhite, true);
            image.raycastTarget = true;
            Image edge = image.transform.Find("White outline").GetComponent<Image>();
            edge.color = new Color(1f, 1f, 1f, primary ? .65f : .30f);
            Button button = image.gameObject.AddComponent<Button>(); button.targetGraphic = image; button.navigation = AutoNavigation();
            ColorBlock colors = button.colors; colors.normalColor = Color.white; colors.highlightedColor = new Color(1f, 1f, 1f, 1f); colors.selectedColor = new Color(1f, 1f, 1f, 1f); colors.pressedColor = new Color(1f, 1f, 1f, .65f); colors.disabledColor = new Color(1f, 1f, 1f, .35f); colors.fadeDuration = .12f; button.colors = colors;
            TMP_Text label = Label(image.transform, text, 20, 0, w - 40, h, size, white, FontStyles.Normal, TextAlignmentOptions.Center);
            label.raycastTarget = false;
            image.gameObject.AddComponent<MenuButtonFeedback>();
            return button;
        }
        TMP_Text Label(Transform parent, string text, float x, float y, float w, float h, int size, Color color,
            FontStyles style = FontStyles.Normal, TextAlignmentOptions alignment = TextAlignmentOptions.TopLeft,
            bool useNumberFont = false, bool titleWeight = false)
        {
            RectTransform r = Rect(parent, text, x, y, w, h);
            TMP_Text source = useNumberFont ? resultNumberText : resultJapaneseText;
            TextMeshProUGUI label = r.gameObject.AddComponent<TextMeshProUGUI>(); label.font = useNumberFont ? numberFont : font; label.text = text;
            if (source && source.fontSharedMaterial) label.fontSharedMaterial = source.fontSharedMaterial;
            label.fontSize = size; label.fontStyle = source ? source.fontStyle : FontStyles.Normal;
            // タイトルも同じ丸ゴシック系。既存のアセットに太字が結び付いていればそれを使う。
            if (titleWeight) label.fontStyle |= FontStyles.Bold;
            label.color = color; label.alignment = alignment;
            label.enableWordWrapping = true; label.overflowMode = TextOverflowModes.Overflow; label.raycastTarget = false;
            return label;
        }
        Image Panel(Transform parent, string name, float x, float y, float w, float h, Color color, bool round)
        {
            RectTransform r = Rect(parent, name, x, y, w, h); Image image = r.gameObject.AddComponent<Image>();
            image.color = color; image.raycastTarget = false;
            if (round)
            {
                image.sprite = rounded; image.type = Image.Type.Sliced;
                Image edge = Full<Image>(r, "White outline"); edge.sprite = outline; edge.type = Image.Type.Sliced;
                edge.color = new Color(1f, 1f, 1f, .16f); edge.raycastTarget = false;
            }
            return image;
        }
        static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
        {
            RectTransform r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>(); r.SetParent(parent, false);
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0, 1); r.anchoredPosition = new Vector2(x, -y); r.sizeDelta = new Vector2(w, h); return r;
        }
        static T Full<T>(Transform parent, string name) where T : Component
        {
            RectTransform r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>(); r.SetParent(parent, false);
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero;
            return r.gameObject.AddComponent<T>();
        }
        static CanvasGroup Frame(Transform parent, string name)
        {
            RectTransform r = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>(); r.SetParent(parent, false);
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero;
            RectTransform design = new GameObject("Design Frame", typeof(RectTransform)).GetComponent<RectTransform>(); design.SetParent(r, false);
            design.anchorMin = design.anchorMax = design.pivot = new Vector2(.5f, .5f); design.sizeDelta = new Vector2(1920, 1080);
            return r.GetComponent<CanvasGroup>();
        }
        Texture2D LoadMenuBackground()
        {
            // この設定はメニューの背景にだけ使い、他のテクスチャや品質設定は変えない。
            string path = Root + "/Art/Menu_Background.png";
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (!importer) return null;
            importer.textureType = TextureImporterType.Default;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.mipmapEnabled = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            // 上限であって縮小の目標ではない。小さい画像は元の大きさのまま。
            importer.maxTextureSize = 8192;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
        Sprite LoadSprite(string filename, bool slice)
        {
            string path = Root + "/Art/" + filename;
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (!importer) return null;
            importer.textureType = TextureImporterType.Sprite; importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true; importer.mipmapEnabled = false;
            importer.spriteBorder = slice ? new Vector4(24, 24, 24, 24) : Vector4.zero;
            importer.SaveAndReimport(); return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }
        static Navigation AutoNavigation() { return new Navigation { mode = Navigation.Mode.Automatic }; }
        static void CheckFontCoverage(GameObject root)
        {
            var missing = new HashSet<char>();
            foreach (TMP_Text label in root.GetComponentsInChildren<TMP_Text>(true))
                foreach (char character in label.text)
                    if (!char.IsWhiteSpace(character) && label.font && !label.font.HasCharacter(character)) missing.Add(character);
            if (missing.Count > 0)
                Debug.LogWarning("Some menu characters are not currently cached in the selected font assets: " +
                    new string(new List<char>(missing).ToArray()) + ". Check the existing Result/GameOver font's intended dynamic population and fallback setup in Play Mode. The builder does not regenerate or replace fonts/materials.");
        }
        static void EnsureEventSystem()
        {
            EventSystem[] existing = FindObjectsOfType<EventSystem>(true);
            if (existing.Length > 0)
            {
                if (existing.Length > 1) Debug.LogWarning("Multiple EventSystems already exist. Keep one active EventSystem for the menu.");
                bool usable = false;
                foreach (EventSystem existingSystem in existing) if (existingSystem.isActiveAndEnabled) usable = true;
                if (!usable) Debug.LogWarning("Only inactive or disabled EventSystems exist. Activate one existing EventSystem and its UI input module before testing the menu.");
                return;
            }
            GameObject system = new GameObject("Menu EventSystem", typeof(EventSystem));
            Undo.RegisterCreatedObjectUndo(system, "Create menu EventSystem");
#if ENABLE_INPUT_SYSTEM
            InputSystemUIInputModule module = system.AddComponent<InputSystemUIInputModule>();
            module.AssignDefaultActions();
#else
            system.AddComponent<StandaloneInputModule>();
#endif
        }
    }
}
#endif
