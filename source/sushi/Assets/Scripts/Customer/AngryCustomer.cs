using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// クレーマーは所定の位置に居座り、プレイヤーの方を向く。
/// 出現から退場まで減点が続き、わさびを当てると撃退できる。
/// </summary>
[RequireComponent(typeof(NavMeshAgent))]
public class AngryCustomer : MonoBehaviour
{
    private const float MovingSpeedSqrThreshold = 0.05f;

    [Header("移動")]
    [Tooltip("目的地に着いたとみなす残り距離（m）")]
    [Min(0f)] [SerializeField] private float arriveDistance = 0.3f;

    [Header("アニメーション")]
    [SerializeField] private Animator animator;
    [SerializeField] private string walkBool = "IsWalking";
    [SerializeField] private string tauntTrigger = "Taunt";

    [Header("撃退")]
    [Tooltip("わさびに当たってから消えるまでの秒数")]
    [Min(0f)] [SerializeField] private float destroyDelay = 0.1f;
    [SerializeField] private AudioClip defeatSound;

    [Header("オーディオ")]
    [Tooltip("居座っている間ループ再生する音")]
    [SerializeField] private AudioClip ambienceSound;

    private NavMeshAgent agent;
    private Transform angrySpot;
    private int walkBoolHash;
    private int tauntTriggerHash;
    private bool hasArrived;
    private bool isHit;

    private void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        walkBoolHash = Animator.StringToHash(walkBool);
        tauntTriggerHash = Animator.StringToHash(tauntTrigger);
    }

    /// <summary>
    /// 生成直後に、クレーマーの行き先を指定する。
    /// </summary>
    public void SetAngrySpot(Transform spot)
    {
        angrySpot = spot;
    }

    private void Start()
    {
        agent.isStopped = false;
        agent.SetDestination(angrySpot.position);

        if (ambienceSound != null)
        {
            AudioSource ambience = gameObject.AddComponent<AudioSource>();
            ambience.clip = ambienceSound;
            ambience.loop = true;
            ambience.spatialBlend = 1f;
            ambience.Play();
        }

        LookAtPlayer();
        ScoreManager.Instance.RegisterAngryCustomer();
    }

    private void OnDestroy()
    {
        if (ScoreManager.Instance != null) ScoreManager.Instance.UnregisterAngryCustomer();
    }

    private void Update()
    {
        if (hasArrived)
        {
            LookAtPlayer();
            return;
        }

        animator.SetBool(walkBoolHash, agent.velocity.sqrMagnitude > MovingSpeedSqrThreshold);

        if (agent.pathPending || agent.remainingDistance > arriveDistance) return;

        hasArrived = true;
        agent.isStopped = true;
        animator.SetBool(walkBoolHash, false);
        animator.SetTrigger(tauntTriggerHash);
    }

    private void LookAtPlayer()
    {
        Vector3 target = Camera.main.transform.position;
        target.y = transform.position.y;
        transform.LookAt(target);
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.GetComponentInParent<Wasabi>() != null) OnHitByWasabi();
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (collision.gameObject.GetComponentInParent<Wasabi>() != null) OnHitByWasabi();
    }

    /// <summary>
    /// 衝突とトリガーの両方が通知されても、撃退音と退場処理は一度だけ実行する。
    /// </summary>
    public void OnHitByWasabi()
    {
        if (isHit) return;
        isHit = true;

        agent.isStopped = true;
        GameFx.PlaySound(defeatSound, transform.position);
        Destroy(gameObject, destroyDelay);
    }
}
