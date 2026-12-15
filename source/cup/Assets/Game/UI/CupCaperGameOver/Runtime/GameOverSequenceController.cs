using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace CupCaper.GameOverUI
{
    /// <summary>
    /// 3.2 秒のゲームオーバー演出（スケールしない時間で動く）。
    /// ポーズ・カーソル・入力・シーン名・ゲームの水量は変えない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GameOverSequenceController : MonoBehaviour
    {
        [Header("画面の画像とグループ")]
        public CanvasGroup titleGroup;
        public CanvasGroup subtitleGroup;
        public CanvasGroup buttonsGroup;
        public RectTransform cupPivot;
        public Image cupOutline;
        public Image dimmer;
        public CupSpillGraphic spillGraphic;
        [Range(0f, 1f)] public float dimmerOpacity = 0.4f;

        [Header("ボタン")]
        public Button retryButton;
        public Button titleButton;
        public Button skipButton;
        public UnityEvent onRetry = new UnityEvent();
        public UnityEvent onTitle = new UnityEvent();
        public UnityEvent onCompleted = new UnityEvent();
        [Range(0f, 1f)] public float actionConfirmDelay = 0.12f;

        [Header("UI効果音の専用2D音源")]
        public AudioSource uiAudioSource;
        [Range(0f, 1f)] public float soundVolume = 0.75f;
        public AudioClip revealClip;
        public AudioClip pourClip;
        public AudioClip lastDropsClip;
        public AudioClip confirmClip;
        public AudioClip skipClip;

        public const float SequenceDuration = 3.2f;
        public bool IsPlaying { get { return _showing && !_complete; } }
        public bool IsComplete { get { return _showing && _complete; } }

        private Coroutine _sequence;
        private Coroutine _actionCoroutine;
        private Button _boundRetry;
        private Button _boundTitle;
        private Button _boundSkip;
        private float _visualFill;
        private bool _showing;
        private bool _complete;
        private bool _actionInvoked;

        private void Awake()
        {
            BindButtons();
            SetActionsReady(false);
        }

        /// <summary>
        /// 演出を始める。既定の 0.72 は見た目用で、ゲームの水量を復元した値ではない。
        /// 0 なら最初から空のカップを示し、水・注ぐ音・流れ・しずくは作らない。
        /// </summary>
        public void Show(float visualStartingFill = 0.72f)
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("Cup Caper: enter Play mode to play the Game Over sequence.", this);
                return;
            }
            CancelWork();
            _visualFill = Mathf.Clamp01(Finite(visualStartingFill));
            _showing = true;
            _complete = false;
            _actionInvoked = false;
            gameObject.SetActive(true);
            enabled = true;
            if (!gameObject.activeInHierarchy)
            {
                _showing = false;
                Debug.LogWarning("Cup Caper: activate the Game Over UI parent before calling Show.", this);
                return;
            }
            BindButtons();
            ConfigureAudio();
            SetActionsReady(false);
            if (skipButton != null)
            {
                skipButton.gameObject.SetActive(true);
                skipButton.interactable = true;
            }
            ApplyVisual(0f);
            _sequence = StartCoroutine(PlaySequence());
        }

        public void Skip()
        {
            if (!_showing || _complete) return;
            CancelWork();
            ApplyVisual(SequenceDuration);
            PlaySound(skipClip);
            Complete();
        }

        public void Hide()
        {
            CancelWork();
            _showing = false;
            _complete = false;
            SetActionsReady(false);
            gameObject.SetActive(false);
        }

        public void Retry()
        {
            QueueAction(onRetry);
        }

        public void ReturnToTitle()
        {
            QueueAction(onTitle);
        }

        private IEnumerator PlaySequence()
        {
            // イベントが動く前に、リセット用の1フレームを置き、コルーチンのハンドルを確保する。
            yield return null;
            PlaySound(revealClip);
            float elapsed = 0f;
            float pourStart = spillGraphic != null ? spillGraphic.SpillStartTime : 0.74f;
            bool poured = false;
            bool dropped = false;
            while (elapsed < SequenceDuration)
            {
                ApplyVisual(elapsed);
                if (!poured && elapsed >= pourStart)
                {
                    poured = true;
                    if (_visualFill > 0f) PlaySound(pourClip);
                }
                if (!dropped && elapsed >= 2.05f)
                {
                    dropped = true;
                    if (_visualFill > 0f) PlaySound(lastDropsClip);
                }
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            ApplyVisual(SequenceDuration);
            _sequence = null;
            Complete();
        }

        private void ApplyVisual(float time)
        {
            // CupSpillGraphic と共通の時間割（実時間の秒）：
            // 0〜0.4 タイトル表示、0.45〜1 傾き 0→68°、1〜2.05 傾き 68→105°
            // 注ぎ始めは水量で決まる（水量 0.72 で約 0.726）。離れた流れが 1.6〜2.5 に落ち、小さなしずくは 2.56 まで
            // 2.35〜2.95 立ち直り、2.8〜3.1 ボタン表示、3.2 完了
            float titleProgress = CupSpillGraphic.SmoothRange(0f, 0.4f, time);
            if (titleGroup != null)
            {
                titleGroup.alpha = titleProgress;
                float phase = Mathf.Clamp01(time / 0.4f);
                float scale = phase < 0.65f
                    ? Mathf.Lerp(0.94f, 1.025f, CupSpillGraphic.SmoothRange(0f, 0.65f, phase))
                    : Mathf.Lerp(1.025f, 1f, CupSpillGraphic.SmoothRange(0.65f, 1f, phase));
                titleGroup.transform.localScale = Vector3.one * scale;
                titleGroup.blocksRaycasts = false;
                titleGroup.interactable = false;
            }
            if (subtitleGroup != null)
            {
                subtitleGroup.alpha = CupSpillGraphic.SmoothRange(0.35f, 0.7f, time);
                subtitleGroup.blocksRaycasts = false;
                subtitleGroup.interactable = false;
            }
            if (dimmer != null)
            {
                Color tint = dimmer.color;
                tint.a = Mathf.Clamp01(Finite(dimmerOpacity)) * CupSpillGraphic.SmoothRange(0f, 0.25f, time);
                dimmer.color = tint;
            }
            if (cupPivot != null)
                cupPivot.localRotation = Quaternion.Euler(0f, 0f, -CupSpillGraphic.TiltDegrees(time));
            if (cupOutline != null)
                cupOutline.enabled = true;
            if (spillGraphic != null)
                spillGraphic.SetVisual(time, _visualFill);
            if (buttonsGroup != null)
                buttonsGroup.alpha = CupSpillGraphic.SmoothRange(2.8f, 3.1f, time);
        }

        private void Complete()
        {
            if (!_showing || _complete) return;
            _complete = true;
            SetActionsReady(true);
            if (skipButton != null)
            {
                skipButton.interactable = false;
                skipButton.gameObject.SetActive(false);
            }
            onCompleted.Invoke();
        }

        private void QueueAction(UnityEvent action)
        {
            if (!_showing || !_complete || _actionInvoked) return;
            _actionInvoked = true;
            SetActionsReady(false);
            PlaySound(confirmClip);
            _actionCoroutine = StartCoroutine(InvokeAfterConfirm(action));
        }

        private IEnumerator InvokeAfterConfirm(UnityEvent action)
        {
            yield return null;
            float wait = Mathf.Clamp(Finite(actionConfirmDelay), 0f, 1f);
            float elapsed = 0f;
            while (elapsed < wait)
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            _actionCoroutine = null;
            if (_showing && _complete && _actionInvoked)
                action.Invoke();
        }

        private void SetActionsReady(bool ready)
        {
            if (retryButton != null) retryButton.interactable = ready;
            if (titleButton != null) titleButton.interactable = ready;
            if (buttonsGroup != null)
            {
                buttonsGroup.interactable = ready;
                buttonsGroup.blocksRaycasts = ready;
            }
        }

        private void ConfigureAudio()
        {
            if (uiAudioSource == null) return;
            uiAudioSource.playOnAwake = false;
            uiAudioSource.loop = false;
            uiAudioSource.spatialBlend = 0f;
            uiAudioSource.pitch = 1f;
            uiAudioSource.ignoreListenerPause = true;
        }

        private void PlaySound(AudioClip clip)
        {
            if (uiAudioSource != null && clip != null)
                uiAudioSource.PlayOneShot(clip, Mathf.Clamp01(Finite(soundVolume)));
        }

        private void BindButtons()
        {
            UnbindButtons();
            _boundRetry = retryButton;
            _boundTitle = titleButton;
            _boundSkip = skipButton;
            if (_boundRetry != null) _boundRetry.onClick.AddListener(Retry);
            if (_boundTitle != null) _boundTitle.onClick.AddListener(ReturnToTitle);
            if (_boundSkip != null) _boundSkip.onClick.AddListener(Skip);
        }

        private void UnbindButtons()
        {
            if (_boundRetry != null) _boundRetry.onClick.RemoveListener(Retry);
            if (_boundTitle != null) _boundTitle.onClick.RemoveListener(ReturnToTitle);
            if (_boundSkip != null) _boundSkip.onClick.RemoveListener(Skip);
            _boundRetry = null;
            _boundTitle = null;
            _boundSkip = null;
        }

        private void CancelWork()
        {
            if (_sequence != null) StopCoroutine(_sequence);
            if (_actionCoroutine != null) StopCoroutine(_actionCoroutine);
            _sequence = null;
            _actionCoroutine = null;
            if (uiAudioSource != null) uiAudioSource.Stop();
        }

        private void OnDisable()
        {
            CancelWork();
            _showing = false;
            _complete = false;
            SetActionsReady(false);
            UnbindButtons();
        }

        private static float Finite(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
        }
    }
}
