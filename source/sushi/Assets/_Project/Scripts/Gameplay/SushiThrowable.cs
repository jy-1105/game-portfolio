using System.Collections;
using UnityEngine;
using Valve.VR.InteractionSystem;

/// <summary>
/// 手を離したときの速度で寿司を飛ばし、当たった客に注文との照合を任せる。
/// </summary>
[RequireComponent(typeof(Interactable))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(VelocityEstimator))]
[RequireComponent(typeof(Throwable))]
[RequireComponent(typeof(SushiType))]
public class SushiThrowable : MonoBehaviour
{
    private const string FloorTag = "flooring";
    private const float HitEffectLifetime = 3f;
    private const float DestroyDelayAfterDelivery = 0.1f;
    private const float HandOffDelay = 0.05f;

    [Header("投げ")]
    [Tooltip("SteamVRの速度推定値にかける倍率。実機での投擲時だけ適用する")]
    [SerializeField] private float throwMultiplier = 1.5f;
    [Tooltip("投げてから自動で消えるまでの秒数")]
    [SerializeField] private float autoDestroyTime = 10f;

    [Header("演出")]
    [SerializeField] private GameObject hitEffect;
    [SerializeField] private AudioClip hitSound;
    [SerializeField] private GameObject wrongHitEffect;
    [SerializeField] private AudioClip wrongHitSound;
    [SerializeField] private AudioClip splatSound;
    [SerializeField] private AudioClip throwSound;

    private Interactable interactable;
    private Rigidbody rb;
    private SushiType sushiType;

    private bool hasBeenThrown;
    private bool isDelivered;
    private bool hasSplatted;
    private float destroyAt = float.PositiveInfinity;
    private Vector3 throwOrigin;

    public SushiKind Kind => sushiType.GetSushiType();
    public bool HasBeenThrown => hasBeenThrown;

    private void Awake()
    {
        interactable = GetComponent<Interactable>();
        rb = GetComponent<Rigidbody>();
        sushiType = GetComponent<SushiType>();

        rb.maxAngularVelocity = 50f;

        // 手を離した際の速度はSteamVRのThrowableだけが設定する。
        // 既存のVelocityEstimatorと倍率を使い、低速時の追加補正は行わない。
        var throwable = GetComponent<Throwable>();
        throwable.releaseVelocityStyle = ReleaseStyle.ShortEstimation;
        throwable.scaleReleaseVelocity = throwMultiplier;
        throwable.scaleReleaseVelocityThreshold = 0f;
    }

    private void OnEnable()
    {
        // SteamVRがSendMessageで呼ぶメソッド名と分け、イベント経由で一度だけ受け取る。
        interactable.onAttachedToHand += HandleAttached;
        interactable.onDetachedFromHand += HandleDetached;
    }

    private void OnDisable()
    {
        interactable.onAttachedToHand -= HandleAttached;
        interactable.onDetachedFromHand -= HandleDetached;
    }

    private void Update()
    {
        if (Time.time >= destroyAt)
        {
            Destroy(gameObject);
        }
    }

    private void HandleAttached(Hand hand)
    {
        hasBeenThrown = false;
        hasSplatted = false;
        destroyAt = float.PositiveInfinity;
    }

    private void HandleDetached(Hand hand)
    {
        BeginFlight();
    }

    /// <summary>
    /// 自動進行など、手を使わずに投げるときは計算済みの速度をそのまま使う。
    /// </summary>
    public void Launch(Vector3 velocity, Vector3 angularVelocity)
    {
        if (isDelivered || hasBeenThrown || interactable.attachedToHand != null) return;

        rb.velocity = velocity;
        rb.angularVelocity = angularVelocity;
        BeginFlight();
    }

    private void BeginFlight()
    {
        if (hasBeenThrown || isDelivered) return;
        hasBeenThrown = true;
        throwOrigin = transform.position;
        destroyAt = Time.time + autoDestroyTime;
        GameFx.PlaySound(throwSound, transform.position);
    }

    /// <summary>材料を外した手が同じボタンを押し続けている場合だけ、寿司に持ち替える。</summary>
    internal void PassToHand(Hand hand, GrabTypes grabType)
    {
        StartCoroutine(AttachWhenReady(hand, grabType));
    }

    private IEnumerator AttachWhenReady(Hand hand, GrabTypes grabType)
    {
        float readyAt = Time.time + HandOffDelay;
        int startFrame = Time.frameCount;
        while (interactable.attachedToHand == null && !hasBeenThrown && !isDelivered)
        {
            // 一時停止中は手も止まるため、持ち替えの判定を再開後まで延ばす。
            if (Time.timeScale == 0f)
            {
                yield return null;
                continue;
            }

            if (hand == null || !hand.isActiveAndEnabled || hand.currentAttachedObject != null ||
                grabType == GrabTypes.None || !hand.IsGrabbingWithType(grabType) ||
                (Time.frameCount != startFrame && hand.GetGrabStarting(grabType) == grabType))
            {
                // 持ち替えを中断した寿司は配膳扱いにせず、拾い直せるようにする。
                rb.isKinematic = false;
                rb.useGravity = true;
                destroyAt = Time.time + autoDestroyTime;
                yield break;
            }

            if (Time.time >= readyAt)
            {
                hand.AttachObject(gameObject, grabType);
                yield break;
            }
            yield return null;
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!hasBeenThrown || isDelivered) return;

        Vector3 hitPoint = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;

        var customer = collision.gameObject.GetComponentInParent<CustomerOrderWithTimer>();
        if (customer != null)
        {
            TryDeliverTo(customer, hitPoint);
        }
        else if (!hasSplatted && collision.gameObject.CompareTag(FloorTag))
        {
            hasSplatted = true;
            GameFx.PlaySound(splatSound, hitPoint);
        }
    }

    /// <summary>
    /// 客が受け取った時点で配膳を確定し、その後の接触による二重判定を防ぐ。
    /// </summary>
    public void TryDeliverTo(CustomerOrderWithTimer customer, Vector3 hitPoint)
    {
        if (!hasBeenThrown || isDelivered) return;

        DeliveryResult result = customer.ReceiveSushi(Kind);
        // 受け取りを拒否された寿司は、別の客に届く可能性があるため残す。
        if (result == DeliveryResult.Rejected) return;

        // 誤配膳では客の注文が続くが、当てた寿司は正解と同じく消費する。
        isDelivered = true;

        bool isCorrect = result == DeliveryResult.Correct;
        GameFx.SpawnEffect(isCorrect ? hitEffect : wrongHitEffect, hitPoint, HitEffectLifetime);
        GameFx.PlaySound(isCorrect ? hitSound : wrongHitSound, hitPoint);
        Destroy(gameObject, DestroyDelayAfterDelivery);

        HighlightDetector highlight = HighlightDetector.Instance;
        if (highlight == null) return;
        // 接触点は寿司や客の大きさの分だけずれるため、寿司自身が飛んだ距離で測る。
        if (isCorrect) highlight.RegisterDelivery(Vector3.Distance(throwOrigin, transform.position));
        else highlight.RegisterMiss();
    }
}
