using System;
using System.Collections;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;
using UnityEngine.UI;

namespace CupCaper.Results
{
    /// <summary>
    /// 渡された結果を、スケールしない時間で順に表示する（数値・水量・ランク・任意で自己ベスト）。
    /// 持つのは自分の UI と専用の AudioSource だけ。ポーズ・入力・カーソル・シーン遷移はゲーム側が扱う。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ResultSequenceController : MonoBehaviour
    {
        [Header("固定のレイアウト")]
        public Image staticPlate;
        [Tooltip("3列目（チャレンジ成功数）を含むプレート。")]
        public Sprite withRefillPlate;
        [Tooltip("2列だけのプレート。")]
        public Sprite withoutRefillPlate;

        [Header("表示する値")]
        public TMP_Text waterDigits;
        public TMP_Text rankLabel;
        public TMP_Text timeValue;
        public TMP_Text spilledValue;
        public TMP_Text spilledUnit;
        [FormerlySerializedAs("refillValue")] public TMP_Text challengeValue;
        [FormerlySerializedAs("refillUnit")] public TMP_Text challengeUnit;
        public Image gaugeFill;
        public Image cupFill;
        public CanvasGroup personalBestBadge;

        [Header("ボタン")]
        public Button retryButton;
        public Button titleButton;
        public Button skipButton;
        public UnityEvent onRetry = new UnityEvent();
        public UnityEvent onTitle = new UnityEvent();
        public UnityEvent onCompleted = new UnityEvent();
        [Tooltip("決定音がシーン切り替えで途切れないよう、ボタンの処理を呼ぶ前に待つ実時間（秒）。")]
        [Range(0f, 1f)] public float actionConfirmDelay = 0.12f;

        [Header("演出の長さ（実時間・秒）")]
        [Min(0f)] public float countDuration = 1.1f;
        [Min(0f)] public float fillDuration = 0.85f;
        [Min(0f)] public float rankDuration = 0.36f;
        [Min(0f)] public float personalBestDuration = 0.48f;
        [Range(0.03f, 0.3f)] public float countTickInterval = 0.09f;

        [Header("A・Sランクの演出")]
        public bool enableRankCelebration = true;
        [Range(0f, 1.5f)] public float celebrationIntensity = 1f;
        [Tooltip("動くパーティクルとランクの拡大の代わりに、短く静かな光を使う。")]
        public bool reducedMotion;
        [Tooltip("Aランクの効果音（任意）。空欄なら同梱の音を読み込む。")]
        public AudioClip rankACelebrationClip;
        [Tooltip("Sランクの効果音（任意）。空欄なら同梱の音を読み込む。")]
        public AudioClip rankSCelebrationClip;

        [Header("チャレンジ成功によるランクアップ")]
        [Tooltip("ResultData.baseRank と rank が異なるとき、先に baseRank を表示し、スタンプとともに rank へ切り替える。")]
        public bool enableRankUpEffect = true;
        public string rankUpStampText = "RANK UP!";
        public Color rankUpColor = new Color(0.965f, 0.78f, 0.36f, 1f);
        [Tooltip("RANK UP! のスタンプが現れたときに一度だけ鳴らす効果音。スキップ時も鳴らす。")]
        public AudioClip rankUpClip;
        [Tooltip("ランクアップの効果音が鳴り終わってから、自己ベストの演出を始めるまでの間隔（秒）。")]
        [Min(0f)] public float personalBestGapAfterRankUp = 0.15f;
        [Tooltip("ランクアップの効果音の終わりを待つ最長時間（秒）。長い効果音でも結果画面が止まらないようにする。")]
        [Min(0f)] public float maxRankUpSoundWait = 3f;

        [Header("UI効果音（専用の2D音源）")]
        [Tooltip("専用の AudioSource。表示・スキップ・無効化のときに再生中の音を止める。")]
        public AudioSource uiAudioSource;
        [Range(0f, 1f)] public float soundVolume = 0.75f;
        public AudioClip countTickClip;
        public AudioClip gaugeFillClip;
        public AudioClip rankRevealClip;
        public AudioClip personalBestClip;
        public AudioClip confirmClip;
        public AudioClip skipClip;

        [Header("日本語の音声（任意）")]
        [Range(0f, 1f)] public float voiceVolume = 0.8f;
        public AudioClip arrivalVoiceClip;
        public AudioClip personalBestVoiceClip;

        public bool IsPlaying { get { return _showing && !_complete; } }
        public bool IsComplete { get { return _showing && _complete; } }

        private Coroutine _sequence;
        private Coroutine _actionCoroutine;
        private ResultData _result;
        private bool _newPersonalBest;
        private bool _showing;
        private bool _complete;
        private bool _actionInvoked;
        private int _targetPercent;
        private Button _boundRetry;
        private Button _boundTitle;
        private Button _boundSkip;
        private RankCelebrationGraphic _rankCelebration;
        private TMP_Text _rankUpStamp;
        private Color _rankBaseColor = Color.white;
        private Color _challengeBaseColor = Color.white;
        private bool _colorsCaptured;
        private bool _rankUpStampRevealed;
        private float _rankUpSoundEndsAt;

        /// <summary>今の結果で RANK UP! の効果音を鳴らした回数（0 か 1）。検証用。</summary>
        public int RankUpSoundPlaysThisResult { get; private set; }

        private void Awake()
        {
            BindButtons();
            SetActionsReady(false);
        }

        /// <summary>
        /// ゲームの最終的な値を渡して呼ぶ。isNewPersonalBest は実際の記録の仕組み、
        /// または選んだスコアの規則と正しいスコープで呼んだ PersonalBestStore.TryRecord から得る。
        /// UI は記録を書かず、ランクも決めない。
        /// </summary>
        public void Show(ResultData data, bool isNewPersonalBest)
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("Cup Caper: run the scene before playing the result sequence.", this);
                return;
            }
            CancelSequence();
            _result = Sanitize(data);
            _newPersonalBest = isNewPersonalBest;
            _targetPercent = Mathf.RoundToInt(_result.remainingFraction * 100f);
            _showing = true;
            _complete = false;
            _actionInvoked = false;
            gameObject.SetActive(true);
            enabled = true;
            if (!gameObject.activeInHierarchy)
            {
                _showing = false;
                Debug.LogWarning("Cup Caper: activate the result UI's parent before calling Show.", this);
                return;
            }
            BindButtons();
            ConfigureAudio();
            ApplyLayoutAndStatistics();
            SetActionsReady(false);
            if (skipButton != null)
            {
                skipButton.gameObject.SetActive(true);
                skipButton.interactable = true;
            }
            SetText(waterDigits, "0");
            SetWaterFill(0f);
            CaptureColors();
            SetText(rankLabel, RankUpPlays ? _result.baseRank : _result.rank);
            if (rankLabel != null)
            {
                rankLabel.gameObject.SetActive(false);
                rankLabel.rectTransform.localScale = Vector3.one;
                rankLabel.color = _rankBaseColor;
            }
            if (challengeValue != null)
            {
                challengeValue.color = _challengeBaseColor;
                challengeValue.rectTransform.localScale = Vector3.one;
            }
            HideStamp();
            _rankUpStampRevealed = false;
            _rankUpSoundEndsAt = 0f;
            RankUpSoundPlaysThisResult = 0;
            ResetBadge();
            _sequence = StartCoroutine(PlaySequence());
        }

        /// <summary>今の表示演出をすぐに終える。何度呼んでもよい。</summary>
        public void Skip()
        {
            if (!_showing || _complete)
                return;
            CancelSequence();
            ApplyFinalVisuals();
            PlaySound(skipClip);
            Complete();
        }

        public void Hide()
        {
            CancelSequence();
            _showing = false;
            _complete = false;
            SetActionsReady(false);
            gameObject.SetActive(false);
        }

        public void Retry()
        {
            if (!BeginAction())
                return;
            _actionCoroutine = StartCoroutine(InvokeActionAfterConfirm(onRetry));
        }

        public void ReturnToTitle()
        {
            if (!BeginAction())
                return;
            _actionCoroutine = StartCoroutine(InvokeActionAfterConfirm(onTitle));
        }

        private bool BeginAction()
        {
            if (!_showing || !_complete || _actionInvoked)
                return false;
            _actionInvoked = true;
            SetActionsReady(false);
            if (_rankCelebration != null)
                _rankCelebration.StopAndClear();
            PlaySound(confirmClip);
            return true;
        }

        private IEnumerator InvokeActionAfterConfirm(UnityEvent action)
        {
            // 遅延 0 の処理がゲームのコードを呼ぶ前に、コルーチンのハンドルを確保する。
            yield return null;
            float duration = Mathf.Clamp(FiniteOrZero(actionConfirmDelay), 0f, 1f);
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            _actionCoroutine = null;
            // 先にハンドルを消す。リスナーがその場で Show・Hide・シーンの読み込みを呼ぶことがある。
            if (_showing && _complete && _actionInvoked)
                action.Invoke();
        }

        private IEnumerator PlaySequence()
        {
            // 編集できる時間がすべて 0 でも、リセット後の状態を見せてハンドルを確保するため、1回待つ。
            yield return null;
            PlayVoice(arrivalVoiceClip);
            float duration = SafeDuration(countDuration);
            float elapsed = 0f;
            float nextTick = 0f;
            int previousNumber = -1;
            while (elapsed < duration)
            {
                float t = elapsed / duration;
                int number = Mathf.RoundToInt(_targetPercent * EaseOutCubic(t));
                SetText(waterDigits, number.ToString(CultureInfo.InvariantCulture));
                if (number != previousNumber && number > 0 && elapsed >= nextTick)
                {
                    PlaySound(countTickClip);
                    nextTick = elapsed + Mathf.Clamp(FiniteOrZero(countTickInterval), 0.03f, 0.3f);
                }
                previousNumber = number;
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            SetText(waterDigits, _targetPercent.ToString(CultureInfo.InvariantCulture));

            // 数値が最終値に届いてから始める。
            if (_result.remainingFraction > 0f)
                PlaySound(gaugeFillClip);
            duration = SafeDuration(fillDuration);
            elapsed = 0f;
            while (elapsed < duration)
            {
                SetWaterFill(_result.remainingFraction * Smooth(elapsed / duration));
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            SetWaterFill(_result.remainingFraction);

            if (RankUpPlays)
            {
                yield return PlayRankReveal(_result.baseRank, false);
                yield return PlayRankUp();
                // 自己ベストの効果音がランクアップの音に重ならないよう、鳴り終わるのを待つ。
                if (_newPersonalBest)
                    yield return WaitForRankUpSound();
            }
            else
            {
                yield return PlayRankReveal(_result.rank, true);
            }

            if (_newPersonalBest)
            {
                if (personalBestBadge != null)
                    personalBestBadge.gameObject.SetActive(true);
                PlaySound(personalBestClip);
                PlayVoice(personalBestVoiceClip);
                duration = SafeDuration(personalBestDuration);
                elapsed = 0f;
                while (elapsed < duration)
                {
                    float t = elapsed / duration;
                    if (personalBestBadge != null)
                    {
                        personalBestBadge.alpha = Mathf.Clamp01(t / 0.4f);
                        personalBestBadge.transform.localScale = Vector3.one * PopScale(t, 0.93f, 1.04f);
                    }
                    elapsed += Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            ApplyFinalVisuals();
            _sequence = null;
            Complete();
        }

        private bool RankUpPlays { get { return enableRankUpEffect && _result != null && _result.RankUpgraded; } }

        private IEnumerator PlayRankReveal(string shownRank, bool allowCelebration)
        {
            string rank = shownRank.ToUpperInvariant();
            bool celebrated = allowCelebration && enableRankCelebration && rankLabel != null &&
                FiniteOrZero(celebrationIntensity) > 0f && (rank == "A" || IsSRank(rank));
            bool isS = IsSRank(rank);
            float anticipation = celebrated && !reducedMotion ? (isS ? 0.18f : 0.12f) : 0f;
            float popDuration = celebrated ? (isS ? 0.55f : 0.42f) : SafeDuration(rankDuration);
            float duration = celebrated
                ? (reducedMotion ? 0.55f : Mathf.Max(SafeDuration(rankDuration), isS ? 1.4f : 1f))
                : SafeDuration(rankDuration);

            // 既存のシーンやプレハブにも、初回表示時に演出レイヤーを追加する。
            if (celebrated)
            {
                EnsureCelebrationLayer();
                if (_rankCelebration != null)
                    _rankCelebration.Play(rank, rankLabel.rectTransform, celebrationIntensity, reducedMotion);
            }

            bool revealed = false;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                if (!revealed && elapsed >= anticipation)
                {
                    RevealRank(celebrated, isS);
                    revealed = true;
                }
                if (revealed && rankLabel != null)
                {
                    float t = popDuration > 0f ? Mathf.Clamp01((elapsed - anticipation) / popDuration) : 1f;
                    float scale = reducedMotion && celebrated ? 1f :
                        PopScale(t, celebrated ? 0.55f : 0.72f, celebrated ? (isS ? 1.40f : 1.25f) : 1.14f);
                    rankLabel.rectTransform.localScale = Vector3.one * scale;
                }
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!revealed)
                RevealRank(celebrated, isS);
            if (rankLabel != null)
                rankLabel.rectTransform.localScale = Vector3.one;
        }

        // ボーナス前のランクを見せた後、チャレンジ成功数を光らせ、ランクをめくって新しいランクとスタンプを出す。
        private IEnumerator PlayRankUp()
        {
            yield return WaitReal(0.3f);

            // 1) 理由を示す：チャレンジ成功数が金色に脈打つ。
            float elapsed = 0f;
            const float pulse = 0.45f;
            while (elapsed < pulse)
            {
                float t = elapsed / pulse;
                if (challengeValue != null)
                {
                    challengeValue.rectTransform.localScale = Vector3.one * (1f + 0.45f * Mathf.Sin(t * Mathf.PI));
                    challengeValue.color = Color.Lerp(_challengeBaseColor, rankUpColor, Smooth(t * 2f));
                }
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            if (challengeValue != null)
            {
                challengeValue.rectTransform.localScale = Vector3.one;
                challengeValue.color = rankUpColor;
            }

            // 2) ランクをカードのように横に閉じる。
            if (rankLabel != null && !reducedMotion)
            {
                elapsed = 0f;
                const float close = 0.14f;
                while (elapsed < close)
                {
                    float t = elapsed / close;
                    rankLabel.rectTransform.localScale = new Vector3(1f - Smooth(t), 1f + 0.12f * t, 1f);
                    elapsed += Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            // 3) 新しいランクで開き直し、スタンプを押す。A・S の祝福はランクアップの音が鳴り終わってから出す。
            string rank = _result.rank.ToUpperInvariant();
            bool isS = IsSRank(rank);
            bool celebrated = enableRankCelebration && rankLabel != null &&
                FiniteOrZero(celebrationIntensity) > 0f && (rank == "A" || isS);
            SetText(rankLabel, _result.rank);
            PlaySound(rankRevealClip);
            NoteRankUpSound(rankRevealClip);
            EnsureStamp();

            const float open = 0.5f;
            const float duration = 0.9f;
            elapsed = 0f;
            while (elapsed < duration)
            {
                float t = Mathf.Clamp01(elapsed / open);
                if (rankLabel != null)
                {
                    float sx = reducedMotion ? 1f : PopScale(t, 0.05f, isS ? 1.4f : 1.28f);
                    float sy = reducedMotion ? 1f : PopScale(t, 1.1f, isS ? 1.4f : 1.28f);
                    rankLabel.rectTransform.localScale = new Vector3(sx, sy, 1f);
                    // 金色に光ってから元の色へ戻す。
                    rankLabel.color = Color.Lerp(rankUpColor, _rankBaseColor, Smooth((elapsed - 0.25f) / 0.6f));
                }
                if (_rankUpStamp != null)
                {
                    float st = Mathf.Clamp01((elapsed - 0.12f) / 0.22f);
                    if (elapsed >= 0.12f)
                        RevealStamp();
                    _rankUpStamp.alpha = st;
                    _rankUpStamp.rectTransform.localScale = Vector3.one * (reducedMotion ? 1f : Mathf.Lerp(2.3f, 1f, EaseOutCubic(st)));
                }
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            if (rankLabel != null)
            {
                rankLabel.rectTransform.localScale = Vector3.one;
                rankLabel.color = _rankBaseColor;
            }
            ShowStampFinal();

            // 4) ランクアップの音が鳴り終わってから、新しいランクの祝福（光・粒子・効果音）を出す。
            if (celebrated)
            {
                yield return WaitForRankUpSound();
                yield return PlayRankReveal(_result.rank, true);
            }
        }

        // S と、S でさらに昇格した S+ を同じ最上位の演出で扱う。
        private static bool IsSRank(string upperRank) => upperRank == "S" || upperRank == "S+";

        private static IEnumerator WaitReal(float seconds)
        {
            float elapsed = 0f;
            while (elapsed < seconds)
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        private void CaptureColors()
        {
            if (_colorsCaptured)
                return;
            _colorsCaptured = true;
            if (rankLabel != null) _rankBaseColor = rankLabel.color;
            if (challengeValue != null) _challengeBaseColor = challengeValue.color;
        }

        // ランク表示の右上に「RANK UP!」を置く。既存のシーンやプレハブにも初回に追加する。
        private void EnsureStamp()
        {
            if (rankLabel == null)
                return;
            if (_rankUpStamp == null)
            {
                var stampObject = new GameObject("Rank Up Stamp", typeof(RectTransform));
                stampObject.layer = rankLabel.gameObject.layer;
                stampObject.transform.SetParent(rankLabel.transform.parent, false);
                _rankUpStamp = stampObject.AddComponent<TextMeshProUGUI>();
                _rankUpStamp.font = rankLabel.font;
                _rankUpStamp.fontSize = 40f;
                _rankUpStamp.fontStyle = FontStyles.Bold | FontStyles.Italic;
                _rankUpStamp.alignment = TextAlignmentOptions.Center;
                _rankUpStamp.enableWordWrapping = false;
                _rankUpStamp.raycastTarget = false;
            }
            RectTransform label = rankLabel.rectTransform;
            RectTransform rect = _rankUpStamp.rectTransform;
            rect.anchorMin = label.anchorMin;
            rect.anchorMax = label.anchorMax;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(220f, 60f);
            // ランク文字の右上。「残った水」の仕切り線（x≈893）に掛からない位置。
            // 「S+」のように2文字のランクでは、右側の文字に重ならないよう少し上げる。
            float lift = rankLabel.text != null && rankLabel.text.Trim().Length > 1 ? 40f : 0f;
            rect.anchoredPosition = label.anchoredPosition + new Vector2(190f, 70f + lift);
            rect.localRotation = Quaternion.Euler(0f, 0f, 9f);
            rect.localScale = Vector3.one;
            rect.SetAsLastSibling();
            _rankUpStamp.text = rankUpStampText;
            _rankUpStamp.color = rankUpColor;
            _rankUpStamp.alpha = 0f;
            _rankUpStamp.gameObject.SetActive(false);
        }

        private void ShowStampFinal()
        {
            if (_rankUpStamp == null)
                return;
            RevealStamp();
            _rankUpStamp.alpha = 1f;
            _rankUpStamp.rectTransform.localScale = Vector3.one;
        }

        // スタンプが初めて現れたフレームで、結果1回につき1度だけ効果音を鳴らす（スキップで現れた場合も同じ）。
        private void RevealStamp()
        {
            if (_rankUpStamp == null)
                return;
            _rankUpStamp.gameObject.SetActive(true);
            if (_rankUpStampRevealed)
                return;
            _rankUpStampRevealed = true;
            if (rankUpClip != null && uiAudioSource != null)
            {
                PlaySound(rankUpClip);
                NoteRankUpSound(rankUpClip);
                RankUpSoundPlaysThisResult++;
            }
        }

        private void NoteRankUpSound(AudioClip clip)
        {
            if (clip == null || uiAudioSource == null)
                return;
            _rankUpSoundEndsAt = Mathf.Max(_rankUpSoundEndsAt, Time.realtimeSinceStartup + clip.length);
        }

        private IEnumerator WaitForRankUpSound()
        {
            float now = Time.realtimeSinceStartup;
            float wait = Mathf.Min(_rankUpSoundEndsAt - now, FiniteOrZero(maxRankUpSoundWait));
            wait += FiniteOrZero(personalBestGapAfterRankUp);
            if (wait > 0f)
                yield return WaitReal(wait);
        }

        private void HideStamp()
        {
            if (_rankUpStamp != null)
                _rankUpStamp.gameObject.SetActive(false);
        }

        private void RevealRank(bool celebrated, bool isS)
        {
            if (rankLabel != null)
                rankLabel.gameObject.SetActive(true);
            AudioClip clip = celebrated ? (isS ? rankSCelebrationClip : rankACelebrationClip) : null;
            AudioClip played = clip != null ? clip : rankRevealClip;
            PlaySound(played);
            // ランクアップの後に祝福を出す場合も、自己ベストの効果音はこの音が終わるまで待つ。
            if (RankUpPlays) NoteRankUpSound(played);
        }

        private void EnsureCelebrationLayer()
        {
            if (rankLabel == null)
                return;
            Transform parent = rankLabel.transform.parent;
            if (parent == null)
                return;
            if (_rankCelebration == null)
            {
                var effectObject = new GameObject("Rank Celebration", typeof(RectTransform),
                    typeof(CanvasRenderer), typeof(RankCelebrationGraphic));
                effectObject.layer = parent.gameObject.layer;
                effectObject.transform.SetParent(parent, false);
                _rankCelebration = effectObject.GetComponent<RankCelebrationGraphic>();
            }
            RectTransform rect = _rankCelebration.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
            rect.SetAsFirstSibling();
            _rankCelebration.raycastTarget = false;
            _rankCelebration.gameObject.SetActive(true);
        }

        private void Complete()
        {
            if (!_showing || _complete)
                return;
            _complete = true;
            SetActionsReady(true);
            if (skipButton != null)
            {
                skipButton.interactable = false;
                skipButton.gameObject.SetActive(false);
            }
            // イベントを呼ぶ前に状態を確定させる。リスナーがすぐ Show や Hide を呼ぶことがある。
            onCompleted.Invoke();
        }

        private void ApplyFinalVisuals()
        {
            if (_result == null)
                return;
            SetText(waterDigits, _targetPercent.ToString(CultureInfo.InvariantCulture));
            SetWaterFill(_result.remainingFraction);
            SetText(rankLabel, _result.rank);
            if (rankLabel != null)
            {
                rankLabel.gameObject.SetActive(true);
                rankLabel.rectTransform.localScale = Vector3.one;
                rankLabel.color = _rankBaseColor;
            }
            if (RankUpPlays)
            {
                if (challengeValue != null)
                {
                    challengeValue.rectTransform.localScale = Vector3.one;
                    challengeValue.color = rankUpColor;
                }
                EnsureStamp();
                ShowStampFinal();
            }
            if (personalBestBadge != null)
            {
                personalBestBadge.gameObject.SetActive(_newPersonalBest);
                personalBestBadge.alpha = _newPersonalBest ? 1f : 0f;
                personalBestBadge.transform.localScale = Vector3.one;
                personalBestBadge.interactable = false;
                personalBestBadge.blocksRaycasts = false;
            }
        }

        private void ApplyLayoutAndStatistics()
        {
            bool withRefill = _result.showChallengeCount;
            if (staticPlate != null)
            {
                Sprite desired = withRefill ? withRefillPlate : withoutRefillPlate;
                if (desired != null)
                    staticPlate.sprite = desired;
            }
            Position(timeValue, withRefill ? 520f : 630f, 818f);
            Position(spilledValue, withRefill ? 929f : 1259f, 818f);
            Position(spilledUnit, withRefill ? 1032f : 1362f, 825f);
            Position(challengeValue, 1378f, 818f);
            Position(challengeUnit, 1428f, 826f);
            int seconds = Mathf.FloorToInt(_result.clearTimeSeconds);
            SetText(timeValue, (seconds / 60).ToString("00", CultureInfo.InvariantCulture) + ":" +
                               (seconds % 60).ToString("00", CultureInfo.InvariantCulture));
            SetText(spilledValue, Mathf.RoundToInt(_result.spilledPercent).ToString(CultureInfo.InvariantCulture));
            SetText(spilledUnit, "%");
            SetText(challengeValue, _result.challengeSuccessCount.ToString(CultureInfo.InvariantCulture));
            SetText(challengeUnit, "回");
            if (challengeValue != null)
                challengeValue.gameObject.SetActive(withRefill);
            if (challengeUnit != null)
                challengeUnit.gameObject.SetActive(withRefill);
        }

        private void SetWaterFill(float amount)
        {
            amount = Mathf.Clamp01(amount);
            if (gaugeFill != null)
                gaugeFill.fillAmount = amount;
            if (cupFill != null)
                cupFill.fillAmount = amount;
        }

        private void ResetBadge()
        {
            if (personalBestBadge == null)
                return;
            personalBestBadge.alpha = 0f;
            personalBestBadge.interactable = false;
            personalBestBadge.blocksRaycasts = false;
            personalBestBadge.transform.localScale = Vector3.one;
            personalBestBadge.gameObject.SetActive(false);
        }

        private void ConfigureAudio()
        {
            if (enableRankCelebration)
            {
                if (rankACelebrationClip == null)
                    rankACelebrationClip = Resources.Load<AudioClip>("CupCaperResults/RankA");
                if (rankSCelebrationClip == null)
                    rankSCelebrationClip = Resources.Load<AudioClip>("CupCaperResults/RankS");
            }
            if (uiAudioSource == null)
                return;
            uiAudioSource.playOnAwake = false;
            uiAudioSource.loop = false;
            uiAudioSource.spatialBlend = 0f;
            uiAudioSource.pitch = 1f;
            // この音源の設定だけを変え、AudioListener.pause やゲームの時間は変えない。
            uiAudioSource.ignoreListenerPause = true;
        }

        private void PlaySound(AudioClip clip)
        {
            if (clip != null && uiAudioSource != null)
                uiAudioSource.PlayOneShot(clip, Mathf.Clamp01(FiniteOrZero(soundVolume)));
        }

        private void PlayVoice(AudioClip clip)
        {
            if (clip != null && uiAudioSource != null)
                uiAudioSource.PlayOneShot(clip, Mathf.Clamp01(FiniteOrZero(voiceVolume)));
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

        private void SetActionsReady(bool ready)
        {
            if (retryButton != null) retryButton.interactable = ready;
            if (titleButton != null) titleButton.interactable = ready;
        }

        private void CancelSequence()
        {
            if (_rankCelebration != null)
                _rankCelebration.StopAndClear();
            if (_sequence != null)
                StopCoroutine(_sequence);
            _sequence = null;
            if (_actionCoroutine != null)
                StopCoroutine(_actionCoroutine);
            _actionCoroutine = null;
            if (uiAudioSource != null)
                uiAudioSource.Stop();
        }

        private void OnDisable()
        {
            CancelSequence();
            _showing = false;
            _complete = false;
            SetActionsReady(false);
            UnbindButtons();
        }

        private static ResultData Sanitize(ResultData data)
        {
            data = data ?? new ResultData();
            return new ResultData
            {
                rank = string.IsNullOrWhiteSpace(data.rank) ? "—" : data.rank.Trim(),
                baseRank = string.IsNullOrWhiteSpace(data.baseRank) ? "" : data.baseRank.Trim(),
                remainingFraction = Mathf.Clamp01(FiniteOrZero(data.remainingFraction)),
                clearTimeSeconds = Mathf.Clamp(FiniteOrZero(data.clearTimeSeconds), 0f, 599999f),
                spilledPercent = Mathf.Clamp(FiniteOrZero(data.spilledPercent), 0f, 9999f),
                challengeSuccessCount = Mathf.Clamp(data.challengeSuccessCount, 0, 9999),
                showChallengeCount = data.showChallengeCount
            };
        }

        private static void Position(TMP_Text text, float x, float y)
        {
            if (text == null)
                return;
            RectTransform rect = text.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(x, -y);
        }

        private static void SetText(TMP_Text text, string value)
        {
            if (text != null)
                text.text = value;
        }

        private static float FiniteOrZero(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
        }

        private static float SafeDuration(float value)
        {
            return Mathf.Max(0f, FiniteOrZero(value));
        }

        private static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        private static float EaseOutCubic(float t)
        {
            t = 1f - Mathf.Clamp01(t);
            return 1f - t * t * t;
        }

        private static float PopScale(float t, float start, float overshoot)
        {
            return t < 0.55f
                ? Mathf.Lerp(start, overshoot, EaseOutCubic(t / 0.55f))
                : Mathf.Lerp(overshoot, 1f, Smooth((t - 0.55f) / 0.45f));
        }
    }
}
