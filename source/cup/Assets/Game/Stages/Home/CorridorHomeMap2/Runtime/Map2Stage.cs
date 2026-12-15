using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace CorridorHomeMap2
{
    [Serializable] public sealed class Map2StringEvent : UnityEvent<string> { }
    [Serializable] public sealed class Map2FloatEvent : UnityEvent<float> { }

    /// <summary>
    /// Map 2 の経路の進み具合と、用意したイベントの時間割だけを持つ。
    /// 揺れは符号付きの正規化した合図で、製品の水量を直接減らさない。
    /// Tick は付属のデモ用移動から呼ぶ。既存の IMU・水量・スコア・ミキサー・シーン遷移を使うには、移動部分をプロジェクト用のアダプターに置き換える。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Map2Stage : MonoBehaviour
    {
        public TextAsset definitionAsset;
        public Transform childTemplate, vacuumTemplate;
        [Header("警告音の専用音源（BGM用の音源は使わない）")]
        public AudioSource warningAudioSource;
        public AudioClip warningChildClip, warningVacuumClip, warningBooksClip;
        [Range(0f, 1f)] public float warningVolume = .7f;
        [Header("ゲーム進行への通知")]
        public Map2StringEvent onWarning = new Map2StringEvent();
        public Map2FloatEvent onDisturbance = new Map2FloatEvent();
        public Map2FloatEvent onRefill = new Map2FloatEvent();
        public Map2StringEvent onRouteSelected = new Map2StringEvent();
        public UnityEvent onGoal = new UnityEvent();
        public UnityEvent onReset = new UnityEvent();

        public Map2Definition Definition { get; private set; }
        public Map2Route CurrentRoute { get; private set; }
        public float RouteDistance { get; private set; }
        public float TravelledDistance { get; private set; }
        public float ElapsedSeconds { get; private set; }
        public float LastTickSeconds { get; private set; }
        public int LastTickFrame { get; private set; } = -1;
        public float RefillRemaining { get; private set; }
        public int RefillsPerformed { get; private set; }
        public bool IsReady { get { return Definition != null && CurrentRoute != null; } }
        public bool HasStarted { get; private set; }
        public bool IsPaused { get; private set; } = true;
        public bool IsFinished { get; private set; }
        public bool IsRunning { get { return IsReady && HasStarted && !IsPaused && !IsFinished; } }
        public string Error { get; private set; }
        public string LastEncounterId { get; private set; }
        public int CompletedChoices { get; private set; }
        public string RouteHistory { get { return string.Join(" / ", selections.ToArray()); } }
        public float MaximumFairSpeed { get; private set; } = 1.1f;
        public Map2Encounter ActiveEncounter
        {
            get
            {
                if (!IsReady || Definition.encounters == null) return null;
                foreach (var value in Definition.encounters)
                    if (value.routeId == CurrentRoute.id && RouteDistance >= value.warningDistanceAlongRoute && RouteDistance <= value.endDistanceAlongRoute)
                        return value;
                return null;
            }
        }
        public Map2Choice PreviewChoice
        {
            get
            {
                if (!IsReady || sequenceIndex + 1 >= Definition.sequence.Length) return null;
                var next = Definition.sequence[sequenceIndex + 1];
                if (next.kind != "choice") return null;
                var choice = Definition.Choice(next.id);
                return CurrentRoute.Length - RouteDistance <= choice.previewDistance ? choice : null;
            }
        }
        public string PreviewSide
        {
            get { var choice = PreviewChoice; return choice == null ? "" : pendingChoiceId == choice.id ? pendingSide : choice.safeSide; }
        }

        readonly HashSet<string> warned = new HashSet<string>();
        readonly HashSet<string> impacted = new HashSet<string>();
        readonly List<string> selections = new List<string>();
        readonly Dictionary<string, ActorPose> actors = new Dictionary<string, ActorPose>();
        int sequenceIndex, generation;
        string pendingChoiceId, pendingSide;
        bool refillConsumed, refillInService;
        Transform actorRoot;

        sealed class ActorPose
        {
            public Transform root, armL, armR, legL, legR;
            public Quaternion armLRest, armRRest, legLRest, legRRest;
        }

        void Awake() { Initialize(); }
        public bool Initialize()
        {
            if (Definition != null) return true;
            try
            {
                if (!definitionAsset) throw new InvalidOperationException("Assign CorridorHomeMap2_Gameplay.json to Map2Stage.definitionAsset.");
                Definition = Map2Definition.Parse(definitionAsset.text);
                MaximumFairSpeed = 2f;
                if (Definition.encounters != null) foreach (var e in Definition.encounters)
                    MaximumFairSpeed = Mathf.Min(MaximumFairSpeed, (e.impactDistanceAlongRoute - e.warningDistanceAlongRoute) / 1.2f);
                MaximumFairSpeed = Mathf.Max(.1f, MaximumFairSpeed);
                if (warningAudioSource)
                {
                    warningAudioSource.playOnAwake = false; warningAudioSource.loop = false;
                    warningAudioSource.spatialBlend = 0f;
                }
                CreateActors(); ResetRun(); Error = null; return true;
            }
            catch (Exception exception)
            {
                Error = exception.Message; Definition = null; CurrentRoute = null;
                Debug.LogError("Map 2 could not initialize: " + Error, this); return false;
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
            HasStarted = false; IsPaused = true;
            if (warningAudioSource) warningAudioSource.Stop();
        }
        public void ResetRun()
        {
            if (Definition == null) { Initialize(); return; }
            generation++;
            HasStarted = false; IsPaused = true; IsFinished = false;
            sequenceIndex = 0; RouteDistance = TravelledDistance = ElapsedSeconds = RefillRemaining = 0f;
            LastTickSeconds = 0f; LastTickFrame = -1;
            RefillsPerformed = CompletedChoices = 0;
            pendingChoiceId = pendingSide = LastEncounterId = null;
            refillConsumed = refillInService = false;
            warned.Clear(); impacted.Clear(); selections.Clear();
            if (warningAudioSource) warningAudioSource.Stop();
            EnterStep(false);
            ResetActors();
            onReset.Invoke();
        }
        public void SelectLeft() { TryChoose("left"); }
        public void SelectRight() { TryChoose("right"); }
        public bool TryChoose(string side)
        {
            var choice = PreviewChoice;
            if (!IsRunning || choice == null || (side != "left" && side != "right")) return false;
            pendingChoiceId = choice.id; pendingSide = side; return true;
        }
        public Vector3 SampleLocalPosition(out Vector3 forward)
        {
            if (!IsReady) { forward = Vector3.forward; return Vector3.zero; }
            return CurrentRoute.Sample(RouteDistance, out forward);
        }

        /// <summary>用意した時間割を、一定の歩く速さで進める。全体の時間や入力の設定は変えない。</summary>
        public void Tick(float deltaTime, float metresPerSecond)
        {
            LastTickSeconds = 0f; LastTickFrame = Time.frameCount;
            if (!IsRunning || !Map2Definition.Finite(deltaTime) || deltaTime <= 0f || !Map2Definition.Finite(metresPerSecond) || metresPerSecond <= 0f) return;
            float speed = Mathf.Min(metresPerSecond, MaximumFairSpeed);
            // 止まったフレームで、警告と衝撃を一度に消費しないようにする。
            // デモのカップの物理はすべて LastTickSeconds を使い、時刻をそろえる。
            float remaining = Mathf.Min(deltaTime, .1f), beforeElapsed = ElapsedSeconds;
            int token = generation, guard = 0;
            while (remaining > .000001f && IsRunning && generation == token && guard++ < 128)
            {
                if (refillInService)
                {
                    float serviceTime = Mathf.Min(remaining, RefillRemaining);
                    RefillRemaining -= serviceTime; remaining -= serviceTime; ElapsedSeconds += serviceTime;
                    if (RefillRemaining <= .00001f)
                    {
                        refillInService = false; RefillRemaining = 0f; RefillsPerformed++;
                        onRefill.Invoke(Definition.refill.amount);
                    }
                    continue;
                }
                float boundary = CurrentRoute.Length;
                var refill = Definition.refill;
                bool serviceAhead = !refillConsumed && refill != null && refill.routeId == CurrentRoute.id;
                if (serviceAhead) boundary = Mathf.Min(boundary, refill.distanceAlongRoute);
                float distance = Mathf.Min(speed * remaining, Mathf.Max(0f, boundary - RouteDistance));
                float usedTime = distance / speed;
                float previous = RouteDistance;
                RouteDistance += distance; TravelledDistance += distance;
                remaining -= usedTime; ElapsedSeconds += usedTime;
                UpdateActors(CurrentRoute.id, RouteDistance);
                EvaluateEncounters(previous, RouteDistance, token);
                if (generation != token || !IsRunning) break;
                if (RouteDistance + .00001f < boundary) break;
                if (serviceAhead && Mathf.Abs(RouteDistance - refill.distanceAlongRoute) < .001f)
                {
                    refillConsumed = true; refillInService = true;
                    RefillRemaining = Mathf.Max(0f, refill.holdSeconds);
                    continue;
                }
                if (Definition.sequence[sequenceIndex].kind == "choice") CompletedChoices++;
                sequenceIndex++;
                if (sequenceIndex >= Definition.sequence.Length)
                {
                    IsFinished = true;
                    if (warningAudioSource) warningAudioSource.Stop();
                    onGoal.Invoke(); break;
                }
                EnterStep(true);
            }
            if (generation == token) LastTickSeconds = ElapsedSeconds - beforeElapsed;
        }

        void EnterStep(bool notify)
        {
            var step = Definition.sequence[sequenceIndex];
            string routeId = step.id;
            if (step.kind == "choice")
            {
                var choice = Definition.Choice(step.id);
                string side = pendingChoiceId == choice.id ? pendingSide : choice.safeSide;
                routeId = side == "left" ? choice.leftRoute : choice.rightRoute;
                selections.Add(choice.id + ":" + side);
                pendingChoiceId = pendingSide = null;
            }
            CurrentRoute = Definition.Route(routeId); RouteDistance = 0f;
            UpdateActors(CurrentRoute.id, 0f);
            if (notify && step.kind == "choice") onRouteSelected.Invoke(routeId);
        }
        void EvaluateEncounters(float previous, float current, int token)
        {
            if (Definition.encounters == null) return;
            foreach (var encounter in Definition.encounters)
            {
                if (encounter.routeId != CurrentRoute.id) continue;
                if (current >= encounter.warningDistanceAlongRoute && warned.Add(encounter.id))
                {
                    LastEncounterId = encounter.id;
                    AudioClip clip = encounter.kind == "child" ? warningChildClip : encounter.kind == "vacuum" ? warningVacuumClip : warningBooksClip;
                    if (clip && warningAudioSource) warningAudioSource.PlayOneShot(clip, Mathf.Clamp01(warningVolume));
                    onWarning.Invoke(encounter.id);
                    if (generation != token || !IsRunning) return;
                }
                if (current >= encounter.impactDistanceAlongRoute && impacted.Add(encounter.id))
                {
                    LastEncounterId = encounter.id;
                    onDisturbance.Invoke(encounter.strength * (encounter.direction < 0f ? -1f : 1f));
                    if (generation != token || !IsRunning) return;
                }
            }
        }
        void CreateActors()
        {
            if (Definition.encounters == null || actors.Count > 0) return;
            actorRoot = new GameObject("Map 2 runtime actors").transform; actorRoot.SetParent(transform, false);
            foreach (var encounter in Definition.encounters)
            {
                if (encounter.kind != "child" && encounter.kind != "vacuum") continue;
                Transform template = encounter.kind == "child" ? childTemplate : vacuumTemplate;
                if (!template) { Debug.LogWarning("Map 2 actor template is missing: " + encounter.kind, this); continue; }
                string id = string.IsNullOrEmpty(encounter.actorId) ? encounter.id : encounter.actorId;
                if (actors.ContainsKey(id)) continue;
                Transform instance = Instantiate(template.gameObject, actorRoot, false).transform;
                instance.name = id; instance.gameObject.SetActive(true);
                var pose = new ActorPose { root = instance, armL = instance.Find("Child_ArmL"), armR = instance.Find("Child_ArmR"), legL = instance.Find("Child_LegL"), legR = instance.Find("Child_LegR") };
                pose.armLRest = Rest(pose.armL); pose.armRRest = Rest(pose.armR); pose.legLRest = Rest(pose.legL); pose.legRRest = Rest(pose.legR);
                actors.Add(id, pose);
            }
        }
        static Quaternion Rest(Transform value) { return value ? value.localRotation : Quaternion.identity; }
        void ResetActors()
        {
            if (Definition.encounters == null) return;
            foreach (var encounter in Definition.encounters) PoseActor(encounter, 0f);
        }
        void UpdateActors(string routeId, float distance)
        {
            if (Definition.encounters == null) return;
            foreach (var encounter in Definition.encounters) if (encounter.routeId == routeId) PoseActor(encounter, distance);
        }
        void PoseActor(Map2Encounter encounter, float distance)
        {
            string id = string.IsNullOrEmpty(encounter.actorId) ? encounter.id : encounter.actorId;
            ActorPose pose;
            if (!actors.TryGetValue(id, out pose) || !pose.root) return;
            Vector3 a = Map2Definition.Vector(encounter.pointA), b = Map2Definition.Vector(encounter.pointB);
            // 横切りは非対称なことがあるので、実際の経路との交点を求める。
            // 動く物は揺れが起きる瞬間にちょうどそこへ着き、その後は同じ速さで進む（揺れの終わりに B へ急がない）。
            Vector3 forward;
            Vector3 impact = Definition.Route(encounter.routeId).Sample(encounter.impactDistanceAlongRoute, out forward);
            float before = Vector3.Distance(a, impact), after = Vector3.Distance(impact, b);
            float phase = Mathf.Max(0f, distance - encounter.warningDistanceAlongRoute) /
                Mathf.Max(.001f, encounter.impactDistanceAlongRoute - encounter.warningDistanceAlongRoute);
            pose.root.localPosition = phase <= 1f ? Vector3.Lerp(a, impact, phase) : Vector3.MoveTowards(impact, b, (phase - 1f) * before);
            float walked = Mathf.Clamp(phase * before, 0f, before + after);
            float t = walked / Mathf.Max(.001f, before + after);
            Vector3 delta = b - a; delta.y = 0f;
            if (delta.sqrMagnitude > .0001f) pose.root.localRotation = Quaternion.LookRotation(delta, Vector3.up);
            float angle = t > 0f && t < 1f ? Mathf.Sin(t * Mathf.PI * 6f) * 25f : 0f;
            if (pose.armL) pose.armL.localRotation = pose.armLRest * Quaternion.Euler(angle, 0f, 0f);
            if (pose.armR) pose.armR.localRotation = pose.armRRest * Quaternion.Euler(-angle, 0f, 0f);
            if (pose.legL) pose.legL.localRotation = pose.legLRest * Quaternion.Euler(-angle, 0f, 0f);
            if (pose.legR) pose.legR.localRotation = pose.legRRest * Quaternion.Euler(angle, 0f, 0f);
        }
        void OnDisable() { IsPaused = true; if (warningAudioSource) warningAudioSource.Stop(); }
    }
}
