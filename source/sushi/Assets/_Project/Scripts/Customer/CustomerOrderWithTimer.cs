using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 客に渡された寿司の判定結果。
/// </summary>
public enum DeliveryResult
{
    Rejected, // 注文受付外。投げた寿司とスコアはそのまま。
    Correct,
    Wrong,
}

/// <summary>
/// 着席を合図に注文を開始し、正しい寿司が届くか制限時間が切れると次の注文に移る。
/// 誤配膳は減点して同じ注文を続けるため、制限時間内なら正しい寿司を届け直せる。
/// </summary>
[RequireComponent(typeof(CustomerSitting))]
public class CustomerOrderWithTimer : MonoBehaviour
{
    private enum State
    {
        Idle,     // 着席前
        Ordering,
        Waiting,  // 次の注文までの待機時間
    }

    [Header("注文")]
    [SerializeField] private SushiOrderData[] possibleOrders;
    [Tooltip("1注文の制限時間（秒）")]
    [Min(1f)] [SerializeField] private float timeLimit = 45f;
    [Tooltip("正解・タイムアウトから次の注文までの秒数")]
    [Min(0f)] [SerializeField] private float nextOrderDelay = 1f;
    [SerializeField] private CustomerOrderView orderView;

    [Header("スコア")]
    [Min(0)] [SerializeField] private int correctScore = 100;
    [FormerlySerializedAs("wrongScore")]
    [Min(0)] [SerializeField] private int wrongPenalty = 10;
    [FormerlySerializedAs("timeoutScore")]
    [Min(0)] [SerializeField] private int timeoutPenalty = 10;

    [Header("リアクション")]
    [SerializeField] private GameObject correctEffect;
    [SerializeField] private GameObject wrongEffect;
    [SerializeField] private AudioClip[] correctSounds;
    [SerializeField] private AudioClip[] wrongSounds;
    [SerializeField] private AudioClip[] timeoutSounds;
    [SerializeField] private Animator animator;
    [SerializeField] private string correctTrigger = "Happy";
    [SerializeField] private string wrongTrigger = "Sad";
    [Tooltip("エフェクトを出す位置（客の足元からのずれ）")]
    [SerializeField] private Vector3 effectSpawnOffset = new Vector3(0f, 2f, 0f);
    [SerializeField] private float effectLifetime = 2f;
    [Tooltip("未設定なら同じオブジェクトのAudioSourceを使う")]
    [SerializeField] private AudioSource audioSource;

    private CustomerSitting sitting;
    private int correctTriggerHash;
    private int wrongTriggerHash;
    private State state = State.Idle;
    private SushiOrderData currentOrder;
    private GameTimer timer;
    private double orderDeadline;
    private double nextOrderTime;

    public bool IsOrdering => state == State.Ordering && timer != null && timer.CanPlay
        && timer.CurrentTime < orderDeadline;

    /// <summary>注文中の寿司の種類。着席前は注文が未設定なので、IsOrdering を確認してから読む。</summary>
    public SushiKind OrderedKind => currentOrder.kind;

    private void Awake()
    {
        sitting = GetComponent<CustomerSitting>();
        if (audioSource == null) audioSource = GetComponent<AudioSource>();
        correctTriggerHash = Animator.StringToHash(correctTrigger);
        wrongTriggerHash = Animator.StringToHash(wrongTrigger);
    }

    private void OnEnable()
    {
        if (possibleOrders == null || possibleOrders.Length == 0
            || System.Array.Exists(possibleOrders, order => order == null))
        {
            Debug.LogError($"[{nameof(CustomerOrderWithTimer)}] 注文候補に未設定の項目があります。", this);
            enabled = false;
            return;
        }

        sitting.Seated += StartNewOrder;
        if (timer != null) timer.TimeAdvanced += AdvanceOrder;
    }

    private void OnDisable()
    {
        sitting.Seated -= StartNewOrder;
        if (timer != null) timer.TimeAdvanced -= AdvanceOrder;
    }

    private void AdvanceOrder(double now)
    {
        if (state == State.Ordering)
        {
            float remaining = (float)System.Math.Max(0d, orderDeadline - now);
            orderView.SetRemainingTime(remaining, timeLimit);

            // 同時ならゲーム終了を優先する。1フレーム内でも期限が早い注文だけを減点する。
            if (orderDeadline < timer.EndTime && now >= orderDeadline) Timeout();
        }
        else if (state == State.Waiting && now >= nextOrderTime && timer.CanPlay)
        {
            StartNewOrder();
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        var sushi = other.GetComponentInParent<SushiThrowable>();
        if (sushi != null) sushi.TryDeliverTo(this, other.transform.position);
    }

    /// <summary>
    /// 注文の受付状況とネタの種類から、受け取り拒否・正解・誤配膳を呼び出し元に返す。
    /// 正解と誤配膳では、得点と客のリアクションもここで済ませる。
    /// </summary>
    public DeliveryResult ReceiveSushi(SushiKind kind)
    {
        if (!isActiveAndEnabled || !IsOrdering) return DeliveryResult.Rejected;

        if (kind == currentOrder.kind)
        {
            double deliveredAt = timer.CurrentTime;
            double orderStartedAt = orderDeadline - timeLimit;
            float serviceSeconds = Mathf.Clamp((float)(deliveredAt - orderStartedAt), 0f, timeLimit);
            FinishOrder();
            ScoreManager.Instance.RegisterCorrectAt(correctScore, serviceSeconds, deliveredAt);
            PlayReaction(correctEffect, correctSounds, correctTriggerHash);
            return DeliveryResult.Correct;
        }

        ScoreManager.Instance.RegisterWrong(wrongPenalty);
        PlayReaction(wrongEffect, wrongSounds, wrongTriggerHash);
        return DeliveryResult.Wrong;
    }

    private void StartNewOrder()
    {
        if (timer == null)
        {
            timer = GameTimer.Instance;
            if (timer == null) return;
            timer.TimeAdvanced += AdvanceOrder;
        }
        if (!timer.CanPlay) return;

        currentOrder = possibleOrders[Random.Range(0, possibleOrders.Length)];
        orderDeadline = timer.CurrentTime + timeLimit;
        state = State.Ordering;

        orderView.Show(currentOrder);
        orderView.SetRemainingTime(timeLimit, timeLimit);
        PlayClip(currentOrder.voiceClip);
    }

    private void Timeout()
    {
        FinishOrder();
        ScoreManager.Instance.RegisterTimeout(timeoutPenalty);
        PlayReaction(wrongEffect, timeoutSounds, wrongTriggerHash);
        if (HighlightDetector.Instance != null) HighlightDetector.Instance.RegisterMiss();
    }

    private void FinishOrder()
    {
        state = State.Waiting;
        nextOrderTime = timer.CurrentTime + nextOrderDelay;
        orderView.Hide();
    }

    private void PlayReaction(GameObject effect, AudioClip[] sounds, int animatorTrigger)
    {
        GameFx.SpawnEffect(effect, transform.position + effectSpawnOffset, effectLifetime);

        if (sounds != null && sounds.Length > 0) PlayClip(sounds[Random.Range(0, sounds.Length)]);
        if (animator != null) animator.SetTrigger(animatorTrigger);
    }

    private void PlayClip(AudioClip clip)
    {
        if (clip == null) return;

        if (audioSource != null) audioSource.PlayOneShot(clip);
        else GameFx.PlaySound(clip, transform.position);
    }
}
