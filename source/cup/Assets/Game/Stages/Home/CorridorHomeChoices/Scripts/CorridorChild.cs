using UnityEngine;
namespace CorridorHomeChoices
{
    // 子どもとロボット掃除機が、決まった線 A–B を往復する。
    // 通常：両端で少し止まりながら歩く（掃除機）。
    // 接近時に走る：プレイヤーが近づいて線が見えるまで待ち、その後は A–B を速く往復して通路を横切る（子ども）。
    // プレイヤーへ向かうことはなく、線から外れない。進路をふさがれたら少し待ち（runBlockedWait）、
    // ぶつかったら runHitPause の間その場で止まる。
    [RequireComponent(typeof(Rigidbody))]
    public class CorridorChild : MonoBehaviour
    {
        public CorridorStageProgress stage;
        public Vector3 pointA, pointB;
        public float speed = .6f, pause = 1.5f, anticipation = .6f, startDelay;
        public bool facesNegativeZ;
        public Transform armL, armR, legL, legR;

        [Header("プレイヤー接近時の走行")]
        [Tooltip("プレイヤーが近づくまで待機し、その後A–B間を往復して走る。無効なら通常の巡回。")]
        public bool runWhenPlayerNear;
        [Tooltip("巡回線からこの距離（m）以内でプレイヤーから見えると走り始める。")]
        public float activateDistance = 6f;
        [Tooltip("プレイヤーが巡回線からこの距離（m）より離れると、その場で止まる。")]
        public float deactivateDistance = 10f;
        [Tooltip("巡回線に沿って走る速さ（m/s）。")]
        public float runSpeed = 3.5f;
        [Tooltip("プレイヤーの接近後、最初に走り出すまでのランダムな待ち時間の上限（秒）。")]
        public float randomStartDelay = 1f;
        [Tooltip("端で折り返すまでの停止時間（秒）。")]
        public float runTurnPause = .12f;
        public float runGaitAngle = 42f;
        [Tooltip("走行中の前傾角（度）。")]
        public float runLean = 10f;
        [Tooltip("走行中の上下の揺れ幅（m）。")]
        public float runBounce = .045f;
        [Tooltip("走行時、プレイヤーが進路をふさいだときに立ち止まる時間（秒）。0ならすぐに引き返す。")]
        public float runBlockedWait = .4f;
        [Tooltip("走行時、プレイヤーにぶつかった後にその場で止まる時間（秒）。")]
        public float runHitPause = .5f;
        [Range(0f, 1f), Tooltip("走行時、直進するプレイヤーと出会うように出発と速さを合わせる確率。1なら常に、0なら runSpeed で往復する。")]
        public float meetChance = 1f;
        [Tooltip("走行時、端で走り出す前に構える時間（秒）。プレイヤーへの予告になり、この時間が過ぎるとすぐに走り出す。")]
        [Min(0f)] public float readyHoldSeconds = .5f;
        [Tooltip("構えの姿勢でかがむ深さ（m）と傾ける角度（度）。")]
        public float readyCrouch = .09f, readyLean = 20f;
        [Tooltip("タイミングを合わせた走行で使う速さの範囲（m/s）。")]
        public float aimSpeedMin = 2.5f, aimSpeedMax = 6f;
        [Tooltip("タイミングの計算に使うプレイヤーの歩行速度（m/s）。")]
        public float assumedPlayerSpeed = 2.5f;

        [Header("接触")]
        [Tooltip("水をこぼさせた後、再びこぼさせないようにする時間（秒）。")]
        public float hitGraceAfterContact = 2.5f;
        [Tooltip("通常の巡回時、プレイヤーにぶつかった後に止まる時間（秒）。0なら止まらない。")]
        public float hitStopSeconds = 0f;
        [Tooltip("プレイヤーが巡回線上にいるとき、引き返すまでに待つ時間（秒）。")]
        public float blockedTurnBack = .4f;

        Rigidbody body;
        bool towardB = true;
        float waitRemaining, gait;
        Transform player;
        CharacterController playerController;
        float stoppedUntil = -1f, blockedTime, hazardSuppressedUntil, baseY;
        bool running;

        public bool IsRunning => running;
        public int RunStarts { get; private set; }
        public int TurnArounds { get; private set; }
        // true の間は CorridorHazard と CorridorContact が接触を数えず、1回の遭遇で1回だけこぼす。
        public bool HazardSuppressed => Time.time < hazardSuppressedUntil;
        public bool IsStopped => Time.time < stoppedUntil;
        public void NotifyHit()
        {
            hazardSuppressedUntil = Time.time + hitGraceAfterContact;
            if (runWhenPlayerNear)
            {
                // ぶつかった場所で止まり、その後も線に沿って進む。プレイヤーの方へは向かない。
                if (runHitPause > 0f) stoppedUntil = Time.time + runHitPause; else TurnAround();
                return;
            }
            if (hitStopSeconds > 0f) stoppedUntil = Time.time + hitStopSeconds;
        }

        // キネマティックなので、動かしてもプレイヤーを押さない。重なる移動はしない（互いにすり抜けない）。
        bool TryMove(Vector3 next)
        {
            FindPlayer();
            if (player && playerController)
            {
                float reach = BodyRadius() + playerController.radius * Mathf.Max(player.lossyScale.x, player.lossyScale.z) - .01f;
                Vector3 now = player.position - body.position; now.y = 0f;
                Vector3 then = player.position - next; then.y = 0f;
                if (then.magnitude < reach && then.magnitude < now.magnitude) { blockedTime += Time.fixedDeltaTime; return false; }
            }
            blockedTime = 0f;
            body.MovePosition(next);
            return true;
        }

        void FindPlayer()
        {
            if (player) return;
            var contact = FindObjectOfType<CorridorContact>();
            if (contact) { player = contact.transform; playerController = contact.GetComponent<CharacterController>(); }
        }

        float bodyRadius = -1f;
        float BodyRadius()
        {
            if (bodyRadius >= 0f) return bodyRadius;
            bodyRadius = .2f;
            foreach (var c in GetComponents<Collider>())
            {
                if (c.isTrigger) continue;
                if (c is CapsuleCollider cap) bodyRadius = cap.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.z);
                else if (c is BoxCollider box) bodyRadius = .5f * Mathf.Max(box.size.x * transform.lossyScale.x, box.size.z * transform.lossyScale.z);
            }
            return bodyRadius;
        }

        // 有効なものすべて。プレイヤーの「すぐ前に何かあるか」の判定に使う。
        public static readonly System.Collections.Generic.List<CorridorChild> Active = new System.Collections.Generic.List<CorridorChild>();
        void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
        void OnDisable() { Active.Remove(this); }

        [Tooltip("歩いているプレイヤーを、すり抜けさせずにこの人物の手前で止める。")]
        public bool blocksPlayer = true;

        /// <summary>当たり判定の水平半径（m）。</summary>
        public float Radius => BodyRadius();
        public Vector3 BodyPosition => body ? body.position : transform.position;

        void Awake() { body = GetComponent<Rigidbody>(); }
        void Start() { ResetCycle(); }
        public void ResetCycle()
        {
            if (!body) body = GetComponent<Rigidbody>();
            towardB = true;
            waitRemaining = Mathf.Max(0f, pause + startDelay);
            gait = 0f;
            stoppedUntil = -1f; blockedTime = 0f; hazardSuppressedUntil = 0f;
            running = false;
            body.position = transform.parent ? transform.parent.TransformPoint(pointA) : pointA;
            baseY = body.position.y;
            body.rotation = transform.parent ? transform.parent.rotation : Quaternion.identity;
            Pose(0f);
        }

        void FixedUpdate()
        {
            if (stage && !stage.IsRunning) { Pose(0f); return; }
            if (runWhenPlayerNear) { UpdateRun(); return; }
            if (IsStopped) { Pose(0f); return; }
            Vector3 target = towardB ? B : A;
            Vector3 delta = target - body.position;
            if (waitRemaining > 0f)
            {
                waitRemaining -= Time.fixedDeltaTime;
                if (waitRemaining <= anticipation && delta.sqrMagnitude > .0001f)
                    body.MoveRotation(Quaternion.RotateTowards(body.rotation, Facing(delta), 180f * Time.fixedDeltaTime));
                Pose(0f);
                return;
            }
            if (delta.sqrMagnitude < .0025f)
            { towardB = !towardB; waitRemaining = pause; Pose(0f); return; }
            if (!TryMove(Vector3.MoveTowards(body.position, target, speed * Time.fixedDeltaTime)))
            {
                // プレイヤーが線上にいるので、少し待ってから反対へ戻る。
                Pose(0f);
                if (blockedTime > blockedTurnBack) { towardB = !towardB; blockedTime = 0f; }
                return;
            }
            body.MoveRotation(Facing(delta));
            gait += Time.fixedDeltaTime * speed * 8f;
            Pose(Mathf.Sin(gait) * 25f);
        }

        Vector3 A => transform.parent ? transform.parent.TransformPoint(pointA) : pointA;
        Vector3 B => transform.parent ? transform.parent.TransformPoint(pointB) : pointB;

        // 接近時に走るモード：プレイヤーが近づくまで待ち、その後 runSpeed で A–B を往復する。
        void UpdateRun()
        {
            FindPlayer();
            if (!player) { Pose(0f); return; }
            float distance = DistanceToLine(player.position);
            if (!running && distance <= activateDistance && ClearBetween(player.position + Vector3.up, ClosestOnLine(player.position) + Vector3.up))
            {
                running = true; RunStarts++;
                // 遠い端へ向かって走り出し、最初の往復でプレイヤーの進路を横切る。
                towardB = (body.position - A).sqrMagnitude < (body.position - B).sqrMagnitude;
                // プレイヤーがこの線へ向かうまで端で待つ（狙って合わせる）。狙わない場合は開始をランダムにずらす。
                BeginWait(ReadyTime() + (meetChance > 0f ? 0f : Random.Range(0f, Mathf.Max(0f, randomStartDelay))));
            }
            else if (running && distance > deactivateDistance) running = false;

            if (!running) { Settle(); Pose(0f); return; }
            if (IsStopped) { Settle(); Pose(0f); return; }

            Vector3 target = towardB ? B : A;
            Vector3 delta = target - body.position; delta.y = 0f;
            if (waitRemaining > 0f)
            {
                // 構えのポーズを決まった時間だけ見せ、すぐに走り出す。
                // 狙う場合は出発の時刻を変えず、まっすぐ歩くプレイヤーと出会える速さを選ぶ。
                readyElapsed += Time.fixedDeltaTime;
                waitRemaining -= Time.fixedDeltaTime;
                if (waitRemaining <= 0f)
                {
                    activeSpeed = runSpeed;
                    if (aiming && TryMeet(out float dist, out float tPlayer))
                    {
                        activeSpeed = Mathf.Clamp(dist / Mathf.Max(.05f, tPlayer + meetOffset), aimSpeedMin, aimSpeedMax);
                        TimedRuns++;
                    }
                    waitRemaining = 0f;
                }
                ReadyPose(delta);
                return;
            }
            if (delta.sqrMagnitude < .0025f) { TurnAround(); Settle(); Pose(0f); return; }

            // 狙って交差点へ向かう間は、プレイヤーの動きに合わせて会う時刻を更新する。
            if (aiming && TryMeet(out float left, out float tLeft))
                activeSpeed = Mathf.Clamp(left / Mathf.Max(.05f, tLeft + meetOffset), aimSpeedMin, aimSpeedMax);
            gait += Time.fixedDeltaTime * activeSpeed * 4.2f;
            Vector3 next = Vector3.MoveTowards(body.position, new Vector3(target.x, body.position.y, target.z), activeSpeed * Time.fixedDeltaTime);
            next.y = baseY + Mathf.Abs(Mathf.Sin(gait)) * runBounce;
            if (!TryMove(next))
            {
                // プレイヤーが進路をふさいでいる：少し線上で止まり、その後反対へ戻る。
                Settle();
                Pose(0f);
                if (blockedTime > Mathf.Max(.08f, runBlockedWait)) { TurnAround(); blockedTime = 0f; }
                return;
            }
            body.MoveRotation(Facing(delta) * Quaternion.Euler((facesNegativeZ ? -1f : 1f) * runLean, 0f, 0f));
            Pose(Mathf.Sin(gait) * runGaitAngle);
        }

        void TurnAround()
        {
            towardB = !towardB;
            // 端で構えのポーズを見せてから、反対側へ走り出す。
            if (runWhenPlayerNear) BeginWait(ReadyTime());
            else waitRemaining = pause;
            TurnArounds++;
        }

        public int TimedRuns { get; private set; }
        /// <summary>端で構えのポーズを取っている間 true（接近時に走るモード）。</summary>
        public bool IsReady => running && waitRemaining > 0f;

        float ReadyTime() => Mathf.Max(runTurnPause, readyHoldSeconds);

        // しゃがんで走る方向へ体を傾け、腕を後ろに引き、つま先で小さく弾む。
        void ReadyPose(Vector3 runDirection)
        {
            float bounce = Mathf.Abs(Mathf.Sin(Time.time * 9f)) * .025f;
            Vector3 p = body.position;
            body.MovePosition(new Vector3(p.x, baseY - readyCrouch + bounce, p.z));
            if (runDirection.sqrMagnitude > .0001f)
                body.MoveRotation(Quaternion.RotateTowards(body.rotation,
                    Facing(runDirection) * Quaternion.Euler((facesNegativeZ ? -1f : 1f) * readyLean, 0f, 0f), 900f * Time.fixedDeltaTime));
            if (armL) armL.localRotation = Quaternion.Euler(-45f, 0f, 0f);
            if (armR) armR.localRotation = Quaternion.Euler(30f, 0f, 0f);
            if (legL) legL.localRotation = Quaternion.Euler(-28f, 0f, 0f);
            if (legR) legR.localRotation = Quaternion.Euler(18f, 0f, 0f);
        }
        /// <summary>検証用：今の端での残り待ち時間と、B へ向かっているか。</summary>
        public float WaitRemaining => waitRemaining;
        public bool TowardB => towardB;

        // 狙う場合（meetChance）：往復ごとに、まっすぐ歩き続けるプレイヤーに当たるよう時間を合わせるか決める。
        // 子どもは自分の線から外れず、変えるのは出発の時刻と速さだけ。
        float meetOffset, readyElapsed, activeSpeed;
        bool aiming;

        void BeginWait(float readySeconds)
        {
            aiming = Random.value < meetChance;
            // プレイヤーがぶつかる距離に入った直後に通路へ着き、ちょうど目の前に現れるようにする。
            meetOffset = Random.Range(0f, .1f);
            readyElapsed = 0f;
            activeSpeed = runSpeed;
            waitRemaining = readySeconds;
        }

        // まっすぐ歩くプレイヤーとこの線の交点について、子どもからの距離と、プレイヤーがぶつかる距離に入るまでの時間を返す。
        // プレイヤーが線へ向かっていない、または交点がこの往復の後ろにある場合は false。
        bool TryMeet(out float kidDistance, out float playerTime)
        {
            kidDistance = playerTime = 0f;
            if (player == null || body == null) return false;
            Vector3 p = player.position, f = player.forward;
            Vector2 P = new Vector2(p.x, p.z), F = new Vector2(f.x, f.z);
            if (F.sqrMagnitude < 1e-4f) return false;
            F.Normalize();
            Vector2 a = new Vector2(A.x, A.z), d = new Vector2(B.x, B.z) - a;
            float denom = F.x * d.y - F.y * d.x;
            if (Mathf.Abs(denom) < 1e-4f) return false;  // 線に沿って歩いている
            Vector2 ap = a - P;
            float s = (ap.x * d.y - ap.y * d.x) / denom;  // プレイヤーから交点までの距離
            float u = (ap.x * F.y - ap.y * F.x) / denom;  // A→B 上での交点の位置
            if (u < 0f || u > 1f || s < .3f || s > 9f) return false;
            Vector3 crossing = Vector3.Lerp(A, B, u);
            Vector3 toCross = crossing - body.position; toCross.y = 0f;
            Vector3 target = (towardB ? B : A) - body.position; target.y = 0f;
            if (Vector3.Dot(toCross, target) <= 0f) return false;  // 交点がこの往復の後ろにある
            float reach = BodyRadius() + (playerController ? playerController.radius : .25f) + .05f;
            kidDistance = toCross.magnitude;
            playerTime = Mathf.Max(0f, s - reach) / Mathf.Max(.5f, assumedPlayerSpeed);
            return true;
        }

        void Settle()
        {
            if (Mathf.Abs(body.position.y - baseY) > .001f)
                body.MovePosition(new Vector3(body.position.x, baseY, body.position.z));
        }

        Vector3 ClosestOnLine(Vector3 p)
        {
            Vector3 a = A, d = B - A; d.y = 0f;
            float t = d.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(new Vector3(p.x - a.x, 0f, p.z - a.z), d) / d.sqrMagnitude) : 0f;
            Vector3 c = a + d * t; c.y = p.y;
            return c;
        }

        float DistanceToLine(Vector3 p)
        {
            Vector3 c = ClosestOnLine(p);
            return new Vector2(p.x - c.x, p.z - c.z).magnitude;
        }

        // 2点の間に壁や家具があるか（トリガー・自分・プレイヤー・他の子どもは除く）。
        bool ClearBetween(Vector3 from, Vector3 to)
        {
            Vector3 dir = to - from; float length = dir.magnitude;
            if (length < .01f) return true;
            foreach (var hit in Physics.RaycastAll(from, dir / length, length, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(transform)) continue;
                if (player && hit.collider.transform.IsChildOf(player)) continue;
                if (hit.collider.attachedRigidbody && hit.collider.attachedRigidbody.GetComponent<CorridorChild>()) continue;
                return false;
            }
            return true;
        }

        Quaternion Facing(Vector3 direction)
        { return Quaternion.LookRotation((facesNegativeZ ? -1f : 1f) * direction.normalized, Vector3.up); }
        void Pose(float angle)
        {
            if (armL) armL.localRotation = Quaternion.Euler(angle, 0f, 0f);
            if (armR) armR.localRotation = Quaternion.Euler(-angle, 0f, 0f);
            if (legL) legL.localRotation = Quaternion.Euler(-angle, 0f, 0f);
            if (legR) legR.localRotation = Quaternion.Euler(angle, 0f, 0f);
        }
    }
}
