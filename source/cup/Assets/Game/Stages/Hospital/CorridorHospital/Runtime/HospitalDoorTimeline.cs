using System;

namespace CorridorHospital
{
    /// <summary>
    /// 扉ごとに独立して繰り返す開閉の時計と、プレイヤーの通過。
    /// AdvanceCycle はステージが動いている間すべての扉で呼び、Advance はこの扉に着いたプレイヤーだけを進める。
    /// 完全に開いている安全な時間に、新しい TryPass の入力が必要。
    /// 単位は m・秒・m/s・m/s²。どちらも Unity のフレームや入力の API を使わない。
    /// </summary>
    public sealed class HospitalDoorTimeline
    {
        // 旧来の段階名は互換のために残す。開閉の周期は別の状態で持つ。
        public enum DoorPhase { Waiting, Decelerating, Opening, Holding, Accelerating, Passing, Closing, Complete, WaitingForInput }
        public enum CycleState { Closed, Opening, Open, Closing }
        public DoorPhase Phase { get; private set; }
        public CycleState CyclePhase { get; private set; }
        public float Distance { get; private set; }
        public float Speed { get; private set; }
        public float Acceleration { get; private set; }
        public float Openness { get; private set; }
        public float PhaseSeconds { get; private set; }
        public float CycleSeconds { get; private set; }
        public float CyclePhaseSeconds { get; private set; }
        public float CycleDuration { get { return closedSeconds + openSeconds + holdSeconds + closeSeconds; } }
        public float OpenSecondsRemaining { get { return CyclePhase == CycleState.Open ? Math.Max(0f, holdSeconds - CyclePhaseSeconds) : 0f; } }
        public float RequiredPassSeconds { get; private set; }
        public float PassWindowRemaining { get { return Math.Max(0f, OpenSecondsRemaining - RequiredPassSeconds - PassageMarginSeconds); } }
        public bool CanPass { get { return Phase == DoorPhase.WaitingForInput && CyclePhase == CycleState.Open && OpenSecondsRemaining >= RequiredPassSeconds + PassageMarginSeconds; } }
        public int OpeningCount { get; private set; }
        public int ClosingCount { get; private set; }
        public float MinimumClosingDistance { get; private set; }
        public const float PassageMarginSeconds = .15f;

        readonly float approach, stop, clear, openSeconds, holdSeconds, closeSeconds, restartSeconds, closedSeconds, phaseOffset;
        double cycleClock;
        float cruise, brakeSeconds, accelerationToClear;

        public HospitalDoorTimeline(float approachDistance, float stopDistance, float clearDistance,
            float openingDuration, float holdDuration, float closingDuration, float restartDuration = 1.8f,
            float closedDuration = 2f, float phaseOffset = 0f)
        {
            if (!Finite(approachDistance) || !Finite(stopDistance) || !Finite(clearDistance) ||
                stopDistance <= approachDistance || clearDistance <= stopDistance ||
                !Finite(openingDuration) || openingDuration <= 0f || !Finite(holdDuration) || holdDuration < 0f ||
                !Finite(closingDuration) || closingDuration <= 0f || !Finite(restartDuration) || restartDuration <= 0f ||
                !Finite(closedDuration) || closedDuration <= 0f || !Finite(phaseOffset) ||
                !Finite(openingDuration + holdDuration + closingDuration + closedDuration))
                throw new ArgumentException("Invalid cyclic-door timeline parameters.");
            approach = approachDistance; stop = stopDistance; clear = clearDistance;
            openSeconds = openingDuration; holdSeconds = holdDuration;
            closeSeconds = closingDuration; restartSeconds = restartDuration;
            closedSeconds = closedDuration; this.phaseOffset = phaseOffset;
            Reset();
        }

        public void Reset()
        {
            Phase = DoorPhase.Waiting; Distance = approach; Speed = Acceleration = PhaseSeconds = 0f;
            RequiredPassSeconds = 0f; cruise = brakeSeconds = accelerationToClear = 0f;
            OpeningCount = ClosingCount = 0; MinimumClosingDistance = float.PositiveInfinity;
            cycleClock = Modulo(phaseOffset, CycleDuration); UpdateCycleState();
        }

        /// <summary>独立した開閉の周期を変えずに、減速を始める。</summary>
        public void Start(float cruiseSpeed)
        {
            if (!Finite(cruiseSpeed) || cruiseSpeed <= 0f) throw new ArgumentOutOfRangeException("cruiseSpeed");
            cruise = cruiseSpeed; brakeSeconds = 2f * (stop - approach) / cruise;
            float crossingDistance = clear - stop;
            if (crossingDistance >= .5f * cruise * restartSeconds)
            {
                accelerationToClear = restartSeconds;
                RequiredPassSeconds = restartSeconds + (crossingDistance - .5f * cruise * restartSeconds) / cruise;
            }
            else
            {
                float low = 0f, high = restartSeconds;
                for (int i = 0; i < 40; i++)
                {
                    float mid = (low + high) * .5f;
                    if (RestartDistance(mid) < crossingDistance) low = mid; else high = mid;
                }
                accelerationToClear = RequiredPassSeconds = high;
            }
            Distance = approach; Speed = cruise; Acceleration = PhaseSeconds = 0f;
            Phase = DoorPhase.Decelerating;
        }

        /// <summary>入力は貯めない。早すぎ・遅すぎた入力は捨て、扉は開かない。</summary>
        public bool TryPass()
        {
            if (!CanPass) return false;
            Phase = DoorPhase.Accelerating; PhaseSeconds = 0f; Speed = Acceleration = 0f;
            return true;
        }

        /// <summary>周期を指定の時刻（閉じた状態の始まりからの秒）に合わせる。開閉の回数には数えない。</summary>
        public void SetCycleClock(double seconds)
        {
            if (!Finite((float)seconds)) return;
            cycleClock = Modulo(seconds, CycleDuration); UpdateCycleState();
        }

        /// <summary>距離・待機・通過・通過済みに関係なく進める。</summary>
        public void AdvanceCycle(float seconds)
        {
            if (!Finite(seconds) || seconds <= 0f) return;
            double duration = CycleDuration, end = cycleClock + seconds;
            long openings = Crossings(cycleClock, end, closedSeconds, duration);
            long closings = Crossings(cycleClock, end, closedSeconds + openSeconds + holdSeconds, duration);
            OpeningCount = AddCount(OpeningCount, openings); ClosingCount = AddCount(ClosingCount, closings);
            if (closings > 0) MinimumClosingDistance = Math.Min(MinimumClosingDistance, Distance);
            cycleClock = Modulo(end, duration); UpdateCycleState();
        }

        public void Advance(float seconds)
        {
            if (!Finite(seconds) || seconds <= 0f || Phase == DoorPhase.Waiting) return;
            float remaining = seconds;
            // dt に関係なく、通過の状態の変化は一方向に最大4回。
            for (int guard = 0; remaining > .000001f && guard < 8; guard++)
            {
                if (Phase == DoorPhase.WaitingForInput)
                {
                    PhaseSeconds += remaining; Distance = stop; Speed = Acceleration = 0f; return;
                }
                if (Phase == DoorPhase.Complete)
                {
                    Distance += cruise * remaining; Speed = cruise; Acceleration = 0f; return;
                }
                if (Phase == DoorPhase.Passing)
                {
                    float toClear = Math.Max(0f, clear - Distance) / cruise;
                    float dt = Math.Min(remaining, toClear);
                    Distance += cruise * dt; remaining -= dt; Speed = cruise; Acceleration = 0f;
                    if (Distance + .00001f < clear) return;
                    Distance = Math.Max(Distance, clear); Phase = DoorPhase.Complete; PhaseSeconds = 0f; continue;
                }
                float duration = Phase == DoorPhase.Decelerating ? brakeSeconds : accelerationToClear;
                float step = Math.Min(remaining, Math.Max(0f, duration - PhaseSeconds));
                PhaseSeconds += step; remaining -= step;
                if (Phase == DoorPhase.Decelerating)
                {
                    double angle = Math.PI * Math.Min(1f, PhaseSeconds / brakeSeconds);
                    Distance = approach + cruise * .5f * (PhaseSeconds + brakeSeconds / (float)Math.PI * (float)Math.Sin(angle));
                    Speed = cruise * .5f * (1f + (float)Math.Cos(angle));
                    Acceleration = -cruise * .5f * (float)Math.PI / brakeSeconds * (float)Math.Sin(angle);
                }
                else
                {
                    double angle = Math.PI * Math.Min(1f, PhaseSeconds / restartSeconds);
                    Distance = stop + RestartDistance(PhaseSeconds);
                    Speed = cruise * .5f * (1f - (float)Math.Cos(angle));
                    Acceleration = cruise * .5f * (float)Math.PI / restartSeconds * (float)Math.Sin(angle);
                }
                if (PhaseSeconds + .000001f < duration) return;
                if (Phase == DoorPhase.Decelerating)
                {
                    Distance = stop; Speed = Acceleration = 0f; Phase = DoorPhase.WaitingForInput;
                }
                else if (Distance + .00001f >= clear)
                {
                    Distance = Math.Max(Distance, clear); Phase = DoorPhase.Complete;
                }
                else { Speed = cruise; Acceleration = 0f; Phase = DoorPhase.Passing; }
                PhaseSeconds = 0f;
            }
        }

        float RestartDistance(float seconds)
        { return cruise * .5f * (seconds - restartSeconds / (float)Math.PI * (float)Math.Sin(Math.PI * seconds / restartSeconds)); }
        void UpdateCycleState()
        {
            CycleSeconds = (float)cycleClock;
            if (cycleClock < closedSeconds)
            { CyclePhase = CycleState.Closed; CyclePhaseSeconds = (float)cycleClock; Openness = 0f; }
            else if (cycleClock < closedSeconds + openSeconds)
            { CyclePhase = CycleState.Opening; CyclePhaseSeconds = (float)(cycleClock - closedSeconds); Openness = Smooth(CyclePhaseSeconds / openSeconds); }
            else if (cycleClock < closedSeconds + openSeconds + holdSeconds)
            { CyclePhase = CycleState.Open; CyclePhaseSeconds = (float)(cycleClock - closedSeconds - openSeconds); Openness = 1f; }
            else
            { CyclePhase = CycleState.Closing; CyclePhaseSeconds = (float)(cycleClock - closedSeconds - openSeconds - holdSeconds); Openness = 1f - Smooth(CyclePhaseSeconds / closeSeconds); }
        }
        static long Crossings(double start, double end, double boundary, double period)
        {
            double count = Math.Floor((end - boundary) / period) - Math.Floor((start - boundary) / period);
            return count >= int.MaxValue ? int.MaxValue : (long)Math.Max(0d, count);
        }
        static int AddCount(int value, long increment) { return (int)Math.Min(int.MaxValue, value + increment); }
        static double Modulo(double value, double period) { return (value % period + period) % period; }
        static float Smooth(float value) { value = Math.Max(0f, Math.Min(1f, value)); return value * value * (3f - 2f * value); }
        static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
