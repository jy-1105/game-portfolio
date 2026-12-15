#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

/// <summary>持ち方調整のエディター用検証。メニューから実行する。</summary>
public static class CupGripCalibrationChecks
{
    // 右手系のカップ座標（X = 右、Y = 画面側、Z = 上）。Unity のカメラ軸ではなく、センサー値の組として使う。
    static readonly Vector3 Right = Vector3.right;
    static readonly Vector3 Forward = Vector3.up;
    static readonly Vector3 Upright = Vector3.forward;
    const float Tolerance = .07f;

    [MenuItem("Tools/Cup Game/Checks/Validate Grip Calibration")]
    public static void Run()
    {
        var mounts = new[]
        {
            Quaternion.identity,
            Quaternion.AngleAxis(90f, Right),
            Quaternion.AngleAxis(90f, Right) * Quaternion.AngleAxis(90f, Upright),
            Quaternion.AngleAxis(90f, Right) * Quaternion.AngleAxis(180f, Upright),
            Quaternion.AngleAxis(90f, Right) * Quaternion.AngleAxis(270f, Upright),
            Quaternion.Euler(24f, -61f, 74f),
            Quaternion.Euler(179f, -89f, 176f)
        };
        int poses = 0;
        foreach (var mount in mounts)
        {
            var n = mount * Upright;
            Expect(CupGripFrame.TryCreate(n, Gravity(mount, Forward, 18f), out var frame), "construct grip frame");
            Expect(!CupGripFrame.TryCreate(n, n, out _), "gravity alone cannot find yaw");
            foreach (var angle in new[] { 0f, 6f, 20f, 45f, 60f })
            foreach (var d in new[] { Right, -Right, Forward, -Forward, (Right+Forward).normalized })
            {
                var actual = frame.MeasureTilt(Gravity(mount, d, angle));
                // CupController は Euler(x, 0, y) で描くので、右に傾けると z は負になる。
                var expected = new Vector2(d.y * angle, -d.x * angle);
                Expect(Vector2.Distance(actual, expected) < Tolerance,
                    "tilt at " + angle + " degrees: expected " + expected + ", got " + actual);
                poses++;
            }
            Expect(Vector3.Distance(frame.ProjectAcceleration(mount * Right), Vector3.right) < .005f,
                "positive player-right linear acceleration");
            Expect(Vector3.Distance(frame.ProjectAcceleration(n), Vector3.forward) < .005f,
                "upright gravity becomes local Z");
        }

        CheckSession();
        Debug.Log("Grip calibration: " + poses + " tilt projections on 7 mounts and packet/state checks passed.");
    }

    static Vector3 Gravity(Quaternion mount, Vector3 direction, float degrees)
    {
        // カップの傾きの逆回転で、静止時の上向き加速度を傾いたカップの軸に直す。
        var cup = Quaternion.AngleAxis(degrees, Vector3.Cross(Upright, direction));
        return mount * (Quaternion.Inverse(cup) * Upright);
    }

    static void CheckSession()
    {
        var session = new CupGripCalibration();
        var bank = new Packets(session);
        var mount = Quaternion.Euler(67f, -113f, 22f);
        var n = mount * Upright;
        var forward = Gravity(mount, Forward, 20f);
        session.Begin();
        bank.Hold(n, 1.2);
        for (int i = 0; i < 200; i++) bank.RepeatLast(n);
        Expect(session.Phase == GripCalibrationPhase.Neutral, "duplicate frames cannot complete neutral");
        // 古いサンプルや有限でないサンプルは、1つでも候補を進めてはいけない。
        bank.BadAge(n);
        bank.Hold(new Vector3(float.NaN, 0, 0), .5);
        Expect(session.Phase == GripCalibrationPhase.Neutral, "invalid packets cannot commit");
        bank.Hold(n, 2.3);
        Expect(session.Phase == GripCalibrationPhase.Forward, "stable neutral");
        bank.Hold(n, .8);
        Expect(session.Phase == GripCalibrationPhase.Forward, "insufficient forward angle");
        bank.Hold(forward * 1.6f, .8);
        bank.Hold(forward, .8, new Vector3(70f, 0f, 0f));
        Expect(session.Phase == GripCalibrationPhase.Forward, "dynamic samples cannot commit forward");
        bank.Hold(forward, .8);
        Expect(session.Phase == GripCalibrationPhase.Return, "stable deliberate forward tip");
        bank.Hold(forward, .7);
        Expect(session.Phase == GripCalibrationPhase.Return, "not complete before upright");
        bank.Hold(n, .7);
        Expect(session.Phase == GripCalibrationPhase.Complete, "return complete");
        var saved = session.Frame.MeasureTilt(Gravity(mount, Right, 20f));
        bank.Hold(forward, 1);
        Expect(session.Phase == GripCalibrationPhase.Complete, "extra packets do not re-open the wizard");
        Expect(Vector2.Distance(saved, new Vector2(0, -20)) < Tolerance, "committed frame matches actual orientation");

        session.Begin();
        bank.Hold(n, 1.5);
        session.Interrupt();
        bank.Hold(n, .8);
        Expect(session.Phase == GripCalibrationPhase.Neutral, "interrupted static hold cannot combine two partial holds");
        session.Cancel();
        Expect(session.Phase == GripCalibrationPhase.Idle, "cancel leaves the collection idle");
        Expect(Vector2.Distance(saved, session.Frame.MeasureTilt(Gravity(mount, Right, 20f))) < Tolerance,
            "cancelling an incomplete replacement preserves the last completed frame");
    }

    sealed class Packets
    {
        readonly CupGripCalibration session;
        const double Step = .025;
        double now;
        long sequence;

        public Packets(CupGripCalibration session) { this.session = session; }

        public void Hold(Vector3 accel, double duration, Vector3 gyro = default(Vector3))
        {
            int frames = (int)Math.Ceiling(duration / Step);
            for (int i = 0; i < frames; i++)
            {
                now += Step;
                session.Feed(++sequence, now, now, accel, gyro);
            }
        }

        public void RepeatLast(Vector3 accel)
        {
            session.Feed(sequence, now, now, accel, Vector3.zero);
        }

        public void BadAge(Vector3 accel)
        {
            now += 1;
            session.Feed(++sequence, now - .8, now, accel, Vector3.zero);
        }
    }

    static void Expect(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("Grip calibration check failed: " + message);
    }
}
#endif
