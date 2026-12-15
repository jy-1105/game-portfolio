using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CupCaper.PauseUI
{
    /// <summary>
    /// 既存のゲーム状態に合わせて、Esc キーでポーズメニューを開閉します。
    /// このコンポーネントの親は常に有効にし、menuRoot だけを表示・非表示にします。
    /// </summary>
    public sealed class PauseMenuController : MonoBehaviour
    {
        public GameStateManager gameState;
        public GameObject menuRoot;
        public Button retryButton;
        public Button titleButton;
        public Text statusText;
        public bool pauseAudio = true;

        Button gripButton;
        private bool listenersRegistered;
        private bool menuVisible;
        private bool requestedPause;
        private bool isTransitioning;
        private CursorLockMode cursorLockBeforePause;
        private bool cursorVisibleBeforePause;
        private bool audioPausedBeforePause;
        private GameObject selectedBeforePause;

        private void Awake()
        {
            if (gameState == null)
                gameState = FindObjectOfType<GameStateManager>();
            if (menuRoot != null && menuRoot != gameObject)
                menuRoot.SetActive(false);
        }

        private void OnEnable()
        {
            if (!listenersRegistered)
            {
                if (retryButton != null)
                    retryButton.onClick.AddListener(Retry);
                if (titleButton != null)
                    titleButton.onClick.AddListener(ReturnToTitle);
                listenersRegistered = true;
            }
        }

        private void LateUpdate()
        {
            if (isTransitioning || gameState == null || menuRoot == null || menuRoot == gameObject)
                return;

            // 持ち方の調整画面で操作方法を切り替えた直後も、ボタン名を合わせる。
            if (menuVisible && !CupGripCalibrationView.IsVisible) EnsureGripButton();

            // 既存の P キー処理が更新した状態も、このフレームで表示に反映します。
            if (!CupGripCalibrationView.BlocksInput && EscapePressed())
            {
                // 開始カウントダウン中も一時停止できます（読み込み画面の表示中は GameStateManager が断ります）。
                if (gameState.State == GamePlayState.Playing || gameState.State == GamePlayState.WaitingToStart)
                {
                    gameState.TogglePause();
                    requestedPause = gameState.State == GamePlayState.Paused;
                }
                else if (gameState.State == GamePlayState.Paused)
                {
                    gameState.TogglePause();
                }
            }

            if (gameState.State == GamePlayState.Paused)
            {
                if (!menuVisible)
                    ShowMenu();
            }
            else
            {
                requestedPause = false;
                if (menuVisible)
                    HideMenu(gameState.State == GamePlayState.Playing || gameState.State == GamePlayState.WaitingToStart);
            }
        }

        private static bool EscapePressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                return true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER || !ENABLE_INPUT_SYSTEM
            return Input.GetKeyDown(KeyCode.Escape);
#else
            return false;
#endif
        }

        private void ShowMenu()
        {
            cursorLockBeforePause = Cursor.lockState;
            cursorVisibleBeforePause = Cursor.visible;
            audioPausedBeforePause = AudioListener.pause;
            selectedBeforePause = EventSystem.current != null
                ? EventSystem.current.currentSelectedGameObject : null;

            menuVisible = true;
            menuRoot.SetActive(true);
            EnsureGripButton();
            SetStatus("");
            SetButtonsInteractable(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (pauseAudio)
                AudioListener.pause = true;

            if (EventSystem.current != null && retryButton != null)
                EventSystem.current.SetSelectedGameObject(retryButton.gameObject);
        }

        // 配布したシーンでは、見出しのすぐ下にこのボタン用の空きがある。
        // キーボード操作中は、ここからカップ操作に戻せることを示す。
        private static string GripButtonLabel => CupInputMode.Keyboard ? "カップ操作に切り替え" : "持ち方を再調整";

        private void EnsureGripButton()
        {
            if (retryButton == null || titleButton == null || !gameState.OffersGripCalibration) return;
            if (gripButton != null)
            {
                var shown = gripButton.GetComponentInChildren<Text>(true);
                if (shown != null && shown.text != GripButtonLabel) shown.text = GripButtonLabel;
                return;
            }
            var retryRect = (RectTransform)retryButton.transform;
            var row = new GameObject("Calibrate Grip", typeof(RectTransform), typeof(CanvasRenderer),
                                     typeof(Image), typeof(Button));
            var rect = (RectTransform)row.transform;
            rect.SetParent(retryRect.parent, false);
            rect.anchorMin = retryRect.anchorMin;
            rect.anchorMax = retryRect.anchorMax;
            rect.pivot = retryRect.pivot;
            rect.sizeDelta = new Vector2(retryRect.sizeDelta.x, 56f);
            rect.anchoredPosition = retryRect.anchoredPosition + Vector2.up * 77f;
            var image = row.GetComponent<Image>();
            image.color = Color.white;
            gripButton = row.GetComponent<Button>();
            gripButton.targetGraphic = image;
            gripButton.colors = retryButton.colors;
            gripButton.onClick.AddListener(gameState.RecalibrateGripFromPause);

            var caption = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            caption.transform.SetParent(rect, false);
            var captionRect = (RectTransform)caption.transform;
            captionRect.anchorMin = Vector2.zero;
            captionRect.anchorMax = Vector2.one;
            captionRect.offsetMin = captionRect.offsetMax = Vector2.zero;
            var label = caption.GetComponent<Text>();
            Text sample = retryButton.GetComponentInChildren<Text>(true);
            label.font = sample != null ? sample.font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 26;
            label.color = Color.white;
            label.raycastTarget = false;
            label.alignment = TextAnchor.MiddleCenter;
            label.text = GripButtonLabel;

            var nav = retryButton.navigation;
            nav.mode = Navigation.Mode.Explicit;
            nav.selectOnUp = gripButton;
            retryButton.navigation = nav;
            nav = titleButton.navigation;
            nav.selectOnDown = gripButton;
            titleButton.navigation = nav;
            nav = gripButton.navigation;
            nav.mode = Navigation.Mode.Explicit;
            nav.selectOnUp = titleButton;
            nav.selectOnDown = retryButton;
            gripButton.navigation = nav;
        }

        private void HideMenu(bool restoreGameplayControls)
        {
            if (!menuVisible)
                return;

            menuVisible = false;
            AudioListener.pause = audioPausedBeforePause;

            if (restoreGameplayControls)
            {
                Cursor.lockState = cursorLockBeforePause;
                Cursor.visible = cursorVisibleBeforePause;
            }

            EventSystem eventSystem = EventSystem.current;
            if (eventSystem != null)
            {
                GameObject selected = eventSystem.currentSelectedGameObject;
                bool selectionBelongsToMenu = selected != null && menuRoot != null &&
                    selected.transform.IsChildOf(menuRoot.transform);
                if (selectionBelongsToMenu)
                {
                    GameObject next = restoreGameplayControls && selectedBeforePause != null &&
                        selectedBeforePause.activeInHierarchy ? selectedBeforePause : null;
                    eventSystem.SetSelectedGameObject(next);
                }
            }

            if (menuRoot != null && menuRoot != gameObject)
                menuRoot.SetActive(false);
            selectedBeforePause = null;
        }

        public void Retry()
        {
            if (!CanChangeScene())
                return;

            Scene current = SceneManager.GetActiveScene();
            if (current.buildIndex < 0 || FindEnabledScene(current.name) != current.buildIndex)
            {
                SetStatus("リトライ先のシーンを確認してください。");
                Debug.LogWarning("PauseMenuController: 現在のシーンを Build Settings に登録してください。同名のシーンが複数ある場合も開始できません。", this);
                return;
            }

            BeginTransition(false);
        }

        public void ReturnToTitle()
        {
            if (!CanChangeScene())
                return;

            string target = gameState.TitleSceneName == null ? "" : gameState.TitleSceneName.Trim();
            if (target.Length == 0)
            {
                SetStatus("タイトル画面が未設定です。");
                Debug.LogWarning("PauseMenuController: GameStateManager の Title Scene Name を設定してください。", this);
                return;
            }

            if (FindEnabledScene(target) < 0)
            {
                SetStatus("タイトル画面を読み込めません。設定を確認してください。");
                Debug.LogWarning("PauseMenuController: タイトルシーンが Build Settings にないか、同名のシーンが複数あります: " + target, this);
                return;
            }

            BeginTransition(true);
        }

        private bool CanChangeScene()
        {
            return !CupGripCalibrationView.BlocksInput && !isTransitioning && menuVisible && gameState != null &&
                gameState.State == GamePlayState.Paused;
        }

        private void BeginTransition(bool toTitle)
        {
            isTransitioning = true;
            SetButtonsInteractable(false);
            SetStatus("読み込み中…");
            Time.timeScale = 1f;
            AudioListener.pause = false;

            try
            {
                if (toTitle)
                    gameState.ReturnToTitle();
                else
                    gameState.RestartScene();
            }
            catch (Exception exception)
            {
                isTransitioning = false;
                if (gameState != null && gameState.State == GamePlayState.Paused)
                    Time.timeScale = 0f;
                AudioListener.pause = pauseAudio || audioPausedBeforePause;
                SetButtonsInteractable(true);
                SetStatus("読み込みに失敗しました。もう一度お試しください。");
                Debug.LogWarning("PauseMenuController: " + exception.Message, this);
            }
        }

        private void OnDisable()
        {
            RemoveListeners();
            if (isTransitioning)
            {
                // 移動先のシーンへ、時間停止と音声停止を持ち越しません。
                Time.timeScale = 1f;
                AudioListener.pause = false;
                if (menuRoot != null && menuRoot != gameObject)
                    menuRoot.SetActive(false);
                menuVisible = false;
                selectedBeforePause = null;
                return;
            }

            // 自分が要求したポーズだけを解除します。外部の P キーによる停止状態は維持します。
            if (requestedPause && gameState != null && gameState.State == GamePlayState.Paused)
                gameState.TogglePause();
            requestedPause = false;

            bool restoreControls = gameState == null || gameState.State == GamePlayState.Playing ||
                gameState.State == GamePlayState.Paused;
            HideMenu(restoreControls);
        }

        private void OnDestroy()
        {
            RemoveListeners();
        }

        private void RemoveListeners()
        {
            if (!listenersRegistered)
                return;
            if (retryButton != null)
                retryButton.onClick.RemoveListener(Retry);
            if (titleButton != null)
                titleButton.onClick.RemoveListener(ReturnToTitle);
            listenersRegistered = false;
        }

        private void SetStatus(string message)
        {
            if (statusText != null)
                statusText.text = message;
        }

        private void SetButtonsInteractable(bool interactable)
        {
            if (retryButton != null)
                retryButton.interactable = interactable;
            if (titleButton != null)
                titleButton.interactable = interactable;
            if (gripButton != null) gripButton.interactable = interactable;
        }

        private static int FindEnabledScene(string target)
        {
            string normalized = target.Replace('\\', '/');
            bool isPath = normalized.Contains("/");
            if (normalized.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring(0, normalized.Length - 6);

            int result = -1;
            for (int index = 0; index < SceneManager.sceneCountInBuildSettings; index++)
            {
                string path = SceneUtility.GetScenePathByBuildIndex(index);
                string candidate = isPath ? path.Substring(0, path.Length - 6) :
                    System.IO.Path.GetFileNameWithoutExtension(path);
                if (!string.Equals(candidate, normalized, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (result >= 0)
                    return -1;
                result = index;
            }
            return result;
        }
    }
}
