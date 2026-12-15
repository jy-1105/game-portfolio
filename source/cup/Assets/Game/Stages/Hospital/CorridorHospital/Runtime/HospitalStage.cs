using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace CorridorHospital
{
    [Serializable] public sealed class HospitalStringEvent : UnityEvent<string> { }
    [Serializable] public sealed class HospitalFloatEvent : UnityEvent<float> { }
    [Serializable] public sealed class HospitalMotionEvent : UnityEvent<Vector2> { }

    /// <summary>
    /// 病院の経路上の距離・扉の状態・イベントの合図をまとめて持つ。
    /// Tick は1つの移動アダプターから毎フレーム1回だけ呼ぶ。IMU の読み取り・製品の水量の減少・全体の時間の変更・シーンの読み込みはしない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HospitalStage : MonoBehaviour
    {
        public TextAsset definitionAsset;
        public Transform cartTemplate;
        public HospitalDoorVisual[] doorVisuals;
        [Header("効果音の専用音源（BGM用の音源は指定しない）")]
        public AudioSource warningAudioSource;
        public AudioClip warningCartClip, doorChimeClip, doorMotorClip, refillClip, arrivalClip;
        [Range(0f, 1f)] public float cueVolume = .8f;
        [Header("ゲーム進行への通知")]
        public HospitalStringEvent onWarning = new HospitalStringEvent();
        public HospitalFloatEvent onDisturbance = new HospitalFloatEvent();
        [Tooltip("プレイヤー基準の加速度（m/s²）。Xが右、Yが前。水量の割合ではない。")]
        public HospitalMotionEvent onMotion = new HospitalMotionEvent();
        public HospitalFloatEvent onRefill = new HospitalFloatEvent();
        public HospitalStringEvent onRouteSelected = new HospitalStringEvent();
        public UnityEvent onGoal = new UnityEvent();
        public UnityEvent onReset = new UnityEvent();

        public HospitalDefinition Definition { get; private set; }
        public HospitalRoute CurrentRoute { get; private set; }
        public float RouteDistance { get; private set; }
        public float TravelledDistance { get; private set; }
        public float ElapsedSeconds { get; private set; }
        public float LastTickSeconds { get; private set; }
        public int LastTickFrame { get; private set; } = -1;
        public float CurrentSpeed { get; private set; }
        public Vector2 MotionAcceleration { get; private set; }
        public float RefillRemaining { get; private set; }
        public int RefillsPerformed { get; private set; }
        public int CompletedChoices { get; private set; }
        public int DoorsPassed { get; private set; }
        public int SequenceIndex { get { return sequenceIndex; } }
        /// <summary>true のとき、扉の通過以外では RouteDistance が自分で進まず ExternalDistance に従う。</summary>
        public bool UseExternalProgress { get; set; }
        /// <summary>外部から動かすプレイヤーの、現在の経路上の位置（m）。</summary>
        public float ExternalDistance { get; set; }
        /// <summary>外部から動かすプレイヤーの、このステージのローカル座標。この上では扉が閉まらない。</summary>
        public Vector3 ExternalPosition { get; set; }
        public bool IsReady { get { return Definition != null && CurrentRoute != null; } }
        public bool HasStarted { get; private set; }
        public bool IsPaused { get; private set; } = true;
        public bool IsFinished { get; private set; }
        public bool IsRunning { get { return IsReady && HasStarted && !IsPaused && !IsFinished; } }
        public string Error { get; private set; }
        public string LastEncounterId { get; private set; }
        public string RouteHistory { get { return string.Join(" / ", selections.ToArray()); } }
        public float MaximumFairSpeed { get; private set; } = 1.1f;
        public string ActiveDoorId { get { return activeDoor == null ? "" : activeDoor.definition.id; } }
        public HospitalDoorTimeline.DoorPhase DoorPhase { get { return activeDoor == null ? HospitalDoorTimeline.DoorPhase.Waiting : activeDoor.timeline.Phase; } }
        public HospitalDoorTimeline.CycleState DoorCyclePhase { get { return activeDoor == null ? HospitalDoorTimeline.CycleState.Closed : activeDoor.timeline.CyclePhase; } }
        public bool IsWaitingAtDoor { get { return activeDoor != null && activeDoor.timeline.Phase == HospitalDoorTimeline.DoorPhase.WaitingForInput; } }
        public bool CanPassDoor { get { return IsRunning && activeDoor != null && activeDoor.timeline.CanPass; } }
        public float DoorPassWindowRemaining { get { return activeDoor == null ? 0f : activeDoor.timeline.PassWindowRemaining; } }
        public float DoorOpenSecondsRemaining { get { return activeDoor == null ? 0f : activeDoor.timeline.OpenSecondsRemaining; } }
        public bool DoorTraversalTooSlow { get { return activeDoor != null && activeDoor.timeline.RequiredPassSeconds + .15f > activeDoor.definition.holdSeconds; } }
        public string DoorPassFeedback { get; private set; }
        public HospitalEncounter ActiveEncounter
        {
            get
            {
                if (!IsReady || Definition.encounters == null) return null;
                foreach (var e in Definition.encounters)
                    if (e.routeId == CurrentRoute.id && RouteDistance >= e.warningDistanceAlongRoute && RouteDistance <= e.endDistanceAlongRoute) return e;
                return null;
            }
        }
        public HospitalChoice PreviewChoice
        {
            get
            {
                if (!IsReady || sequenceIndex + 1 >= Definition.sequence.Length) return null;
                var step = Definition.sequence[sequenceIndex + 1];
                if (step.kind != "choice") return null;
                var choice = Definition.Choice(step.id);
                return CurrentRoute.Length - RouteDistance <= choice.previewDistance ? choice : null;
            }
        }
        public string PreviewSide
        {
            get { var choice = PreviewChoice; return choice == null ? "" : pendingChoiceId == choice.id ? pendingSide : choice.safeSide; }
        }

        sealed class DoorRun
        {
            public HospitalDoor definition;
            public HospitalDoorTimeline timeline;
            public HospitalDoorVisual visual;
            public bool started, counted;
            public int openingsPlayed, closingsPlayed;
            // 到着に合わせる扉：今回のパターン、きっかけまでの静止、その後プレイヤーに選んだ状態で会うための遅れ。
            public string pattern;
            public bool armed;
            public float delay;
        }
        readonly Dictionary<Collider, DoorRun> doorLeaves = new Dictionary<Collider, DoorRun>();
        readonly List<Collider> doorLeafColliders = new List<Collider>();
        /// <summary>引き戸の扉板のコライダー（扉1つに2つ）。</summary>
        public IReadOnlyList<Collider> DoorLeafColliders { get { return doorLeafColliders; } }
        /// <summary>扉板のコライダーから、その扉・開き具合・今動いているかを返す。</summary>
        public bool TryGetDoorLeaf(Collider leaf, out string doorId, out float openness, out bool moving)
        {
            DoorRun run; doorId = null; openness = 0f; moving = false;
            if (leaf == null || !doorLeaves.TryGetValue(leaf, out run)) return false;
            doorId = run.definition.id; openness = run.timeline.Openness;
            var phase = run.timeline.CyclePhase;
            moving = !run.armed && run.delay <= 0f && (phase == HospitalDoorTimeline.CycleState.Opening || phase == HospitalDoorTimeline.CycleState.Closing);
            return true;
        }
        /// <summary>今回のプレイでの扉の到着パターン（"wait"/"squeeze"）。なければ null。</summary>
        public string DoorArrivalPattern(string doorId)
        {
            foreach (var run in doors) if (run.definition.id == doorId) return run.pattern;
            return null;
        }
        readonly List<DoorRun> doors = new List<DoorRun>();
        readonly HashSet<string> warned = new HashSet<string>();
        readonly HashSet<string> impacted = new HashSet<string>();
        readonly List<string> selections = new List<string>();
        readonly Dictionary<string, Transform> actors = new Dictionary<string, Transform>();
        // 各イベントの警告からの秒数。UseExternalProgress のとき、カートはプレイヤーの距離ではなくこの時計で動く。
        // そのため、（固い）カートに止められたプレイヤーの前でカートが止まったままにならない。
        readonly Dictionary<string, float> actorClocks = new Dictionary<string, float>();
        readonly List<Collider> actorColliders = new List<Collider>();
        readonly Dictionary<Collider, string> colliderActorIds = new Dictionary<Collider, string>();
        float lastCruise;
        /// <summary>実行時に作るカートの当たり判定（それぞれ BoxCollider 1つ）。</summary>
        public IReadOnlyList<Collider> ActorColliders { get { return actorColliders; } }
        DoorRun activeDoor;
        int sequenceIndex, generation;
        string pendingChoiceId, pendingSide;
        bool refillConsumed, refillInService;
        Transform actorRoot;
        Vector3 previousForward = Vector3.forward;
        float lateralAcceleration;

        void Awake() { Initialize(); }
        public bool Initialize()
        {
            if (Definition != null) return true;
            try
            {
                if (!definitionAsset) throw new InvalidOperationException("Assign CorridorHospital_Gameplay.json to HospitalStage.definitionAsset.");
                Definition = HospitalDefinition.Parse(definitionAsset.text);
                MaximumFairSpeed = Definition.nominalSpeed;
                if (Definition.encounters != null) foreach (var e in Definition.encounters)
                    MaximumFairSpeed = Mathf.Min(MaximumFairSpeed, (e.impactDistanceAlongRoute - e.warningDistanceAlongRoute) / 1.2f);
                MaximumFairSpeed = Mathf.Max(.1f, MaximumFairSpeed);
                if (warningAudioSource)
                {
                    warningAudioSource.playOnAwake = false; warningAudioSource.loop = false;
                    warningAudioSource.spatialBlend = 0f;
                }
                CreateDoors(); CreateActors(); ResetRun(); Error = null;
                return true;
            }
            catch (Exception exception)
            {
                Error = exception.Message; Definition = null; CurrentRoute = null;
                Debug.LogError("Hospital map could not initialize: " + Error, this);
                return false;
            }
        }
        public void BeginRun()
        {
            if (!Initialize()) return;
            if (IsFinished) ResetRun();
            HasStarted = true; SetPaused(false);
        }
        public void SetPaused(bool value)
        {
            IsPaused = value;
            if (warningAudioSource) { if (value) warningAudioSource.Pause(); else warningAudioSource.UnPause(); }
        }
        public void StopRun()
        {
            HasStarted = false; IsPaused = true; CurrentSpeed = 0f;
            MotionAcceleration = Vector2.zero; onMotion.Invoke(MotionAcceleration);
            if (warningAudioSource) warningAudioSource.Stop();
        }
        public void ResetRun()
        {
            if (Definition == null) { Initialize(); return; }
            generation++;
            HasStarted = false; IsPaused = true; IsFinished = false;
            ExternalDistance = 0f;
            sequenceIndex = 0; RouteDistance = TravelledDistance = ElapsedSeconds = RefillRemaining = CurrentSpeed = 0f;
            LastTickSeconds = 0f; LastTickFrame = -1;
            RefillsPerformed = CompletedChoices = DoorsPassed = 0;
            MotionAcceleration = Vector2.zero; lateralAcceleration = 0f;
            pendingChoiceId = pendingSide = LastEncounterId = null;
            refillConsumed = refillInService = false; activeDoor = null;
            DoorPassFeedback = "";
            warned.Clear(); impacted.Clear(); selections.Clear(); actorClocks.Clear();
            if (warningAudioSource) warningAudioSource.Stop();
            foreach (var door in doors)
            {
                door.started = door.counted = false; door.openingsPlayed = door.closingsPlayed = 0;
                door.timeline.Reset();
                RestArrivalDoor(door);
                door.openingsPlayed = door.timeline.OpeningCount; door.closingsPlayed = door.timeline.ClosingCount;
                if (door.visual) door.visual.SetOpenness(door.timeline.Openness);
            }
            EnterStep(false); previousForward = SmoothedForward();
            ResetActors(); onMotion.Invoke(Vector2.zero); onReset.Invoke();
        }
        public void SelectLeft() { TryChoose("left"); }
        public void SelectRight() { TryChoose("right"); }
        /// <summary>新しくボタンが押されたときに1回呼ぶ。受け付けなかった入力は貯めない。</summary>
        public bool TryPassDoor()
        {
            if (!IsRunning || activeDoor == null) return false;
            if (activeDoor.timeline.TryPass())
            {
                DoorPassFeedback = "PASSING";
                return true;
            }
            DoorPassFeedback = !IsWaitingAtDoor ? "WAIT UNTIL STOPPED" :
                DoorTraversalTooSlow ? "INCREASE WALK SPEED OR DOOR OPEN DURATION" :
                activeDoor.timeline.CyclePhase == HospitalDoorTimeline.CycleState.Open ? "TOO LATE - TRY NEXT OPENING" : "WAIT FOR THE OPENING";
            return false;
        }
        public bool TryChoose(string side)
        {
            var choice = PreviewChoice;
            if (!IsRunning || choice == null || (side != "left" && side != "right")) return false;
            pendingChoiceId = choice.id; pendingSide = side; return true;
        }
        public Vector3 SampleLocalPosition(out Vector3 forward)
        {
            if (!IsReady) { forward = Vector3.forward; return Vector3.zero; }
            Vector3 result = CurrentRoute.Sample(RouteDistance, out forward);
            forward = SmoothedForward(); return result;
        }
        Vector3 SmoothedForward()
        {
            if (CurrentRoute == null) return Vector3.forward;
            Vector3 ignored;
            Vector3 a = CurrentRoute.Sample(Mathf.Max(0f, RouteDistance - .35f), out ignored);
            Vector3 b = CurrentRoute.Sample(Mathf.Min(CurrentRoute.Length, RouteDistance + .55f), out ignored);
            Vector3 delta = b - a;
            if (delta.sqrMagnitude > .00001f) return delta.normalized;
            CurrentRoute.Sample(RouteDistance, out ignored); return ignored;
        }

        /// <summary>毎フレーム1回進める。止まったフレームでも、進めるのは最大 0.1 秒分。</summary>
        public void Tick(float deltaTime, float metresPerSecond)
        {
            if (LastTickFrame == Time.frameCount) return;
            LastTickSeconds = 0f; LastTickFrame = Time.frameCount;
            if (!IsRunning || !HospitalDefinition.Finite(deltaTime) || deltaTime <= 0f || !HospitalDefinition.Finite(metresPerSecond) || metresPerSecond <= 0f) return;
            float cruise = Mathf.Min(metresPerSecond, MaximumFairSpeed);
            lastCruise = cruise;
            float remaining = Mathf.Min(deltaTime, .1f), beforeElapsed = ElapsedSeconds;
            int token = generation, guard = 0;
            // 1/60 秒以下の刻みで進め、扉・給水台・経路の終わりを飛び越えない。
            // リスナーがステージを作り直すと generation が変わるので、その時点で打ち切る。
            while (remaining > .000001f && IsRunning && generation == token && guard++ < 256)
            {
                float dt = Mathf.Min(remaining, 1f / 60f);
                if (refillInService)
                {
                    remaining -= StepRefillService(dt, cruise);
                    continue;
                }
                if (!ArmDoorAhead(cruise, token)) break;

                float before = RouteDistance;
                float acceleration = 0f;
                if (activeDoor != null) acceleration = StepThroughDoor(dt);
                else
                {
                    StepAlongRoute(ref dt, cruise);
                    // 進む距離がない＝給水台の位置で止まった。
                    if (dt <= .000001f && AtRefillPoint()) { BeginRefillService(); continue; }
                }
                TravelledDistance += Mathf.Max(0f, RouteDistance - before);
                ElapsedSeconds += dt; remaining -= dt;
                AdvanceWorld(dt, cruise, acceleration);
                EvaluateEncounters(token);
                if (generation != token || !IsRunning) break;
                if (AtRefillPoint()) { BeginRefillService(); continue; }
                if (RouteDistance + .00001f >= CurrentRoute.Length && !FinishRoute()) break;
            }
            if (generation == token)
            {
                LastTickSeconds = ElapsedSeconds - beforeElapsed;
                onMotion.Invoke(MotionAcceleration);
            }
        }

        // 給水中の1刻み。プレイヤーは止まり、扉・カート・揺れの時間だけが進む。進めた秒数を返す。
        float StepRefillService(float dt, float cruise)
        {
            dt = Mathf.Min(dt, RefillRemaining);
            RefillRemaining = Mathf.Max(0f, RefillRemaining - dt);
            ElapsedSeconds += dt; CurrentSpeed = 0f;
            AdvanceWorld(dt, cruise, 0f);
            if (RefillRemaining <= .00001f)
            {
                refillInService = false; RefillsPerformed++;
                onRefill.Invoke(Definition.refill.amount);
            }
            return dt;
        }

        // 次の扉の手前に着いたら、警告を出して通過を始める。リスナーがステージを止めたら false。
        bool ArmDoorAhead(float cruise, int token)
        {
            if (activeDoor != null) return true;
            var door = NextDoor();
            if (door == null || RouteDistance + .00001f < door.definition.approachDistanceAlongRoute) return true;
            door.started = true;
            // 外部から動かすプレイヤーは、扉が開いている間にそのまま通り抜ける。
            if (!UseExternalProgress) { activeDoor = door; door.timeline.Start(cruise); }
            DoorPassFeedback = "";
            Play(doorChimeClip); onWarning.Invoke("door:" + door.definition.id);
            return generation == token && IsRunning;
        }

        // 扉の通過中の1刻み。距離と速さは扉のタイムラインに従う。加速度を返す。
        float StepThroughDoor(float dt)
        {
            var door = activeDoor;
            // 通過の処理は、独立して動く扉の時計を操作しない。
            door.timeline.Advance(dt);
            RouteDistance = door.timeline.Distance; CurrentSpeed = door.timeline.Speed;
            if (!door.counted && RouteDistance >= door.definition.clearDistanceAlongRoute) { door.counted = true; DoorsPassed++; }
            if (door.timeline.Phase == HospitalDoorTimeline.DoorPhase.Complete) activeDoor = null;
            return door.timeline.Acceleration;
        }

        // 扉の外の1刻み。次の扉・給水台・経路の終わりを越えないよう、dt を縮めることがある。
        void StepAlongRoute(ref float dt, float cruise)
        {
            float boundary = CurrentRoute.Length;
            var nextDoor = NextDoor();
            if (nextDoor != null && !UseExternalProgress) boundary = Mathf.Min(boundary, nextDoor.definition.approachDistanceAlongRoute);
            var refill = Definition.refill;
            // 外部から動かすプレイヤーは、給水台に着くことで給水を始める（TryStartRefill を参照）。
            if (!UseExternalProgress && !refillConsumed && refill != null && refill.routeId == CurrentRoute.id)
                boundary = Mathf.Min(boundary, refill.distanceAlongRoute);
            if (UseExternalProgress)
            {
                RouteDistance = Mathf.Min(boundary, Mathf.Max(RouteDistance, ExternalDistance)); CurrentSpeed = cruise;
                foreach (var door in doors)
                    if (!door.counted && door.started && door.definition.routeId == CurrentRoute.id && RouteDistance >= door.definition.clearDistanceAlongRoute) { door.counted = true; DoorsPassed++; }
            }
            else
            {
                dt = Mathf.Min(dt, Mathf.Max(0f, boundary - RouteDistance) / cruise);
                RouteDistance = Mathf.Min(boundary, RouteDistance + cruise * dt); CurrentSpeed = cruise;
            }
        }

        // 自分で歩くプレイヤーが、まだ使っていない給水台の位置にいるか。
        bool AtRefillPoint()
        {
            var refill = Definition.refill;
            return !UseExternalProgress && !refillConsumed && refill != null && refill.routeId == CurrentRoute.id
                && Mathf.Abs(RouteDistance - refill.distanceAlongRoute) < .0001f;
        }

        // 1回だけの給水停止を始める。
        void BeginRefillService()
        {
            refillConsumed = true; refillInService = true;
            RefillRemaining = Mathf.Max(0f, Definition.refill.holdSeconds); Play(refillClip);
        }

        // プレイヤーの移動と関係なく進む物（扉の周期・カート・カップの揺れ）を dt だけ進める。
        void AdvanceWorld(float dt, float cruise, float acceleration)
        {
            AdvanceDoorCycles(dt);
            AdvanceActorClocks(dt); UpdateActors(CurrentRoute.id, RouteDistance, cruise);
            UpdateMotion(dt, acceleration);
        }

        public bool RefillAvailable { get { return IsReady && !refillConsumed && !refillInService && Definition.refill != null; } }

        /// <summary>給水台の前に立っている外部のプレイヤーのために、1回だけの給水停止を今始める。</summary>
        public bool TryStartRefill()
        {
            if (!IsRunning || refillConsumed || refillInService || Definition.refill == null) return false;
            BeginRefillService();
            return true;
        }

        // 最後の経路が終わったときは false を返す。
        bool FinishRoute()
        {
            RouteDistance = CurrentRoute.Length;
            if (Definition.sequence[sequenceIndex].kind == "choice") CompletedChoices++;
            sequenceIndex++;
            if (sequenceIndex >= Definition.sequence.Length)
            {
                IsFinished = true; CurrentSpeed = 0f; MotionAcceleration = Vector2.zero;
                Play(arrivalClip); onGoal.Invoke();
                return false;
            }
            EnterStep(true);
            return true;
        }

        DoorRun NextDoor()
        {
            DoorRun next = null;
            foreach (var door in doors)
                if (!door.started && door.definition.routeId == CurrentRoute.id && (next == null || door.definition.approachDistanceAlongRoute < next.definition.approachDistanceAlongRoute)) next = door;
            return next;
        }
        // 到着に合わせる扉の待機姿勢："wait" は閉じた状態の始まり、"squeeze" は全開の保持の終わり。
        // どちらも止まって見えるので、作動させても急に動かない。
        void RestArrivalDoor(DoorRun door)
        {
            var data = door.definition;
            door.pattern = null; door.armed = false; door.delay = 0f;
            if (data.arrivalPatterns == null || data.arrivalPatterns.Length == 0) return;
            door.pattern = data.arrivalPatterns[UnityEngine.Random.Range(0, data.arrivalPatterns.Length)];
            door.armed = true;
            door.timeline.SetCycleClock(door.pattern == "squeeze"
                ? data.closedSeconds + data.openingSeconds + data.holdSeconds - .001f : 0f);
        }
        // プレイヤーがきっかけを過ぎた：通常の速さで動く周期が、扉の面に着いたときにパターンの状態になるだけ待つ。
        void TriggerArrivalDoor(DoorRun door)
        {
            var data = door.definition;
            float secondsToPlane = Mathf.Max(0f, data.planeDistanceAlongRoute - RouteDistance) / Mathf.Max(.1f, lastCruise);
            float runNeeded = door.pattern == "squeeze"
                ? .001f + data.squeezeClosingProgress * data.closingSeconds  // 全開の保持の終わりから閉まる途中へ
                : Mathf.Max(.05f, data.closedSeconds - data.waitLeadSeconds);  // 閉じた状態の始まりから
            door.delay = Mathf.Max(0f, secondsToPlane - runNeeded);
            door.armed = false;
        }
        void AdvanceDoorCycles(float seconds)
        {
            foreach (var door in doors)
            {
                if (door.armed)
                {
                    if (door.definition.routeId == CurrentRoute.id && RouteDistance >= door.definition.arrivalTriggerDistance) TriggerArrivalDoor(door);
                    else { if (door.visual) door.visual.SetOpenness(door.timeline.Openness); continue; }
                }
                float step = seconds;
                if (door.delay > 0f) { float used = Mathf.Min(door.delay, step); door.delay -= used; step -= used; }
                // 開いている、または閉まりかけの扉は、戸口に人がいる間は待つ。
                var cycle = door.timeline.CyclePhase;
                bool holdOpen = (cycle == HospitalDoorTimeline.CycleState.Open || cycle == HospitalDoorTimeline.CycleState.Closing) && PlayerInDoorway(door);
                if (!holdOpen && step > 0f) door.timeline.AdvanceCycle(step);
                if (door.visual) door.visual.SetOpenness(door.timeline.Openness);
                bool opened = door.timeline.OpeningCount > door.openingsPlayed, closed = door.timeline.ClosingCount > door.closingsPlayed;
                door.openingsPlayed = door.timeline.OpeningCount; door.closingsPlayed = door.timeline.ClosingCount;
                // 選ばなかった経路の遠い扉の音を、2D の合図用の音源で鳴らさない。
                bool nearby = door == activeDoor || (UseExternalProgress && door.started && !door.counted);
                if (nearby && (opened || (closed && !UseExternalProgress))) Play(doorMotorClip);
            }
        }
        // 体がすでに隙間に収まっているときだけ true。半分閉じた扉板に押し付けているだけで止めると、扉が二度と開かなくなる。
        bool PlayerInDoorway(DoorRun run)
        {
            if (!UseExternalProgress) return false;
            HospitalDoor door = run.definition;
            Vector3 normal = Quaternion.Euler(0f, door.yaw, 0f) * Vector3.forward;
            Vector3 offset = ExternalPosition - HospitalDefinition.Vector(door.position);
            offset.y = 0f;
            if (Mathf.Abs(Vector3.Dot(offset, normal)) > .7f) return false;
            float gapHalfWidth = (run.visual ? run.visual.slideDistance : door.clearWidth * .5f) * run.timeline.Openness;
            return Mathf.Abs(Vector3.Dot(offset, Vector3.Cross(Vector3.up, normal))) + .25f <= gapHalfWidth;
        }
        void UpdateMotion(float dt, float forwardAcceleration)
        {
            if (dt <= .000001f) return;
            Vector3 forward = SmoothedForward();
            float signedTurn = Mathf.Atan2(Vector3.Cross(previousForward, forward).y, Mathf.Clamp(Vector3.Dot(previousForward, forward), -1f, 1f));
            float lateralTarget = Mathf.Clamp(CurrentSpeed * signedTurn / dt, -.45f, .45f);
            lateralAcceleration = Mathf.Lerp(lateralAcceleration, lateralTarget, 1f - Mathf.Exp(-6f * dt));
            MotionAcceleration = new Vector2(lateralAcceleration, forwardAcceleration);
            previousForward = forward;
        }
        void EnterStep(bool notify)
        {
            var step = Definition.sequence[sequenceIndex]; string routeId = step.id;
            if (step.kind == "choice")
            {
                var choice = Definition.Choice(step.id);
                string side = pendingChoiceId == choice.id ? pendingSide : choice.safeSide;
                routeId = side == "left" ? choice.leftRoute : choice.rightRoute;
                selections.Add(choice.id + ":" + side); pendingChoiceId = pendingSide = null;
            }
            CurrentRoute = Definition.Route(routeId); RouteDistance = 0f;
            ExternalDistance = 0f;  // この距離は前の経路で測った値
            UpdateActors(CurrentRoute.id, 0f);
            if (notify && step.kind == "choice") onRouteSelected.Invoke(routeId);
        }
        void EvaluateEncounters(int token)
        {
            if (Definition.encounters == null) return;
            foreach (var e in Definition.encounters)
            {
                if (e.routeId != CurrentRoute.id) continue;
                if (RouteDistance >= e.warningDistanceAlongRoute && warned.Add(e.id))
                {
                    LastEncounterId = e.id; Play(warningCartClip); onWarning.Invoke(e.id);
                    actorClocks[e.id] = 0f;
                    if (generation != token || !IsRunning) return;
                }
                if (RouteDistance >= e.impactDistanceAlongRoute && impacted.Add(e.id))
                {
                    LastEncounterId = e.id; onDisturbance.Invoke(e.strength * (e.direction < 0f ? -1f : 1f));
                    if (generation != token || !IsRunning) return;
                }
            }
        }
        void Play(AudioClip clip)
        {
            if (clip && warningAudioSource) warningAudioSource.PlayOneShot(clip, Mathf.Clamp01(cueVolume));
        }
        void CreateDoors()
        {
            doors.Clear(); doorLeaves.Clear(); doorLeafColliders.Clear();
            if (Definition.doors == null) return;
            if (doorVisuals == null || doorVisuals.Length == 0) doorVisuals = GetComponentsInChildren<HospitalDoorVisual>(true);
            foreach (var data in Definition.doors)
            {
                HospitalDoorVisual visual = null;
                foreach (var candidate in doorVisuals) if (candidate && candidate.doorId == data.id)
                {
                    if (visual) throw new InvalidOperationException("Duplicate door visual: " + data.id);
                    visual = candidate;
                }
                if (!visual || !visual.leftLeaf || !visual.rightLeaf)
                    throw new InvalidOperationException("Missing sliding door leaves: " + data.id + ". Build the supplied environment prefab.");
                visual.CaptureClosedPose();
                var run = new DoorRun { definition = data, visual = visual,
                    timeline = new HospitalDoorTimeline(data.approachDistanceAlongRoute, data.stopDistanceAlongRoute, data.clearDistanceAlongRoute,
                        data.openingSeconds, data.holdSeconds, data.closingSeconds, data.restartSeconds,
                        data.closedSeconds, data.phaseOffsetSeconds) };
                doors.Add(run);
                foreach (Transform leaf in new[] { visual.leftLeaf, visual.rightLeaf })
                {
                    Collider leafCollider = leaf.GetComponent<Collider>();
                    if (leafCollider == null || doorLeaves.ContainsKey(leafCollider)) continue;
                    doorLeaves.Add(leafCollider, run); doorLeafColliders.Add(leafCollider);
                }
            }
        }
        void CreateActors()
        {
            if (Definition.encounters == null || actors.Count > 0) return;
            actorRoot = new GameObject("Hospital runtime carts").transform; actorRoot.SetParent(transform, false);
            foreach (var e in Definition.encounters)
            {
                if (e.kind != "cart") continue;
                if (!cartTemplate) throw new InvalidOperationException("Assign the hospital cart template.");
                string id = string.IsNullOrEmpty(e.actorId) ? e.id : e.actorId;
                if (actors.ContainsKey(id)) continue;
                Transform instance = Instantiate(cartTemplate.gameObject, actorRoot, false).transform;
                instance.name = id; instance.gameObject.SetActive(true); actors.Add(id, instance);
                AddSolidBody(instance, id);
            }
        }
        // カートのモデルにはコライダーがない。レンダラー全体を囲む箱をキネマティックな体に付け（PoseActor で動かす）、
        // CharacterController がすり抜けないようにする。
        void AddSolidBody(Transform cart, string actorId)
        {
            Renderer[] renderers = cart.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;
            Bounds local = new Bounds();
            bool any = false;
            foreach (Renderer r in renderers)
            {
                Bounds b = r.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 p = cart.InverseTransformPoint(r.transform.TransformPoint(corner));
                    if (!any) { local = new Bounds(p, Vector3.zero); any = true; } else local.Encapsulate(p);
                }
            }
            BoxCollider box = cart.gameObject.AddComponent<BoxCollider>();
            box.center = local.center; box.size = local.size;
            Rigidbody body = cart.gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true; body.useGravity = false;
            actorColliders.Add(box);
            colliderActorIds[box] = actorId;
        }
        /// <summary>
        /// カートのコライダーが今動いている理由のイベント。現在の経路上で警告済み（時計が動いている）のうち、最後に警告したもの。
        /// 止まっているカートなら null。
        /// </summary>
        public HospitalEncounter CartEncounterFor(Collider cart)
        {
            bool moving;
            return CartEncounterFor(cart, out moving);
        }
        /// <summary>上と同じ。moving はカートがまだ終点 B に着いていないか。</summary>
        public HospitalEncounter CartEncounterFor(Collider cart, out bool moving)
        {
            moving = false;
            string actorId;
            if (!IsReady || cart == null || Definition.encounters == null || !colliderActorIds.TryGetValue(cart, out actorId)) return null;
            HospitalEncounter best = null; float bestClock = float.PositiveInfinity;
            foreach (var e in Definition.encounters)
            {
                float clock;
                if (e.routeId != CurrentRoute.id || (string.IsNullOrEmpty(e.actorId) ? e.id : e.actorId) != actorId) continue;
                if (!actorClocks.TryGetValue(e.id, out clock) || clock >= bestClock) continue;
                best = e; bestClock = clock;
            }
            if (best != null)
            {
                // PoseActor と同じ計算。カートが B に着くのは位相 1 + |B − 交点| / |交点 − A| のとき。
                Vector3 a = HospitalDefinition.Vector(best.pointA), b = HospitalDefinition.Vector(best.pointB), forward;
                Vector3 crossing = Definition.Route(best.routeId).Sample(best.crossingDistanceAlongRoute > 0f ? best.crossingDistanceAlongRoute : best.impactDistanceAlongRoute, out forward);
                float before = Mathf.Max(.001f, Vector3.Distance(a, crossing));
                float endPhase = 1f + Vector3.Distance(crossing, b) / before;
                float span = Mathf.Max(.001f, best.impactDistanceAlongRoute - best.warningDistanceAlongRoute);
                moving = lastCruise > 0f && bestClock * lastCruise / span < endPhase;
            }
            return best;
        }
        void AdvanceActorClocks(float dt)
        {
            if (actorClocks.Count == 0) return;
            var keys = new List<string>(actorClocks.Keys);
            foreach (string key in keys) actorClocks[key] += dt;
        }
        void ResetActors() { if (Definition.encounters != null) foreach (var e in Definition.encounters) PoseActor(e, 0f); }
        void UpdateActors(string routeId, float distance, float cruise = 0f)
        {
            if (Definition.encounters == null) return;
            foreach (var e in Definition.encounters)
            {
                if (e.routeId != routeId) continue;
                // 巡航速度で歩くプレイヤーにとっては以前と同じ時間だが、距離ではなく時間で動かす。
                float clock;
                float actorDistance = UseExternalProgress && cruise > 0f && actorClocks.TryGetValue(e.id, out clock)
                    ? e.warningDistanceAlongRoute + clock * cruise : distance;
                PoseActor(e, actorDistance);
            }
        }
        void PoseActor(HospitalEncounter e, float distance)
        {
            string id = string.IsNullOrEmpty(e.actorId) ? e.id : e.actorId;
            Transform actor; if (!actors.TryGetValue(id, out actor) || !actor) return;
            Vector3 a = HospitalDefinition.Vector(e.pointA), b = HospitalDefinition.Vector(e.pointB), forward;
            Vector3 crossing = Definition.Route(e.routeId).Sample(e.crossingDistanceAlongRoute > 0f ? e.crossingDistanceAlongRoute : e.impactDistanceAlongRoute, out forward);
            float before = Vector3.Distance(a, crossing);
            float phase = Mathf.Max(0f, distance - e.warningDistanceAlongRoute) / Mathf.Max(.001f, e.impactDistanceAlongRoute - e.warningDistanceAlongRoute);
            actor.localPosition = phase <= 1f ? Vector3.Lerp(a, crossing, phase) : Vector3.MoveTowards(crossing, b, (phase - 1f) * before);
            Vector3 delta = b - a; delta.y = 0f;
            if (delta.sqrMagnitude > .0001f) actor.localRotation = Quaternion.LookRotation(delta, Vector3.up);
        }
        void OnDisable()
        {
            IsPaused = true;
            if (warningAudioSource) warningAudioSource.Stop();
        }
    }
}
