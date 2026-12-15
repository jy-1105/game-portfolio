using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CupCaper.LoadingUI
{
    /// <summary>
    /// 読み込み中の表示だけを担当する。処理の開始・キーボードとデバイスの入力のロック・ステージの準備完了の通知は遷移側が行う。
    /// この画面を表示し、1フレーム待ってから重い処理を始める。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CupLoadingOverlay : MonoBehaviour
    {
        public static CupLoadingOverlay Instance { get; private set; }

        [Header("生成した画面要素の参照")]
        public CanvasGroup group;
        public TMP_Text stageLabel, statusLabel, progressLabel, hintLabel;
        public Image progressFill;
        public RectTransform indeterminatePulse, cupRoot, waterRect;
        public GameObject progressTrack;
        public CupPourStreamGraphic pourStream;

        [Header("シーンをまたいで残す専用のルートCanvas")]
        public bool persistAcrossScenes = true;
        [SerializeField, Min(0f)] float fadeOutSeconds = 0.18f;

        public bool IsVisible { get; private set; }

        const string DefaultHint = "ひと息ついて、次の一歩へ。";
        int generation;
        float elapsed;
        bool indeterminate, hasError, completing, duplicate;
        Quaternion cupRestRotation = Quaternion.identity;

        void Awake()
        {
            if (!group) group = GetComponent<CanvasGroup>();
            if (Instance && Instance != this)
            {
                // 重複は安全に隠すだけで、知らない UI の階層は破棄しない。
                duplicate = true;
                SetVisibility(0f, false);
                enabled = false;
                Destroy(this);
                return;
            }

            Instance = this;
            if (cupRoot) cupRestRotation = cupRoot.localRotation;
            HideImmediate();

            if (persistAcrossScenes)
            {
                if (transform.parent == null) DontDestroyOnLoad(gameObject);
                else Debug.LogWarning("CupLoadingOverlay must be on its own root Canvas to persist across scene changes. It was not detached or made persistent.", this);
            }
        }

        /// <summary>すぐに表示する。false ならすでに使用中か、無効な状態。</summary>
        public bool TryShow(string stageName)
        {
            if (duplicate || !isActiveAndEnabled || IsVisible) return false;
            if (!group)
            {
                Debug.LogError("CupLoadingOverlay requires its CanvasGroup reference.", this);
                return false;
            }

            ++generation;
            elapsed = 0f;
            hasError = completing = false;
            IsVisible = true;
            if (stageLabel) stageLabel.text = stageName ?? "";
            if (hintLabel) hintLabel.text = DefaultHint;
            SetVisibility(1f, true);
            if (pourStream)
            {
                pourStream.gameObject.SetActive(true);
                pourStream.SetAnimationTime(0f);
            }
            SetIndeterminate();
            UpdateCupPose();
            return true;
        }

        /// <summary>
        /// 遷移側から実際の進み具合を受け取る。1 になっても読み込み完了ではなく、有効化とステージの初期化が残っていることがある。
        /// </summary>
        public void SetProgress(float normalized)
        {
            if (!CanUpdate() || float.IsNaN(normalized) || float.IsInfinity(normalized)) return;
            float value = Mathf.Clamp01(normalized);
            indeterminate = false;
            if (progressTrack) progressTrack.SetActive(true);
            if (indeterminatePulse) indeterminatePulse.gameObject.SetActive(false);
            if (progressFill)
            {
                progressFill.gameObject.SetActive(true);
                progressFill.fillAmount = value;
            }
            if (progressLabel) progressLabel.text = Mathf.FloorToInt(value * 100f) + "%";
            if (statusLabel) statusLabel.text = "読み込み中…";
        }

        /// <summary>全体の量が分からない間は、割合を作り出さない。</summary>
        public void SetIndeterminate(string status = null)
        {
            if (!CanUpdate()) return;
            indeterminate = true;
            if (progressTrack) progressTrack.SetActive(true);
            if (progressFill) progressFill.gameObject.SetActive(false);
            if (indeterminatePulse) indeterminatePulse.gameObject.SetActive(true);
            if (progressLabel) progressLabel.text = "";
            if (statusLabel) statusLabel.text = string.IsNullOrWhiteSpace(status) ? "読み込み中…" : status;
        }

        /// <summary>長さの分からないシーンの有効化や初期化の間に使う。</summary>
        public void ShowPreparing() { SetIndeterminate("準備しています…"); }

        /// <summary>
        /// エラーを表示したままにする。HideImmediate の前に、遷移側が自分の処理を解決・中止して使えるメニューに戻す。
        /// ここでは非同期の処理を取り消さない。
        /// </summary>
        public void ShowError(string message)
        {
            if (!IsVisible || duplicate) return;
            ++generation;  // 進行中の完了フェードを無効にする
            hasError = true;
            completing = indeterminate = false;
            SetVisibility(1f, true);
            if (statusLabel) statusLabel.text = "読み込みに失敗しました";
            if (hintLabel) hintLabel.text = string.IsNullOrWhiteSpace(message) ? "ステージを開けませんでした。" : message;
            if (progressLabel) progressLabel.text = "";
            if (progressTrack) progressTrack.SetActive(false);
            if (pourStream) pourStream.gameObject.SetActive(false);
            elapsed = 0f;
            UpdateCupPose();
        }

        /// <summary>ステージが遊べる状態になってから、StartCoroutine か yield return で呼ぶ。</summary>
        public IEnumerator CompleteAndHide()
        {
            if (!IsVisible || completing || hasError || duplicate) yield break;
            int ticket = generation;
            SetProgress(1f);
            completing = true;
            if (statusLabel) statusLabel.text = "準備ができました";

            float duration = Mathf.Max(0f, fadeOutSeconds);
            float time = 0f;
            while (time < duration)
            {
                if (ticket != generation || !IsVisible) yield break;
                time += Time.unscaledDeltaTime;
                if (group) group.alpha = 1f - Mathf.Clamp01(time / duration);
                yield return null;
            }
            if (ticket == generation && IsVisible) HideImmediate();
        }

        public void HideImmediate()
        {
            ++generation;
            IsVisible = false;
            completing = hasError = indeterminate = false;
            SetVisibility(0f, false);
            elapsed = 0f;
            UpdateCupPose();
        }

        void Update()
        {
            if (!IsVisible || hasError || duplicate) return;
            elapsed += Time.unscaledDeltaTime;
            UpdateCupPose();
            if (pourStream) pourStream.SetAnimationTime(elapsed);

            if (indeterminate && indeterminatePulse)
            {
                RectTransform track = indeterminatePulse.parent as RectTransform;
                float width = track ? track.rect.width : 520f;
                float travel = Mathf.Max(0f, width - indeterminatePulse.rect.width);
                Vector2 position = indeterminatePulse.anchoredPosition;
                position.x = Mathf.PingPong(elapsed * 0.55f, 1f) * travel;
                indeterminatePulse.anchoredPosition = position;
            }
        }

        bool CanUpdate() { return IsVisible && !hasError && !completing && !duplicate; }

        void UpdateCupPose()
        {
            if (cupRoot) cupRoot.localRotation = cupRestRotation * Quaternion.Euler(0f, 0f, Mathf.Sin(elapsed * 1.1f) * 0.8f);
            if (waterRect)
            {
                // カップのマスクは回るが、大きな水の四角は画面上で水平のまま。
                Quaternion inverse = cupRoot ? Quaternion.Inverse(cupRoot.localRotation) : Quaternion.identity;
                waterRect.localRotation = inverse;
                Vector3 surface = inverse * new Vector3(0f, 40f + Mathf.Sin(elapsed * 1.7f) * 1.2f, 0f);
                waterRect.anchoredPosition = new Vector2(surface.x, surface.y);
            }
        }

        void SetVisibility(float alpha, bool blocks)
        {
            if (!group) return;
            group.alpha = alpha;
            group.blocksRaycasts = blocks;
            group.interactable = blocks;
        }

        void OnDisable() { HideImmediate(); }
        void OnDestroy() { if (Instance == this) Instance = null; }
    }
}
