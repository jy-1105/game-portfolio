using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CupCaper.MenuUI
{
    /// <summary>表示だけを担当する。シーンの開始・音楽・ポーズはゲーム側が持つ。</summary>
    [DisallowMultipleComponent]
    public sealed class CupMenuController : MonoBehaviour
    {
        [Header("ゲーム側のサービスとの接続")]
        public MenuSettingsService settings;
        public CupDeviceSource deviceSource;
        public UnityEvent onStartGame = new UnityEvent();
        [Tooltip("ステージ選択画面がある場合、スタートで開き、各ステージを開始するイベント。")]
        public UnityEvent onStartHome = new UnityEvent();
        public UnityEvent onStartHospital = new UnityEvent();
        [Tooltip("ステージ選択の左端にあるチュートリアルを開始するイベント。")]
        public UnityEvent onStartTutorial = new UnityEvent();
        [Header("操作ガイドの文言")]
        public string cupKey = "カップ", turnKey = "A / D", pauseKey = "Esc";
        public string cupGuide = "バランスを保つ";
        public string turnGuide = "ルート選択";
        public string pauseGuide = "ポーズ";
        [Header("生成した画面要素の参照")]
        public CanvasGroup mainGroup, settingsGroup, modalGroup, stageGroup;
        [Tooltip("ぼかし背景を除いた設定パネル。モーダル表示中はこの部分だけを薄くする。")]
        public CanvasGroup settingsContentGroup;
        [Tooltip("メインメニューのタイトルとボタン。モーダル表示中はこの部分だけを薄くする。")]
        public CanvasGroup mainContentGroup;
        [Tooltip("メインメニューから開いたモーダルの下に表示するぼかし背景。")]
        public CanvasGroup mainBackdropGroup;
        public Button homeStageButton, hospitalStageButton, stageBackButton;
        [Tooltip("ステージ選択の左端。未設定ならチュートリアルの枠を出さない。")]
        public Button tutorialStageButton;
        public GameObject[] tabPages;
        public Button[] tabButtons;
        public GameObject[] tabUnderlines;
        public Button startButton, settingsButton, quitButton, backButton, resetButton;
        public Button previewButton, windowButton, fullscreenButton, calibrateButton;
        public Button modalConfirmButton, modalCancelButton;
        public Slider masterSlider, bgmSlider, sfxSlider;
        public TMP_Text masterValue, bgmValue, sfxValue, mainDeviceStatus, deviceStatus;
        public TMP_Text calibrationMessage, calibrationButtonLabel, tiltText, tiltHeading;
        public TMP_Text screenModeText, modalTitle, modalMessage, modalConfirmLabel, modalCancelLabel;
        public TMP_Text[] guideLabels;
        public TMP_Text[] guideKeyLabels;
        public Image calibrationProgress;
        public RectTransform levelDot;
        public Color selectedColor = new Color(1f, 1f, 1f, .20f);
        public Color idleColor = new Color(1f, 1f, 1f, .10f);

        // モーダルの後ろの画面は半透明のカード越しに見え、文字と重なってしまう。
        const float BehindModalAlpha = .18f;
        // クリック音の長さ。終了で音が途切れないようにする。
        const float ClickSeconds = .12f;
        const float ViewFadeSeconds = .18f;
        enum Modal { None, Quit, Reset, Display, Stage }
        readonly CupCalibrationSession calibration = new CupCalibrationSession();
        Modal modal;
        Coroutine transition;
        bool bound, settingsVisible, calibrationSucceeded;
        int selectedTab;
        GameObject focusBeforeModal;
        string calibrationError = "";

        void Start()
        {
            Bind();
            SetGroup(mainGroup, true, 1f); SetGroup(settingsGroup, false, 0f); SetGroup(modalGroup, false, 0f); SetGroup(stageGroup, false, 0f);
            RefreshSettings(); RefreshGuide(); ShowTab(0); Focus(startButton);
        }
        void Bind()
        {
            if (bound) return;
            bound = true;
            startButton.onClick.AddListener(StartGame);
            settingsButton.onClick.AddListener(OpenSettings); quitButton.onClick.AddListener(AskQuit);
            backButton.onClick.AddListener(CloseSettings); resetButton.onClick.AddListener(AskReset);
            previewButton.onClick.AddListener(PreviewSound);
            windowButton.onClick.AddListener(RequestWindow); fullscreenButton.onClick.AddListener(RequestFullscreen);
            calibrateButton.onClick.AddListener(ToggleCalibration);
            modalConfirmButton.onClick.AddListener(ConfirmModal); modalCancelButton.onClick.AddListener(CancelModal);
            if (homeStageButton) homeStageButton.onClick.AddListener(StartHome);
            if (hospitalStageButton) hospitalStageButton.onClick.AddListener(StartHospital);
            if (tutorialStageButton) tutorialStageButton.onClick.AddListener(StartTutorial);
            if (stageBackButton) stageBackButton.onClick.AddListener(CancelModal);
            masterSlider.onValueChanged.AddListener(SetMaster); bgmSlider.onValueChanged.AddListener(SetBgm); sfxSlider.onValueChanged.AddListener(SetSfx);
            // 音量スライダーもボックスと同じくフォーカスを示す（つまみが大きくなる）。
            foreach (Slider slider in new[] { masterSlider, bgmSlider, sfxSlider })
                if (slider && !slider.GetComponent<MenuButtonFeedback>()) slider.gameObject.AddComponent<MenuButtonFeedback>();
            for (int i = 0; i < tabButtons.Length; i++) { int tab = i; tabButtons[i].onClick.AddListener(() => ShowTab(tab)); }
            if (settings) settings.Changed += RefreshSettings;
            // 試聴ボタンは自分の音を鳴らすので、ここでは扱わない。
            if (settings)
                foreach (Button button in GetComponentsInChildren<Button>(true))
                    if (button != previewButton) button.onClick.AddListener(settings.PlayClick);
        }
        void OnDestroy()
        {
            if (settings) settings.Changed -= RefreshSettings;
            // UI のリスナーは生成した階層が持ち、階層と一緒に消える。
        }
        void OnDisable()
        {
            if (transition != null) { StopCoroutine(transition); transition = null; }
            calibration.Cancel();
            if (settings) { settings.RevertDisplayMode(); settings.SaveSettings(); }
            modal = Modal.None;
            if (modalGroup) SetGroup(modalGroup, false, 0f);
            SetGroup(stageGroup, false, 0f);
        }
        void OnEnable()
        {
            if (!bound) return;
            settingsVisible = false;
            SetGroup(mainGroup, true, 1f); SetGroup(settingsGroup, false, 0f); SetGroup(modalGroup, false, 0f); SetGroup(stageGroup, false, 0f);
            Focus(startButton);
        }
        void Update()
        {
            if (deviceSource && deviceSource.BlocksMenuInput) return;
            bool escape = false;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null) escape = Keyboard.current.escapeKey.wasPressedThisFrame;
#else
            escape = Input.GetKeyDown(KeyCode.Escape);
#endif
            if (escape) { if (modal != Modal.None) CancelModal(); else if (settingsVisible) CloseSettings(); }
            if (settingsVisible && selectedTab == 2 && modal == Modal.None && deviceSource && deviceSource.SupportsGripCalibration)
            {
#if ENABLE_INPUT_SYSTEM
                if (Keyboard.current != null && Keyboard.current.cKey.wasPressedThisFrame) ToggleCalibration();
#else
                if (Input.GetKeyDown(KeyCode.C)) ToggleCalibration();
#endif
            }
            FocusStageOnNavigation();
            RefreshDevice();
            UpdateMainBackdrop();
            if (modal == Modal.Display)
            {
                if (!settings || !settings.DisplayChangePending) HideModal();
                else modalMessage.text = "この画面モードを維持しますか？\n" + Mathf.CeilToInt(settings.DisplayConfirmationRemaining) + "秒で元に戻ります";
            }
        }
        void UpdateMainBackdrop()
        {
            if (!mainBackdropGroup || !mainContentGroup) return;
            bool show = modal != Modal.None && !settingsVisible;
            float alpha = Mathf.MoveTowards(mainBackdropGroup.alpha, show ? 1f : 0f, Time.unscaledDeltaTime / ViewFadeSeconds);
            mainBackdropGroup.alpha = alpha;
            mainBackdropGroup.gameObject.SetActive(alpha > 0f);
            mainContentGroup.alpha = Mathf.Lerp(1f, BehindModalAlpha, alpha);
        }
        public void OpenSettings()
        {
            if (modal != Modal.None) return;
            RefreshSettings(); RefreshGuide(); SwitchView(true);
        }
        public void CloseSettings()
        {
            if (modal != Modal.None) { CancelModal(); return; }
            calibration.Cancel();
            if (settings) settings.SaveSettings();
            SwitchView(false);
        }
        public void CloseForGameplay()
        {
            if (settings) settings.SaveSettings();
            gameObject.SetActive(false);
        }
        void StartGame()
        {
            if (modal != Modal.None) return;
            if (stageGroup == null) { onStartGame.Invoke(); return; }
            if (transition != null) { StopCoroutine(transition); transition = null; }
            focusBeforeModal = startButton.gameObject;
            modal = Modal.Stage;
            mainGroup.interactable = false;
            SetGroup(stageGroup, true, 1f);
            // 開いた直前に何も強調しない。マウスを当てるか方向キーを押したときに初めて選ぶ。
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
        }
        // ステージ選択で未選択のまま方向・決定キーが来たら、最初のボタン（家）から選び始める。
        void FocusStageOnNavigation()
        {
            if (modal != Modal.Stage || !EventSystem.current || EventSystem.current.currentSelectedGameObject) return;
            bool navigate;
#if ENABLE_INPUT_SYSTEM
            Keyboard k = Keyboard.current;
            navigate = k != null && (k.leftArrowKey.wasPressedThisFrame || k.rightArrowKey.wasPressedThisFrame
                || k.upArrowKey.wasPressedThisFrame || k.downArrowKey.wasPressedThisFrame
                || k.aKey.wasPressedThisFrame || k.dKey.wasPressedThisFrame
                || k.enterKey.wasPressedThisFrame || k.spaceKey.wasPressedThisFrame);
#else
            navigate = Input.GetButtonDown("MenuHorizontal") || Input.GetButtonDown("MenuVertical") || Input.GetButtonDown("Submit");
#endif
            if (navigate) Focus(homeStageButton);
        }
        void StartHome() { LeaveForStage(onStartHome); }
        void StartHospital() { LeaveForStage(onStartHospital); }
        void StartTutorial() { LeaveForStage(onStartTutorial); }
        void LeaveForStage(UnityEvent start)
        {
            if (modal != Modal.Stage) return;
            HideModal();
            start.Invoke();
        }
        void SwitchView(bool showSettings)
        {
            settingsVisible = showSettings;
            if (transition != null) StopCoroutine(transition);
            transition = StartCoroutine(Fade(showSettings));
        }
        IEnumerator Fade(bool toSettings)
        {
            mainGroup.gameObject.SetActive(true); settingsGroup.gameObject.SetActive(true);
            mainGroup.interactable = mainGroup.blocksRaycasts = false;
            settingsGroup.interactable = settingsGroup.blocksRaycasts = false;
            float fromMain = mainGroup.alpha, fromSettings = settingsGroup.alpha, elapsed = 0f;
            while (elapsed < .18f)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.SmoothStep(0f, 1f, elapsed / .18f);
                mainGroup.alpha = Mathf.Lerp(fromMain, toSettings ? 0f : 1f, t);
                settingsGroup.alpha = Mathf.Lerp(fromSettings, toSettings ? 1f : 0f, t);
                yield return null;
            }
            SetGroup(mainGroup, !toSettings, toSettings ? 0f : 1f);
            SetGroup(settingsGroup, toSettings, toSettings ? 1f : 0f);
            Focus(toSettings ? tabButtons[selectedTab] : settingsButton); transition = null;
        }
        public void ShowTab(int index)
        {
            index = Mathf.Clamp(index, 0, tabPages.Length - 1);
            if (index != 2) calibration.Cancel();
            selectedTab = index;
            for (int i = 0; i < tabPages.Length; i++)
            {
                tabPages[i].SetActive(i == index);
                Image graphic = tabButtons[i].targetGraphic as Image;
                if (graphic) graphic.color = i == index ? selectedColor : idleColor;
                TMP_Text label = tabButtons[i].GetComponentInChildren<TMP_Text>();
                if (label) label.color = Color.white;
                if (tabUnderlines != null && i < tabUnderlines.Length && tabUnderlines[i]) tabUnderlines[i].SetActive(i == index);
            }
        }
        void RefreshGuide()
        {
            string[] text = { cupGuide, turnGuide, pauseGuide };
            for (int i = 0; i < guideLabels.Length && i < text.Length; i++) if (guideLabels[i]) guideLabels[i].text = text[i];
            string[] keys = { cupKey, turnKey, pauseKey };
            if (guideKeyLabels != null)
                for (int i = 0; i < guideKeyLabels.Length && i < keys.Length; i++) if (guideKeyLabels[i]) guideKeyLabels[i].text = keys[i];
        }
        void SetMaster(float value) { if (settings) settings.SetMasterVolume(value); }
        void SetBgm(float value) { if (settings) settings.SetBgmVolume(value); }
        void SetSfx(float value) { if (settings) settings.SetSfxVolume(value); }
        void PreviewSound() { if (settings) settings.PreviewEffect(); }
        void RefreshSettings()
        {
            if (!settings) return;
            masterSlider.SetValueWithoutNotify(settings.MasterVolume); bgmSlider.SetValueWithoutNotify(settings.BgmVolume); sfxSlider.SetValueWithoutNotify(settings.SfxVolume);
            masterValue.text = Mathf.RoundToInt(settings.MasterVolume * 100f) + "%";
            bgmValue.text = Mathf.RoundToInt(settings.BgmVolume * 100f) + "%";
            sfxValue.text = Mathf.RoundToInt(settings.SfxVolume * 100f) + "%";
            screenModeText.text = settings.IsFullscreen ? "現在：フルスクリーン" : "現在：ウィンドウ";
            windowButton.interactable = !settings.DisplayChangePending && settings.IsFullscreen;
            fullscreenButton.interactable = !settings.DisplayChangePending && !settings.IsFullscreen;
        }
        void RequestWindow() { RequestDisplay(false); }
        void RequestFullscreen() { RequestDisplay(true); }
        void RequestDisplay(bool fullscreen)
        {
            if (settings && settings.RequestDisplayMode(fullscreen)) ShowModal(Modal.Display, "画面モードの確認", "", "この設定を使う", "元に戻す");
        }
        void ToggleCalibration()
        {
            if (deviceSource && deviceSource.SupportsGripCalibration)
            {
                deviceSource.OpenGripCalibration();
                return;
            }
            if (calibration.Status == CalibrationStatus.Collecting) { calibration.Cancel(); return; }
            if (!deviceSource || !deviceSource.IsConnected) return;
            calibrationSucceeded = false; calibrationError = ""; calibration.Begin();
        }
        void RefreshDevice()
        {
            CupDeviceSample sample = default(CupDeviceSample);
            bool connected = deviceSource && deviceSource.IsConnected;
            bool sampleAvailable = connected && deviceSource.TryGetSample(out sample);
            double now = Time.realtimeSinceStartupAsDouble;
            bool fresh = sampleAvailable && sample.ReceivedAtSeconds <= now && now - sample.ReceivedAtSeconds <= .25d &&
                !float.IsNaN(sample.PitchDegrees) && !float.IsInfinity(sample.PitchDegrees) && !float.IsNaN(sample.RollDegrees) && !float.IsInfinity(sample.RollDegrees);
            if (!fresh) calibrationSucceeded = false;
            levelDot.gameObject.SetActive(fresh);
            string status = !connected ? "未接続" : fresh ? "接続済み" : "受信待ち";
            mainDeviceStatus.text = "カップ · " + status; deviceStatus.text = status;
            if (deviceSource && deviceSource.SupportsGripCalibration)
            {
                bool ready = deviceSource.GripReady;
                calibrateButton.interactable = true;  // 新しいパケットが届くまで調整画面側でも待てる
                calibrationButtonLabel.text = ready ? "持ち方を再調整" : "持ち方を合わせる";
                calibrationProgress.fillAmount = ready ? 1f : 0f;
                calibrationMessage.text = !fresh ? "カップの接続を確認してください。" :
                    ready ? "今の持ち方に合わせています。" : "普段の持ち方でカップを持ってください。";
            }
            else
            {
                bool collecting = calibration.Status == CalibrationStatus.Collecting;
                if (collecting)
                {
                    calibration.Feed(connected, sampleAvailable, sample, now);
                    float pitch, roll;
                    if (calibration.TryGetResult(out pitch, out roll))
                    {
                        string error;
                        calibrationSucceeded = deviceSource && deviceSource.TryCommitCalibration(pitch, roll, out error);
                        calibrationError = calibrationSucceeded ? "" : "補正できませんでした。再試行してください。";
                        calibration.Reset(); collecting = false;
                    }
                }
                calibrateButton.interactable = collecting || (connected && fresh);
                calibrationButtonLabel.text = collecting ? "中止" : calibrationSucceeded ? "再補正" : "水平補正";
                calibrationProgress.fillAmount = calibrationSucceeded ? 1f : calibration.Progress01;
                if (!connected) calibrationMessage.text = "カップを接続してください。";
                else if (!fresh) calibrationMessage.text = "データを待っています。";
                else if (collecting) calibrationMessage.text = calibration.StatusKey == "movement_detected" ?
                    "水平な場所に置き、静止してください。" : "水平な場所で、2秒間静止してください。";
                else if (!string.IsNullOrEmpty(calibrationError)) calibrationMessage.text = calibrationError;
                else calibrationMessage.text = calibrationSucceeded ? "水平補正が完了しました。" : "カップを水平な場所に置いてください。";
            }
            if (fresh)
            {
                float pitch, roll;
                bool corrected = deviceSource.TryGetDisplayTilt(out pitch, out roll) &&
                    !float.IsNaN(pitch) && !float.IsInfinity(pitch) && !float.IsNaN(roll) && !float.IsInfinity(roll);
                if (!corrected) { pitch = sample.PitchDegrees; roll = sample.RollDegrees; }
                tiltHeading.text = corrected ? "傾き" : "傾き（補正前）";
                tiltText.text = "前後 " + pitch.ToString("0.0") + "°    左右 " + roll.ToString("0.0") + "°";
                levelDot.anchoredPosition = new Vector2(Mathf.Clamp(roll, -25f, 25f) * 3f, Mathf.Clamp(pitch, -25f, 25f) * -3f);
            }
            else { tiltHeading.text = "傾き"; tiltText.text = "前後  —    左右  —"; levelDot.anchoredPosition = Vector2.zero; }
        }
        void AskQuit() { ShowModal(Modal.Quit, "ゲームを終了しますか？", "設定は保存されます。", "終了する", "戻る"); }
        void AskReset() { ShowModal(Modal.Reset, "設定を初期化しますか？", "音量・画面を初期化します。\n記録・カップの補正は保持されます。", "初期化", "キャンセル"); }
        void ShowModal(Modal value, string title, string body, string confirm, string cancel)
        {
            if (modal != Modal.None) return;
            calibration.Cancel();
            if (transition != null) { StopCoroutine(transition); transition = null; }
            SetGroup(mainGroup, !settingsVisible, settingsVisible ? 0f : 1f);
            SetGroup(settingsGroup, settingsVisible, settingsVisible ? 1f : 0f);
            if (settingsVisible && settingsContentGroup) settingsContentGroup.alpha = BehindModalAlpha;
            focusBeforeModal = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
            modal = value; modalTitle.text = title; modalMessage.text = body;
            modalConfirmLabel.text = confirm; modalCancelLabel.text = cancel;
            mainGroup.interactable = settingsGroup.interactable = false;
            SetGroup(modalGroup, true, 1f); Focus(modalCancelButton);
        }
        void ConfirmModal()
        {
            Modal action = modal;
            if (action == Modal.Display && settings) settings.ConfirmDisplayMode();
            if (action == Modal.Reset && settings)
            {
                settings.ResetDefaults();
                HideModal();
                if (settings.DisplayChangePending) ShowModal(Modal.Display, "画面モードの確認", "", "この設定を使う", "元に戻す");
                return;
            }
            HideModal();
            if (action == Modal.Quit)
            {
                if (settings) settings.SaveSettings();
                StartCoroutine(QuitAfterClick());
            }
        }
        IEnumerator QuitAfterClick()
        {
            yield return new WaitForSecondsRealtime(ClickSeconds);
            Application.Quit();
        }
        void CancelModal()
        {
            if (modal == Modal.Display && settings) settings.RevertDisplayMode();
            HideModal();
        }
        void HideModal()
        {
            modal = Modal.None; SetGroup(modalGroup, false, 0f); SetGroup(stageGroup, false, 0f);
            mainGroup.interactable = !settingsVisible; settingsGroup.interactable = settingsVisible;
            (settingsVisible ? settingsGroup : mainGroup).alpha = 1f;
            if (settingsContentGroup) settingsContentGroup.alpha = 1f;
            if (EventSystem.current && focusBeforeModal && focusBeforeModal.activeInHierarchy) EventSystem.current.SetSelectedGameObject(focusBeforeModal);
            else Focus(settingsVisible ? backButton : settingsButton);
        }
        static void SetGroup(CanvasGroup group, bool active, float alpha)
        {
            if (!group) return;
            group.gameObject.SetActive(active); group.alpha = alpha; group.interactable = group.blocksRaycasts = active;
        }
        static void Focus(Selectable selectable) { if (selectable && EventSystem.current) EventSystem.current.SetSelectedGameObject(selectable.gameObject); }
    }
}
