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
    private CustomerWalkProgress progress;

    private void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        animator = GetComponentInChildren<Animator>();
        if (animator != null) animator.applyRootMotion = false;
    }

    /// <summary>
    /// 移動先を設定できた時点で席を予約する。設定できなければ席を空けたまま false を返す。
    /// </summary>
    public bool GoToSeat(SeatPoint target)
    {
        if (target == null || target.IsOccupied || seat != null
            || agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh) return false;

        var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
        if (!NavMesh.SamplePosition(target.transform.position, out NavMeshHit hit, seatNavMeshSearchRadius, filter)
            || !agent.SetDestination(hit.position))
        {
            return false;
        }

        seat = target;
        seat.Reserve();
        isWalking = true;
        progress.Begin();
        if (animator != null) animator.SetBool(IsWalkingHash, true);
        return true;
    }

    private void Update()
    {
        if (!isWalking) return;
        if (seat == null || agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh || progress.HasStalled(agent))
        {
            // 混雑による足止めやエージェントの無効化は、席そのものの問題とは限らない。
            Leave();
            return;
        }
        if (agent.pathPending) return;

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

        if (animator != null)
        {
            animator.SetBool(IsWalkingHash, false);
            animator.SetTrigger(SitHash);
        }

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
        isWalking = false;
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (seat != null) seat.Release();
    }
}

/// <summary>
/// 経路計算中や障害物の前で進めない状態が続いたとき、客を残したままにしない。
/// 到着後は判定せず、通常の客とクレーマーの移動中だけ使う。
/// </summary>
internal struct CustomerWalkProgress
{
    private const float StallTimeout = 5f;
    private const float ProgressDistance = 0.05f;
    private float lastDistance;
    private float lastProgressTime;

    public void Begin()
    {
        lastDistance = float.PositiveInfinity;
        lastProgressTime = Time.time;
    }

    public bool HasStalled(NavMeshAgent agent)
    {
        float distance = agent.pathPending ? float.PositiveInfinity : agent.remainingDistance;
        if (distance < lastDistance - ProgressDistance)
        {
            lastDistance = distance;
            lastProgressTime = Time.time;
        }
        return Time.time - lastProgressTime >= StallTimeout;
    }
}
