using System;
using UnityEngine;

// 家の分岐で移動方向を基準に出口を選び、旋回中にプレイヤーを通路の中心へ寄せる。
public class ChoiceRouteAssist : MonoBehaviour
{
    [Flags]
    public enum Exit { None = 0, North = 1, East = 2, South = 4, West = 8 }

    [Serializable]
    public struct Node
    {
        public string name;
        [Tooltip("通路の交点（基準オブジェクトのローカルXZ座標）。")]
        public Vector2 position;
        public Exit exits;
    }

    [Tooltip("交点の座標の基準となるオブジェクト。")]
    public Transform space;
    public Node[] nodes = new Node[0];

    [Tooltip("交点の手前で旋回入力を受け付ける距離（m）。")]
    public float bufferDistance = 2.5f;
    [Tooltip("旋回直後に次の曲がり角の入力を先行受付する距離（m）。")]
    public float chainDistance = 4.1f;
    [Tooltip("旋回直後の先行受付距離を使う時間（秒）。")]
    public float chainSeconds = 1f;
    [Tooltip("交点を通り過ぎても旋回できる距離（m）。")]
    public float lateTolerance = 0.3f;
    [Tooltip("同じ通路上にいるとみなす中心線からの横ずれ（m）。")]
    public float laneTolerance = 0.45f;
    [Tooltip("通路の中心線に戻す速さ（m/s）。")]
    public float laneCenteringSpeed = 0.8f;
    [Tooltip("現在の通路を判定する際に前方の交点を探す距離（m）。")]
    public float laneLookAhead = 15f;

    static readonly Exit[] Compass = { Exit.North, Exit.East, Exit.South, Exit.West };

    AutoRunner90TurnController runner;
    CharacterController controller;
    bool stoppedAtNode;
    bool sliding;
    Vector2 slideTarget;
    float slideSpeed;
    float slideElapsed;
    float lastTurnTime = float.NegativeInfinity;

    public bool IsStoppedAtNode => stoppedAtNode;
    public bool IsSliding => sliding;
    float TurnInputRange => Time.time - lastTurnTime <= chainSeconds
        ? Mathf.Max(bufferDistance, chainDistance) : bufferDistance;

    // A/D を受け付ける分岐の直前は、時間のかかる変化型のチャレンジを始めない。
    public bool IsNearKeyboardTurn()
    {
        if (stoppedAtNode || sliding) return true;
        if (nodes == null || nodes.Length == 0) return false;
        int heading = HeadingIndex();
        Vector2 forward = Direction(heading);
        Vector2 here = LocalPosition();
        float reach = TurnInputRange;
        Exit side = Compass[(heading + 1) % 4] | Compass[(heading + 3) % 4];
        for (int i = 0; i < nodes.Length; i++)
        {
            if ((nodes[i].exits & side) == 0) continue;
            if (!OnLane(nodes[i].position - here, forward, out float distance)) continue;
            if (distance >= -lateTolerance && distance <= reach) return true;
        }
        return false;
    }

    public void Bind(AutoRunner90TurnController owner, CharacterController characterController)
    {
        runner = owner;
        controller = characterController;
    }

    public bool CanAdvance(bool isTurning) => !isTurning && !stoppedAtNode && !sliding;

    // 直進できない交点が前方にあれば、前進量をそこまでに抑える。
    // lateTolerance より先へ出ると交点を見失い、止まることも曲がることもできなくなるため。
    public float LimitAdvance(float distance)
    {
        if (nodes == null || distance <= 0f) return distance;
        int heading = HeadingIndex();
        Vector2 here = LocalPosition();
        Vector2 forward = Direction(heading);
        for (int i = 0; i < nodes.Length; i++)
        {
            if ((nodes[i].exits & Compass[heading]) != 0) continue;
            if (!OnLane(nodes[i].position - here, forward, out float along)) continue;
            if (along >= -lateTolerance) distance = Mathf.Min(distance, Mathf.Max(0f, along));
        }
        return distance;
    }

    public void ClearState()
    {
        stoppedAtNode = false;
        sliding = false;
    }

    // 旋回を始める直前の判定結果。座標は基準オブジェクトのローカルXZ。
    public struct TurnCandidate
    {
        public int node;
        public float angle;
        public Vector2 from;
        public Vector2 forward;
        public float along;
    }

    // 旋回を始める直前に呼ぶ。true を返すと今回の入力を保留し、旋回・位置補正・水の消費・待ち時間を変えない。
    [NonSerialized] public Func<TurnCandidate, bool> turnGate;

    public void RequestTurn(float angle)
    {
        if (runner == null || !TryFindTurn(angle, out TurnCandidate candidate)) return;
        if (turnGate != null && turnGate(candidate)) return;
        BeginTurn(candidate);
    }

    // 通常の受付範囲で、入力した向きに曲がれる交点を探す。
    public bool TryFindTurn(float angle, out TurnCandidate candidate) => FindTurn(angle, HeadingIndex(), out candidate);

    // 給水器へ向いている間など、向きを指定して判定する。
    public bool TryFindTurn(float angle, Vector3 worldHeading, out TurnCandidate candidate) =>
        FindTurn(angle, HeadingIndex(worldHeading), out candidate);

    // 受付範囲は見ずに、指定した交点が今の通路の前方にあり、その向きに曲がれるかを調べる。
    public bool TryGetLaneTurn(int node, float angle, out TurnCandidate candidate)
    {
        int heading = HeadingIndex();
        candidate = new TurnCandidate { node = node, angle = angle, from = sliding ? slideTarget : LocalPosition(), forward = Direction(heading) };
        if (nodes == null || node < 0 || node >= nodes.Length) return false;
        if ((nodes[node].exits & WantedExit(heading, angle)) == 0) return false;
        if (!OnLane(nodes[node].position - candidate.from, candidate.forward, out candidate.along)) return false;
        return candidate.along >= -lateTolerance;
    }

    // 判定に使った通路上で、ワールド座標の点が現在地から何 m 先にあるか。通路から外れていれば false。
    public bool AlongTurnLane(TurnCandidate candidate, Vector3 worldPoint, out float along)
    {
        Vector3 p = space != null ? space.InverseTransformPoint(worldPoint) : worldPoint;
        return OnLane(new Vector2(p.x, p.z) - candidate.from, candidate.forward, out along);
    }

    bool FindTurn(float angle, int heading, out TurnCandidate candidate)
    {
        Exit wanted = WantedExit(heading, angle);
        // 旋回中の追加入力は、現在地ではなく前の旋回の着地点を基準に判定する。
        Vector2 here = sliding ? slideTarget : LocalPosition();
        Vector2 forward = Direction(heading);
        candidate = new TurnCandidate { node = -1, angle = angle, from = here, forward = forward };
        if (nodes == null) return false;

        float reach = TurnInputRange;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < nodes.Length; i++)
        {
            if ((nodes[i].exits & wanted) == 0) continue;
            if (!OnLane(nodes[i].position - here, forward, out float along)) continue;
            if (along < -lateTolerance || along > reach) continue;
            if (Mathf.Abs(along) >= bestDistance) continue;
            candidate.node = i;
            candidate.along = along;
            bestDistance = Mathf.Abs(along);
        }
        return candidate.node >= 0;
    }

    static Exit WantedExit(int heading, float angle) => Compass[(heading + (angle > 0f ? 1 : 3)) % 4];

    void BeginTurn(TurnCandidate candidate)
    {
        slideTarget = nodes[candidate.node].position;
        slideSpeed = (slideTarget - LocalPosition()).magnitude / Mathf.Max(runner.turnDuration, 0.01f);
        slideElapsed = 0f;
        sliding = true;
        stoppedAtNode = false;

        runner.BeginRouteTurn(candidate.angle);
        // 旋回の消費で水が尽きた場合は移動を始めない。
        if (!runner.IsTurning) sliding = false;
        else lastTurnTime = Time.time;
    }

    public void Tick()
    {
        if (runner == null || controller == null) return;

        if (sliding)
        {
            StepSlide();
            return;
        }

        if (runner.IsTurning || stoppedAtNode) return;

        int heading = HeadingIndex();
        Vector2 here = LocalPosition();
        Vector2 forward = Direction(heading);

        int ahead = -1;
        float aheadDistance = float.MaxValue;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (!OnLane(nodes[i].position - here, forward, out float along)) continue;
            if (along < -lateTolerance || along > laneLookAhead || along >= aheadDistance) continue;
            // 通過して離れつつある分岐は候補から外す。
            if (along <= 0.02f && (nodes[i].exits & Compass[heading]) != 0) continue;
            ahead = i;
            aheadDistance = along;
        }
        if (ahead < 0) return;

        if (aheadDistance <= 0.02f && (nodes[ahead].exits & Compass[heading]) == 0)
        {
            SnapTo(nodes[ahead].position);
            stoppedAtNode = true;
            return;
        }

        CenterOnLane(nodes[ahead].position - here, forward);
    }

    void StepSlide()
    {
        slideElapsed += Time.deltaTime;
        Vector2 remaining = slideTarget - LocalPosition();
        float distance = remaining.magnitude;
        if (distance <= 0.005f)
        {
            sliding = false;
            return;
        }

        MoveLocal(remaining / distance * Mathf.Min(distance, slideSpeed * Time.deltaTime));

        // 子どもなどで補正が長引いた場合は、通路の中心に移して旋回を終える。
        if (slideElapsed < runner.turnDuration + 0.1f) return;
        controller.enabled = false;
        Vector3 target = new Vector3(slideTarget.x, 0f, slideTarget.y);
        if (space != null) target = space.TransformPoint(target);
        target.y = transform.position.y;
        transform.position = target;
        controller.enabled = true;
        sliding = false;
    }

    bool OnLane(Vector2 toNode, Vector2 forward, out float along)
    {
        along = Vector2.Dot(toNode, forward);
        float side = toNode.x * forward.y - toNode.y * forward.x;
        return Mathf.Abs(side) <= laneTolerance;
    }

    void CenterOnLane(Vector2 toNode, Vector2 forward)
    {
        float side = toNode.x * forward.y - toNode.y * forward.x;
        float step = Mathf.Min(Mathf.Abs(side), laneCenteringSpeed * Time.deltaTime);
        if (step <= 0f) return;
        Vector2 sideways = new Vector2(forward.y, -forward.x) * (Mathf.Sign(side) * step);
        MoveLocal(sideways);
    }

    void SnapTo(Vector2 target) => MoveLocal(target - LocalPosition());

    void MoveLocal(Vector2 delta)
    {
        Vector3 local = new Vector3(delta.x, 0f, delta.y);
        controller.Move(space != null ? space.TransformVector(local) : local);
    }

    Vector2 LocalPosition()
    {
        Vector3 p = space != null ? space.InverseTransformPoint(transform.position) : transform.position;
        return new Vector2(p.x, p.z);
    }

    int HeadingIndex() => HeadingIndex(runner != null ? runner.TargetForward : transform.forward);

    int HeadingIndex(Vector3 heading)
    {
        Vector3 f = space != null ? space.InverseTransformDirection(heading) : heading;
        float yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        return ((Mathf.RoundToInt(yaw / 90f) % 4) + 4) % 4;
    }

    static Vector2 Direction(int heading)
    {
        switch (heading)
        {
            case 0: return Vector2.up;
            case 1: return Vector2.right;
            case 2: return Vector2.down;
            default: return Vector2.left;
        }
    }

    void OnDrawGizmosSelected()
    {
        if (nodes == null) return;
        Gizmos.matrix = space != null ? space.localToWorldMatrix : Matrix4x4.identity;
        Gizmos.color = new Color(0.3f, 0.9f, 1f);
        foreach (Node node in nodes)
            Gizmos.DrawWireSphere(new Vector3(node.position.x, 0.1f, node.position.y), 0.2f);
    }
}
