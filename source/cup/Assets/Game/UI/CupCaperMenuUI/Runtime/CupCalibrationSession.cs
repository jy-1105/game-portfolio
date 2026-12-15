using System;

namespace CupCaper.MenuUI
{
    /// <summary>ゲームの補正前のサンプル。ピッチ・ロールの角度（度）。</summary>
    public struct CupDeviceSample
    {
        public long Sequence;
        public double ReceivedAtSeconds;
        public float PitchDegrees, RollDegrees;
        public CupDeviceSample(long sequence, double receivedAtSeconds, float pitchDegrees, float rollDegrees)
        { Sequence = sequence; ReceivedAtSeconds = receivedAtSeconds; PitchDegrees = pitchDegrees; RollDegrees = rollDegrees; }
    }

    public enum CalibrationStatus { Idle, Collecting, Ready, Cancelled }

    /// <summary>
    /// ゲームの既存の補正に触れずに、安定した基準の姿勢を集める。
    /// 呼び出し側は Ready の結果を CupDeviceSource 経由で1回だけ確定する。
    /// 進み具合は描画フレームではなく、異なるセンサーのサンプル数で決まる。
    /// </summary>
    public sealed class CupCalibrationSession
    {
        public const double StableSeconds = 2.0;
        public const int MinimumSamples = 30;
        public const double MaximumSampleAgeSeconds = .25;
        public const float MaximumRangeDegrees = 2f;
        public CalibrationStatus Status { get; private set; }
        public string StatusKey { get; private set; }
        public float MeanPitch { get; private set; }
        public float MeanRoll { get; private set; }
        public int SampleCount { get { return count; } }
        public float Progress01
        {
            get
            {
                if (Status == CalibrationStatus.Ready) return 1f;
                if (Status != CalibrationStatus.Collecting || count == 0) return 0f;
                double byTime = Math.Max(0d, (lastTime - firstTime) / StableSeconds);
                double byCount = (double)count / MinimumSamples;
                return (float)Math.Min(1d, Math.Min(byTime, byCount));
            }
        }

        int count;
        long lastSequence;
        double firstTime, lastTime, pitchSin, pitchCos, rollSin, rollCos;
        float anchorPitch, anchorRoll, minPitch, maxPitch, minRoll, maxRoll;

        public CupCalibrationSession() { Reset(); }
        public void Begin()
        { ClearWindow(); Status = CalibrationStatus.Collecting; StatusKey = "hold_still"; }
        public void Cancel()
        { ClearWindow(); Status = CalibrationStatus.Cancelled; StatusKey = "cancelled"; }
        public void Reset()
        { ClearWindow(); Status = CalibrationStatus.Idle; StatusKey = "idle"; }

        public void Feed(bool connected, bool hasSample, CupDeviceSample sample, double now)
        {
            if (Status != CalibrationStatus.Collecting && Status != CalibrationStatus.Ready) return;
            if (!connected) { RestartWindow("disconnected"); return; }
            if (!hasSample || !Finite(now) || !Finite(sample.ReceivedAtSeconds) ||
                !Finite(sample.PitchDegrees) || !Finite(sample.RollDegrees))
            { RestartWindow("waiting_for_sample"); return; }
            double age = now - sample.ReceivedAtSeconds;
            if (age < -.05 || age > MaximumSampleAgeSeconds)
            { RestartWindow("stale_sample"); return; }
            // Ready の後も、確定されるまでは入力が生きていることを求める。
            if (Status == CalibrationStatus.Ready) return;
            if (count > 0 && sample.Sequence == lastSequence) return;
            if (count > 0 && (sample.Sequence < lastSequence || sample.ReceivedAtSeconds <= lastTime))
            { RestartWindow("sample_order_changed"); return; }
            if (count > 0 && sample.ReceivedAtSeconds - lastTime > MaximumSampleAgeSeconds)
                RestartWindow("sample_gap");

            float pitch = Normalize(sample.PitchDegrees), roll = Normalize(sample.RollDegrees);
            if (count == 0) StartWindow(sample, pitch, roll);
            float dp = Normalize(pitch - anchorPitch), dr = Normalize(roll - anchorRoll);
            float nextMinP = Math.Min(minPitch, dp), nextMaxP = Math.Max(maxPitch, dp);
            float nextMinR = Math.Min(minRoll, dr), nextMaxR = Math.Max(maxRoll, dr);
            if (nextMaxP - nextMinP > MaximumRangeDegrees || nextMaxR - nextMinR > MaximumRangeDegrees)
            {
                RestartWindow("movement_detected");
                StartWindow(sample, pitch, roll);
                dp = dr = nextMinP = nextMaxP = nextMinR = nextMaxR = 0f;
            }
            minPitch = nextMinP; maxPitch = nextMaxP; minRoll = nextMinR; maxRoll = nextMaxR;
            double radians = Math.PI / 180d;
            pitchSin += Math.Sin(pitch * radians); pitchCos += Math.Cos(pitch * radians);
            rollSin += Math.Sin(roll * radians); rollCos += Math.Cos(roll * radians);
            count++; lastSequence = sample.Sequence; lastTime = sample.ReceivedAtSeconds;
            MeanPitch = (float)(Math.Atan2(pitchSin, pitchCos) / radians);
            MeanRoll = (float)(Math.Atan2(rollSin, rollCos) / radians);
            if (count >= MinimumSamples && lastTime - firstTime >= StableSeconds)
            { Status = CalibrationStatus.Ready; StatusKey = "ready"; }
            else if (StatusKey != "movement_detected") StatusKey = "hold_still";
        }

        public bool TryGetResult(out float pitchDegrees, out float rollDegrees)
        {
            pitchDegrees = MeanPitch; rollDegrees = MeanRoll;
            return Status == CalibrationStatus.Ready;
        }
        void StartWindow(CupDeviceSample sample, float pitch, float roll)
        { anchorPitch = pitch; anchorRoll = roll; firstTime = lastTime = sample.ReceivedAtSeconds; }
        void RestartWindow(string reason)
        { ClearWindow(); Status = CalibrationStatus.Collecting; StatusKey = reason; }
        void ClearWindow()
        {
            count = 0; lastSequence = 0; firstTime = lastTime = 0d;
            pitchSin = pitchCos = rollSin = rollCos = 0d;
            anchorPitch = anchorRoll = minPitch = maxPitch = minRoll = maxRoll = 0f;
            MeanPitch = MeanRoll = 0f;
        }
        static float Normalize(float degrees)
        { return (float)(((double)degrees + 180d) % 360d + 360d) % 360f - 180f; }
        static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
    }
}
