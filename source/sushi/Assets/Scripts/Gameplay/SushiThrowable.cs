using UnityEngine;
using Valve.VR.InteractionSystem;

/// <summary>
/// 手を離したときの速度で寿司を飛ばし、当たった客に注文との照合を任せる。
/// </summary>
[RequireComponent(typeof(Interactable))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(VelocityEstimator))]
[RequireComponent(typeof(SushiType))]
public class SushiThrowable : MonoBehaviour
{
    private const string FloorTag = "flooring";
    private const float HitEffectLifetime = 3f;
    private const float DestroyDelayAfterDelivery = 0.1f;

    [Header("投げ")]
    [Tooltip("手の速度にかける倍率")]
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
    private VelocityEstimator velocityEstimator;
    private SushiType sushiType;

    private bool hasBeenThrown;
    private bool isDelivered;
    private bool hasSplatted;
    private float thrownTime;

    public SushiKind Kind => sushiType.GetSushiType();
    public bool HasBeenThrown => hasBeenThrown;

    private void Awake()
    {
        interactable = GetComponent<Interactable>();
        rb = GetComponent<Rigidbody>();
        velocityEstimator = GetComponent<VelocityEstimator>();
        sushiType = GetComponent<SushiType>();

        rb.maxAngularVelocity = 50f;
    }

    private void OnEnable()
    {
        interactable.onAttachedToHand += OnAttachedToHand;
        interactable.onDetachedFromHand += OnDetachedFromHand;
    }

    private void OnDisable()
    {
        interactable.onAttachedToHand -= OnAttachedToHand;
        interactable.onDetachedFromHand -= OnDetachedFromHand;
    }

    private void Update()
    {
        if (hasBeenThrown && Time.time - thrownTime >= autoDestroyTime)
        {
            Destroy(gameObject);
        }
    }

    private void OnAttachedToHand(Hand hand)
    {
        hasBeenThrown = false;
        hasSplatted = false;
        velocityEstimator.BeginEstimatingVelocity();
    }

    private void OnDetachedFromHand(Hand hand)
    {
        velocityEstimator.FinishEstimatingVelocity();
        Launch(velocityEstimator.GetVelocityEstimate() * throwMultiplier, velocityEstimator.GetAngularVelocityEstimate());
    }

    /// <summary>
    /// 初速と角速度を設定し、着弾時の配膳判定を有効にする。
    /// </summary>
    public void Launch(Vector3 velocity, Vector3 angularVelocity)
    {
        rb.velocity = velocity;
        rb.angularVelocity = angularVelocity;

        hasBeenThrown = true;
        thrownTime = Time.time;
        GameFx.PlaySound(throwSound, transform.position);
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
        if (result == DeliveryResult.Rejected) return;

        isDelivered = true;

        bool isCorrect = result == DeliveryResult.Correct;
        GameFx.SpawnEffect(isCorrect ? hitEffect : wrongHitEffect, hitPoint, HitEffectLifetime);
        GameFx.PlaySound(isCorrect ? hitSound : wrongHitSound, hitPoint);
        Destroy(gameObject, DestroyDelayAfterDelivery);
    }
}
