using System;

namespace CupMenuControls
{
    public enum CupGestureMode { Disabled, Directional, Shake }
    public enum CupGesture { None, Left, Right, Shake }

    // 加速度（g）とジャイロの大きさ（度/秒）をパケットごとに受け取る。
    // 加速度の第1成分は、すでに画面の右方向に合わせてある。メニューを開くときは普段の持ち方で持つ。
    public sealed class CupGestureDetector
    {
        public const double MaxPacketGap = 0.18;
        private const double NeutralSeconds = 0.24;
        private const double MaxStrokeSeconds = 0.34;
        private const double MaxShakeSeconds = 0.9;   // 2026-12-14 0.65 → 0.9（ゆっくりした振りも数える）
        // 振る（メニューの決定）は手で持つカップ向けの値。手は 15〜20 度/秒より静かにならないので、
        // 下の厳しい静止条件では毎回 1〜2 秒かかっていた。3回の山を求める振りの判定自体は厳しいまま。
        // 2026-12-14: 振っても反応しないことがあったため、待機に入る条件をさらに緩めた（0.12 秒・40 度/秒・0.15g から）。
        private const double ShakeNeutralSeconds = 0.08;
        private const float ShakeRestGyro = 60f, ShakeRestTolerance = 0.2f;
        // 振りを受け付けた後は、このロックの後なら静止を待たずに次の振りを受け付ける。
        private const double ShakeRelock = 0.35;

        private bool hasSample, capturingRest, armed, tracking, firstPulseQualified;
        private double lastTime, restSince, candidateSince, lastLobe, lockUntil;
        private float gravityX, gravityY, gravityZ;
        private int axis, firstSign, lastSign, lobes, pendingSign, pendingCount;

        public void Reset()
        {
            hasSample = capturingRest = armed = tracking = false;
            lockUntil = 0;
        }

        // 入力が少し途切れた後（メニュー画面の切り替え）に続ける。学習した重力・待機状態・ロックは残し、
        // 途中の動きとパケット間隔の基準だけを捨てる。
        public void Resume()
        {
            hasSample = tracking = false;
            if (!armed) capturingRest = false;
        }

        public CupGesture Sample(CupGestureMode mode, double time, float x, float y, float z,
            float gyroSpeed, float strokeThresholdG, float shakeThresholdG)
        {
            if (mode == CupGestureMode.Disabled || !Finite(x) || !Finite(y) || !Finite(z)
                || !Finite(gyroSpeed) || double.IsNaN(time) || double.IsInfinity(time))
            {
                Reset();
                return CupGesture.None;
            }

            if (hasSample && (time <= lastTime || time - lastTime > MaxPacketGap))
                Reset();

            double dt = hasSample ? time - lastTime : 0;
            hasSample = true;
            lastTime = time;
            if (time < lockUntil) return CupGesture.None;
            if (!armed)
            {
                CaptureRest(time, x, y, z, gyroSpeed, mode == CupGestureMode.Shake);
                return CupGesture.None;
            }

            float dx = x - gravityX, dy = y - gravityY, dz = z - gravityZ;
            float max = Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz)));
            if (max > 5f || (mode == CupGestureMode.Directional && gyroSpeed > 65f))
            {
                RequireRest();
                return CupGesture.None;
            }

            if (tracking && time - candidateSince > (mode == CupGestureMode.Directional ? MaxStrokeSeconds : MaxShakeSeconds))
            {
                RequireRest();
                return CupGesture.None;
            }

            if (!tracking && max < 0.075f && gyroSpeed < 18f)
            {
                // センサーのゆっくりしたずれに追従する。動きの途中ではこの推定を止める。
                float a = (float)(1 - Math.Exp(-dt / 0.38));
                gravityX += a * dx;
                gravityY += a * dy;
                gravityZ += a * dz;
            }

            CupGesture result = mode == CupGestureMode.Directional
                ? Stroke(time, dx, dy, dz, Math.Max(0.11f, strokeThresholdG))
                : Shake(time, dx, dy, dz, Math.Max(0.15f, shakeThresholdG));
            if (result == CupGesture.Shake)
            {
                // 振る前の重力のまま待機を続け、すぐ続く2回目の振りも数える。
                tracking = false;
                pendingCount = 0;
                lockUntil = time + ShakeRelock;
            }
            else if (result != CupGesture.None)
            {
                RequireRest();
                lockUntil = time + 0.38;
            }
            return result;
        }

        private static bool Finite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }

        private void RequireRest()
        {
            armed = capturingRest = tracking = false;
        }

        private void CaptureRest(double time, float x, float y, float z, float gyroSpeed, bool handHeld)
        {
            float maxGyro = handHeld ? ShakeRestGyro : 24f;
            float tolerance = handHeld ? ShakeRestTolerance : 0.09f;
            double neutral = handHeld ? ShakeNeutralSeconds : NeutralSeconds;
            float lengthSquared = x * x + y * y + z * z;
            if (lengthSquared < 0.78f * 0.78f || lengthSquared > 1.22f * 1.22f || gyroSpeed > maxGyro)
            {
                capturingRest = false;
                return;
            }
            if (!capturingRest || Math.Abs(x - gravityX) > tolerance
                || Math.Abs(y - gravityY) > tolerance || Math.Abs(z - gravityZ) > tolerance)
            {
                gravityX = x; gravityY = y; gravityZ = z;
                restSince = time;
                capturingRest = true;
                return;
            }
            if (time - restSince >= neutral) armed = true;
        }

        private CupGesture Stroke(double time, float x, float y, float z, float threshold)
        {
            float side = Math.Abs(x);
            float cross = Math.Max(Math.Abs(y), Math.Abs(z));
            if (!tracking)
            {
                if (cross >= threshold && cross > side) RequireRest();
                else if (side >= threshold && side >= cross * 1.35f)
                {
                    tracking = true;
                    candidateSince = time;
                    firstSign = Math.Sign(x);
                    firstPulseQualified = false;
                }
                return CupGesture.None;
            }

            if (cross > Math.Max(threshold * 1.45f, side * 1.6f))
            {
                RequireRest();
                return CupGesture.None;
            }
            float signed = x * firstSign;
            // 1パケットだけの衝撃は、方向のある動きとみなさない。
            if (signed >= threshold * 0.64f && time - candidateSince >= 0.012)
                firstPulseQualified = true;
            if (signed > -Math.Max(0.075f, threshold * 0.42f)) return CupGesture.None;

            if (firstPulseQualified && time - candidateSince >= 0.035)
                return firstSign < 0 ? CupGesture.Left : CupGesture.Right;

            RequireRest();
            return CupGesture.None;
        }

        private CupGesture Shake(double time, float x, float y, float z, float threshold)
        {
            if (!tracking)
            {
                axis = Math.Abs(x) >= Math.Abs(y) ? 0 : 1;
                if (Math.Abs(z) > Math.Abs(axis == 0 ? x : y)) axis = 2;
            }
            float v = axis == 0 ? x : (axis == 1 ? y : z);
            if (Math.Abs(v) < threshold)
            {
                pendingCount = 0;
                return CupGesture.None;
            }
            int sign = Math.Sign(v);
            if (!tracking)
            {
                tracking = true;
                candidateSince = time;
                lobes = lastSign = pendingCount = 0;
            }
            if (pendingCount == 0 || sign != pendingSign)
            {
                pendingSign = sign;
                pendingCount = 1;
                return CupGesture.None;
            }

            ++pendingCount;
            if (pendingCount >= 2 && sign != lastSign && (lobes == 0 || time - lastLobe >= 0.045))
            {
                lastSign = sign;
                lastLobe = time;
                if (++lobes == 3) return CupGesture.Shake;
            }
            return CupGesture.None;
        }
    }
}
