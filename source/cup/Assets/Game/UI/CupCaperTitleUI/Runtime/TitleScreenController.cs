using System;
using System.Collections;
using CupCaper.LoadingUI;
using CupCaper.MenuUI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CupCaper.TitleUI
{
    /// <summary>
    /// タイトル画面の開始・終了ボタンと、全体の音量を管理します。
    /// </summary>
    public sealed class TitleScreenController : MonoBehaviour
    {
        public const string MasterVolumePreferenceKey = "CupCaper.Audio.MasterVolume.v1";

        [Header("画面の参照")]
        public Button startButton;
        public Button quitButton;
        public Slider masterVolumeSlider;
        public Text volumeValueText;
        public Text statusText;

        [Header("開始するシーン")]
        [Tooltip("Build Settings に登録したゲームシーンの名前、または Assets から始まるパスを指定します。")]
        public string gameplaySceneName = "";
        [Tooltip("任意。設定すると病院ステージを開始するボタンとして使います。")]
        public Button hospitalButton;
        public string hospitalSceneName = "";
        [Tooltip("任意。ステージ選択の左端のチュートリアルで開始するシーン。")]
        public string tutorialSceneName = "";

        [Header("読み込み画面")]
        [Tooltip("CupCaperLoadingUI/Generated/CupLoadingUI.prefab。初回の読み込みで一つだけ生成し、以後は使い回します。")]
        public CupLoadingOverlay loadingOverlayPrefab;
        [Tooltip("ステージ選択メニュー。読み込み中は閉じて操作を止め、失敗したら戻します。")]
        public CupMenuController menu;
        [Tooltip("読み込み画面に出すステージ名（ステージ選択のボタン名と同じ）。")]
        public string gameplayStageLabel = "家";
        public string hospitalStageLabel = "病院";
        public string tutorialStageLabel = "チュートリアル";

        [Header("初回の音量")]
        [Range(0f, 1f)]
        public float defaultVolume = 0.7f;

        [Header("ボタンの決定音")]
        [Tooltip("ゲームオーバー画面と同じ決定音 (CupCaperGameOver/Audio/Confirm.wav)。")]
        public AudioClip confirmClip;
        [Range(0f, 1f)]
        public float soundVolume = 0.75f;
        [Tooltip("決定音を鳴らしてから開始・終了するまでの待ち時間 (秒)。")]
        [Range(0f, 1f)]
        public float actionConfirmDelay = 0.12f;
        [Tooltip("未設定ならこのオブジェクトに自動で追加します。")]
        public AudioSource uiAudioSource;

        private bool listenersRegistered;
        private Coroutine pendingAction;
        private bool isLoading;
        private CupMenuController lockedMenu;
        private CanvasGroup menuLock;
        private bool volumeChanged;
        private float currentVolume;

        private void Awake()
        {
            if (uiAudioSource == null)
                uiAudioSource = gameObject.AddComponent<AudioSource>();
            uiAudioSource.playOnAwake = false;
            uiAudioSource.loop = false;
            uiAudioSource.spatialBlend = 0f;
            uiAudioSource.ignoreListenerPause = true;
        }

        private void OnEnable()
        {
            // 結果画面などで停止した状態を、タイトルの操作前に戻します。
            Time.timeScale = 1f;
            AudioListener.pause = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            float fallback = SanitizeVolume(defaultVolume, 0.7f);
            currentVolume = SanitizeVolume(
                PlayerPrefs.GetFloat(MasterVolumePreferenceKey, fallback), fallback);
            AudioListener.volume = currentVolume;

            if (masterVolumeSlider != null)
            {
                masterVolumeSlider.minValue = 0f;
                masterVolumeSlider.maxValue = 1f;
                masterVolumeSlider.wholeNumbers = false;
                masterVolumeSlider.SetValueWithoutNotify(currentVolume);
            }

            UpdateVolumeLabel();
            RegisterListeners();
            SetButtonsInteractable(!isLoading);
            SetStatus(isLoading ? "読み込み中…" : "");
            StartCoroutine(SelectInitialButton());
        }

        private IEnumerator SelectInitialButton()
        {
            // EventSystem の初期化を待ってから、キーボード操作の開始位置を設定します。
            yield return null;
            if (!isActiveAndEnabled || isLoading || startButton == null || !startButton.IsInteractable())
                yield break;

            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null)
                yield break;

            GameObject selected = eventSystem.currentSelectedGameObject;
            if (selected == null || !selected.activeInHierarchy || !selected.transform.IsChildOf(transform))
                eventSystem.SetSelectedGameObject(startButton.gameObject);
        }

        private void OnDisable()
        {
            // 無効化で止まったコルーチンの代わりに、ボタンを再び押せる状態へ戻します。
            if (pendingAction != null)
            {
                pendingAction = null;
                SetButtonsInteractable(!isLoading);
            }
            SaveVolume();
            RemoveListeners();
        }

        private void OnDestroy()
        {
            RemoveListeners();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
                SaveVolume();
        }

        private void OnApplicationQuit()
        {
            SaveVolume();
        }

        private void RegisterListeners()
        {
            if (listenersRegistered)
                return;

            if (startButton != null)
                startButton.onClick.AddListener(HandleStartClicked);
            if (hospitalButton != null)
                hospitalButton.onClick.AddListener(HandleHospitalClicked);
            if (quitButton != null)
                quitButton.onClick.AddListener(HandleQuitClicked);
            if (masterVolumeSlider != null)
                masterVolumeSlider.onValueChanged.AddListener(SetMasterVolume);

            listenersRegistered = true;
        }

        private void RemoveListeners()
        {
            if (!listenersRegistered)
                return;

            if (startButton != null)
                startButton.onClick.RemoveListener(HandleStartClicked);
            if (hospitalButton != null)
                hospitalButton.onClick.RemoveListener(HandleHospitalClicked);
            if (quitButton != null)
                quitButton.onClick.RemoveListener(HandleQuitClicked);
            if (masterVolumeSlider != null)
                masterVolumeSlider.onValueChanged.RemoveListener(SetMasterVolume);

            listenersRegistered = false;
        }

        public void SetMasterVolume(float value)
        {
            float sanitized = SanitizeVolume(value, currentVolume);
            if (!Mathf.Approximately(sanitized, currentVolume))
                volumeChanged = true;

            currentVolume = sanitized;
            AudioListener.volume = currentVolume;

            if (masterVolumeSlider != null)
                masterVolumeSlider.SetValueWithoutNotify(currentVolume);
            UpdateVolumeLabel();
        }

        private void HandleStartClicked() => QueueAction(StartGame);
        private void HandleHospitalClicked() => QueueAction(StartHospital);
        private void HandleQuitClicked() => QueueAction(QuitGame);

        // ゲームオーバー画面と同じく、決定音を鳴らして少し待ってから実行します。
        private void QueueAction(Action action)
        {
            if (isLoading || pendingAction != null)
                return;

            if (uiAudioSource != null && confirmClip != null)
                uiAudioSource.PlayOneShot(confirmClip, Mathf.Clamp01(soundVolume));
            SetButtonsInteractable(false);
            pendingAction = StartCoroutine(InvokeAfterConfirm(action));
        }

        private IEnumerator InvokeAfterConfirm(Action action)
        {
            yield return null;
            float wait = Mathf.Clamp(actionConfirmDelay, 0f, 1f);
            float elapsed = 0f;
            while (elapsed < wait)
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            pendingAction = null;
            SetButtonsInteractable(true);
            action();
        }

        public void StartGame() => LoadStage(gameplaySceneName, gameplayStageLabel);

        public void StartHospital() => LoadStage(hospitalSceneName, hospitalStageLabel);

        public void StartTutorial() => LoadStage(tutorialSceneName, tutorialStageLabel);

        private void LoadStage(string sceneName, string stageLabel)
        {
            // 連打・Submit・別ボタンからの二重読み込みを、何よりも先に止めます。
            if (isLoading || StageLoadTransition.IsBusy)
                return;

            string target = sceneName == null ? "" : sceneName.Trim();
            if (target.Length == 0)
            {
                SetStatus("ゲームシーンが未設定です。");
                Debug.LogWarning("TitleScreenController: Gameplay Scene Name を設定してください。", this);
                return;
            }

            int buildIndex = FindEnabledScene(target);
            if (buildIndex < 0)
            {
                SetStatus("ゲームシーンを読み込めません。設定を確認してください。");
                Debug.LogWarning("TitleScreenController: シーンが Build Settings に登録されていないか、同名のシーンが複数あります: " + target, this);
                return;
            }

            SaveVolume();
            Time.timeScale = 1f;
            AudioListener.pause = false;
            isLoading = true;
            SetButtonsInteractable(false);
            SetStatus("読み込み中…");

            // 読み込み・完了・入力の再開は、シーンをまたいで残る StageLoadTransition が受け持ちます。
            // このオブジェクトはタイトルシーンと一緒に破棄されるためです。
            if (!StageLoadTransition.Begin(buildIndex, stageLabel, loadingOverlayPrefab, HandleLoadFailure))
            {
                isLoading = false;
                SetButtonsInteractable(true);
                SetStatus("");
                return;
            }

            // メニューの操作（キーボード・マウス・Submit）を、読み込み画面の表示と同じフレームで止めます。
            // メニュー自体は無効化しません。決定音の AudioSource がメニュー上にあり、止めると鳴らないためです。
            CupMenuController menuView = menu != null ? menu : FindObjectOfType<CupMenuController>();
            if (menuView != null)
            {
                menuLock = menuView.gameObject.AddComponent<CanvasGroup>();
                menuLock.interactable = false;
                menuLock.blocksRaycasts = false;
                if (EventSystem.current != null)
                    EventSystem.current.SetSelectedGameObject(null);
            }
            lockedMenu = menuView;
        }

        // 読み込みを始められなかったとき（タイトルシーンはまだ残っています）。
        private void HandleLoadFailure()
        {
            isLoading = false;
            SetButtonsInteractable(true);
            SetStatus("読み込みに失敗しました。もう一度お試しください。");
            if (menuLock != null)
                Destroy(menuLock);
            menuLock = null;
            if (lockedMenu != null)
            {
                // OnDisable/OnEnable で、メニューを最初の画面とフォーカスに戻します。
                lockedMenu.enabled = false;
                lockedMenu.enabled = true;
            }
            lockedMenu = null;
        }

        public void QuitGame()
        {
            if (isLoading)
                return;

            SaveVolume();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        public void SaveVolume()
        {
            // スライダーの移動中にはディスクへ書き込まず、画面遷移などで保存します。
            if (!volumeChanged && PlayerPrefs.HasKey(MasterVolumePreferenceKey))
                return;

            PlayerPrefs.SetFloat(MasterVolumePreferenceKey, currentVolume);
            PlayerPrefs.Save();
            volumeChanged = false;
        }

        private void UpdateVolumeLabel()
        {
            if (volumeValueText != null)
                volumeValueText.text = Mathf.RoundToInt(currentVolume * 100f) + "%";
        }

        private void SetStatus(string message)
        {
            if (statusText != null)
                statusText.text = message;
        }

        private void SetButtonsInteractable(bool interactable)
        {
            if (startButton != null)
                startButton.interactable = interactable;
            if (hospitalButton != null)
                hospitalButton.interactable = interactable;
            if (quitButton != null)
                quitButton.interactable = interactable;
        }

        private static float SanitizeVolume(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return Mathf.Clamp01(fallback);
            return Mathf.Clamp01(value);
        }

        private static int FindEnabledScene(string target)
        {
            string normalizedTarget = target.Replace('\\', '/');
            bool isPath = normalizedTarget.Contains("/");
            int result = -1;

            for (int index = 0; index < SceneManager.sceneCountInBuildSettings; index++)
            {
                string path = SceneUtility.GetScenePathByBuildIndex(index);
                string candidate = isPath ? path : System.IO.Path.GetFileNameWithoutExtension(path);
                string requested = isPath ? normalizedTarget : System.IO.Path.GetFileNameWithoutExtension(normalizedTarget);
                if (!string.Equals(candidate, requested, StringComparison.OrdinalIgnoreCase))
                    continue;

                // 同名シーンが複数ある場合は、意図しないシーンを開始しません。
                if (result >= 0)
                    return -1;
                result = index;
            }

            return result;
        }
    }
}
