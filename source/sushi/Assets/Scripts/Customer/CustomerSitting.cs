using System;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 客を予約した席に案内する。
/// 椅子が歩行領域の外にあっても座れるよう、近くの歩行可能な地点まで移動してから椅子の位置と向きに合わせる。
/// </summary>
[RequireComponent(typeof(NavMeshAgent))]
public class CustomerSitting : MonoBehaviour
{
    private const float ArrivalTolerance = 0.05f;
    private static readonly int IsWalkingHash = Animator.StringToHash("IsWalking");
    private static readonly int SitHash = Animator.StringToHash("Sit");

    [Tooltip("椅子の近くでNavMeshを探す半径（m）")]
    [SerializeField] private float seatNavMeshSearchRadius = 2f;

    /// <summary>着席が完了した時点で注文を開始するための通知。</summary>
    public event Action Seated;

    /// <summary>移動中に到達不能と判明した席を通知する。以後の案内候補から外すために使う。</summary>
    public event Action<SeatPoint> SeatUnreachable;

    private NavMeshAgent agent;
    private Animator animator;
    private SeatPoint seat;
    private bool isWalking;

    private void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        animator = GetComponentInChildren<Animator>();
        animator.applyRootMotion = false;
    }

    /// <summary>
    /// 移動先を設定できた時点で席を予約する。設定できなければ席を空けたまま false を返す。
    /// </summary>
    public bool GoToSeat(SeatPoint target)
    {
        if (!NavMesh.SamplePosition(target.transform.position, out NavMeshHit hit, seatNavMeshSearchRadius, agent.areaMask)
            || !agent.SetDestination(hit.position))
        {
            return false;
        }

        seat = target;
        seat.Reserve();
        isWalking = true;
        animator.SetBool(IsWalkingHash, true);
        return true;
    }

    private void Update()
    {
        if (!isWalking || agent.pathPending) return;

        if (agent.pathStatus == NavMeshPathStatus.PathInvalid)
        {
            GiveUp();
            return;
        }

        if (agent.remainingDistance > agent.stoppingDistance + ArrivalTolerance) return;

        // 途中で途切れた経路も終点には着けるため、着席前に経路が目的地まで続いていることを確認する。
        bool reachedSeat = agent.pathStatus == NavMeshPathStatus.PathComplete;
        if (reachedSeat) Sit();
        else GiveUp();
    }

    private void Sit()
    {
        isWalking = false;
        agent.enabled = false;
        transform.SetPositionAndRotation(seat.transform.position, seat.transform.rotation);

        animator.SetBool(IsWalkingHash, false);
        animator.SetTrigger(SitHash);

        Seated?.Invoke();
    }

    private void GiveUp()
    {
        isWalking = false;
        SeatUnreachable?.Invoke(seat);
        Leave();
    }

    public void Leave()
    {
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (seat != null) seat.Release();
    }
}
