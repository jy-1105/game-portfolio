using System;
using UnityEngine;

public enum GripCalibrationPhase
{
    Idle,
    Neutral,
    Forward,
    Return,
    Complete
}

/// <summary>センサー座標で表した、プレイヤーの右・前・上方向。</summary>
public struct CupGripFrame
{
    // 持ち方の違いを許容しつつ、前方向を判別できる傾きに限る。
    public const float MinForwardDegrees = 12f;
    public const float MaxForwardDegrees = 70f;

    private const float MinPoseMagnitudeSquared = 0.0001f;
    private const float MinAccelerationMagnitudeSquared = 0.000001f;
    private const float MinHorizontalComponent = 0.00001f;

    private Vector3 right;
    private Vector3 forward;
    private Vector3 up;

    public static bool TryCreate(Vector3 neutral, Vector3 forwardPose, out CupGripFrame frame)
    {
        frame = default(CupGripFrame);
        if (!FiniteVector(neutral) || !FiniteVector(forwardPose) ||
            neutral.sqrMagnitude < MinPoseMagnitudeSquared || forwardPose.sqrMagnitude < MinPoseMagnitudeSquared)
        {
            return false;
        }

        Vector3 up = neutral.normalized;
        Vector3 tilted = forwardPose.normalized;
        float angle = Vector3.Angle(up, tilted);
        if (angle < MinForwardDegrees || angle > MaxForwardDegrees)
        {
            return false;
        }

        // カップを前へ倒すと、センサーから見た鉛直上向きの成分は後方へ移る。
        Vector3 towardBack = (tilted - Vector3.Dot(tilted, up) * up).normalized;
        frame.up = up;
        frame.right = Vector3.Cross(up, towardBack).normalized;
        frame.forward = Vector3.Cross(up, frame.right).normalized;
        return true;
    }

    public Vector3 ProjectAcceleration(Vector3 raw)
    {
        return new Vector3(Vector3.Dot(raw, right), Vector3.Dot(raw, forward), Vector3.Dot(raw, up));
    }

    /// <summary>前傾をピッチの正、右傾をロールの負として返す（度）。</summary>
    public Vector2 MeasureTilt(Vector3 raw)
    {
        if (!FiniteVector(raw) || raw.sqrMagnitude < MinAccelerationMagnitudeSquared)
        {
            return Vector2.zero;
        }

        Vector3 g = ProjectAcceleration(raw.normalized);
        float horizontal = Mathf.Sqrt(g.x * g.x + g.y * g.y);
        if (horizontal < MinHorizontalComponent)
        {
            return g.z < 0f ? new Vector2(180f, 0f) : Vector2.zero;
        }

        float degrees = Mathf.Atan2(horizontal, g.z) * Mathf.Rad2Deg;
        return new Vector2(-g.y, g.x) * (degrees / horizontal);
    }

    public static bool FiniteVector(Vector3 v)
    {
        return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
               !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
               !float.IsNaN(v.z) && !float.IsInfinity(v.z);
    }
}

/// <summary>カップを水平に持ち、前に傾け、水平に戻す。各姿勢で安定したサンプルがそろうと、次の段階へ進む。</summary>
public sealed class CupGripCalibration
{
    /// <summary>補正に使えるサンプルの最大経過時間（秒）。</summary>
    public const double MaximumAge = 0.25d;

    private const float MinRestAccelerationG = 0.82f;
    private const float MaxRestAccelerationG = 1.18f;
    private const float MaxAngularSpeedDegreesPerSecond = 25f;
    private const float MaxReturnAngleDegrees = 10f;
    private const float MaxNeutralDriftDegrees = 4f;
    private const float MaxTiltedOrReturnDriftDegrees = 5f;

    private const double NeutralHoldSeconds = 2d;
    private const int MinNeutralSamples = 30;
    private const double ForwardHoldSeconds = 0.45d;
    private const int MinForwardSamples = 7;
    private const double ReturnHoldSeconds = 0.35d;
    private const int MinReturnSamples = 5;
    private const double TimeToleranceSeconds = 0.00000001d;

    public GripCalibrationPhase Phase { get; private set; }
    public float Progress { get; private set; }
    public CupGripFrame Frame { get; private set; }
    public bool Active => Phase == GripCalibrationPhase.Neutral || Phase == GripCalibrationPhase.Forward ||
                          Phase == GripCalibrationPhase.Return;

    private Vector3 neutral;
    private Vector3 forwardPose;
    private Vector3 anchor;
    private Vector3 sum;
    private long lastPacket;
    private double lastTime;
    private double windowStart;
    private int count;

    public void Begin()
    {
        Phase = GripCalibrationPhase.Neutral;
        lastPacket = -1;
        lastTime = double.NegativeInfinity;
        ClearWindow();
    }

    public void Cancel()
    {
        Phase = GripCalibrationPhase.Idle;
        ClearWindow();
    }

    public void Interrupt()
    {
        if (Active)
        {
            Begin();
        }
    }

    private void ClearWindow()
    {
        Progress = 0f;
        sum = Vector3.zero;
        count = 0;
    }

    public void Feed(long packet, double received, double now, Vector3 accel, Vector3 gyro)
    {
        if (!Active)
        {
            return;
        }

        if (packet < 1 || double.IsNaN(received) || double.IsInfinity(received) ||
            double.IsNaN(now) || double.IsInfinity(now) || received > now || now - received > MaximumAge)
        {
            Interrupt();
            return;
        }

        // 同じサンプルを複数フレームで読んでも、姿勢を保った時間は延ばさない。
        if (packet == lastPacket)
        {
            return;
        }
        if (lastPacket >= 0 && (packet < lastPacket || received < lastTime || received - lastTime > MaximumAge))
        {
            Interrupt();
        }

        lastPacket = packet;
        lastTime = received;

        // カップを動かしている間の加速度は、重力の向きを決める基準から外す。
        if (!CupGripFrame.FiniteVector(accel) || !CupGripFrame.FiniteVector(gyro) ||
            accel.sqrMagnitude < MinRestAccelerationG * MinRestAccelerationG ||
            accel.sqrMagnitude > MaxRestAccelerationG * MaxRestAccelerationG ||
            gyro.sqrMagnitude > MaxAngularSpeedDegreesPerSecond * MaxAngularSpeedDegreesPerSecond)
        {
            ClearWindow();
            return;
        }

        Vector3 pose = accel.normalized;
        float fromNeutral = Phase == GripCalibrationPhase.Neutral ? 0f : Vector3.Angle(pose, neutral);
        if ((Phase == GripCalibrationPhase.Forward &&
             (fromNeutral < CupGripFrame.MinForwardDegrees || fromNeutral > CupGripFrame.MaxForwardDegrees)) ||
            (Phase == GripCalibrationPhase.Return && fromNeutral > MaxReturnAngleDegrees))
        {
            ClearWindow();
            return;
        }

        float maxDrift = Phase == GripCalibrationPhase.Neutral ? MaxNeutralDriftDegrees : MaxTiltedOrReturnDriftDegrees;
        if (count > 0 && Vector3.Angle(anchor, pose) > maxDrift)
        {
            ClearWindow();
        }

        if (count == 0)
        {
            anchor = pose;
            windowStart = received;
        }
        sum += pose;
        count++;

        (double Seconds, int MinimumSamples) requirement = Phase switch
        {
            GripCalibrationPhase.Neutral => (NeutralHoldSeconds, MinNeutralSamples),
            GripCalibrationPhase.Forward => (ForwardHoldSeconds, MinForwardSamples),
            _ => (ReturnHoldSeconds, MinReturnSamples)
        };
        double elapsed = received - windowStart;
        double timeProgress = elapsed / requirement.Seconds;
        double sampleProgress = (double)count / requirement.MinimumSamples;
        Progress = Mathf.Clamp01((float)Math.Min(timeProgress, sampleProgress));
        if (elapsed + TimeToleranceSeconds < requirement.Seconds || count < requirement.MinimumSamples)
        {
            return;
        }

        if (Phase == GripCalibrationPhase.Neutral)
        {
            neutral = sum.normalized;
            Phase = GripCalibrationPhase.Forward;
        }
        else if (Phase == GripCalibrationPhase.Forward)
        {
            forwardPose = sum.normalized;
            Phase = GripCalibrationPhase.Return;
        }
        else if (CupGripFrame.TryCreate(neutral, forwardPose, out CupGripFrame result))
        {
            Frame = result;
            Phase = GripCalibrationPhase.Complete;
        }
        else
        {
            // 平均姿勢が許容範囲を外れた場合は、前傾姿勢から取り直す。
            Phase = GripCalibrationPhase.Forward;
        }

        ClearWindow();
        if (Phase == GripCalibrationPhase.Complete)
        {
            Progress = 1f;
        }
    }
}
