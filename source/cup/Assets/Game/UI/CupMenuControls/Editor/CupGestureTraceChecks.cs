using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace CupMenuControls
{
    // エディター用の試行。カップ・シーン・Unity Test Framework がなくても動く。
    public static class CupGestureTraceChecks
    {
        private sealed class Trace
        {
            public readonly CupGestureDetector detector = new CupGestureDetector();
            public readonly List<CupGesture> hits = new List<CupGesture>();
            public readonly CupGestureMode mode;
            public double now;

            public Trace(CupGestureMode mode) { this.mode = mode; }

            public void Feed(int packets, float x = 0f, float y = 0f, float z = 1f, float rotation = 0f)
            {
                for (int i = 0; i < packets; ++i)
                {
                    now += 0.02;
                    CupGesture hit = detector.Sample(mode, now, x, y, z, rotation, 0.20f, 0.22f);
                    if (hit != CupGesture.None) hits.Add(hit);
                }
            }

            public void Stroke(float direction)
            {
                Feed(3, 0.34f * direction);
                Feed(1, 0.035f * direction);
                Feed(3, -0.29f * direction);
                Feed(3);
            }

            public void Check(string name, params CupGesture[] expected)
            {
                if (expected.Length == hits.Count)
                {
                    bool match = true;
                    for (int i = 0; i < expected.Length; i++) match &= expected[i] == hits[i];
                    if (match) return;
                }
                throw new InvalidOperationException("Cup gesture trace failed: " + name + " [" + string.Join(", ", hits) + "]");
            }
        }

        [MenuItem("Tools/Cup Game/Checks/Run Gesture Trace Checks")]
        public static void Run()
        {
            foreach (int direction in new[] { -1, 1 })
            {
                var stroke = new Trace(CupGestureMode.Directional);
                stroke.Feed(18); stroke.Stroke(direction);
                // カップは選んだ側で止まる。開始位置へ戻る動きはこの記録に含まない。
                stroke.Feed(36);
                stroke.Check("one-way stroke", direction < 0 ? CupGesture.Left : CupGesture.Right);
            }

            var bounce = new Trace(CupGestureMode.Directional);
            bounce.Feed(18); bounce.Stroke(-1); bounce.Stroke(+1);
            bounce.Check("immediate return suppressed", CupGesture.Left);

            var submit = new Trace(CupGestureMode.Shake);
            submit.Feed(18); submit.Feed(3, 0f, -0.43f); submit.Feed(3, 0f, +0.45f);
            submit.Feed(3, 0f, -0.41f); submit.Feed(3, 0f, +0.46f); submit.Feed(18);
            submit.Check("shake on a non-lateral axis", CupGesture.Shake);

            // 2026-12-14: 弱め（0.26g）でゆっくりした振りも決定になる。
            var gentle = new Trace(CupGestureMode.Shake);
            gentle.Feed(18); gentle.Feed(5, -0.26f); gentle.Feed(5, +0.27f);
            gentle.Feed(5, -0.26f); gentle.Feed(5, +0.26f); gentle.Feed(18);
            gentle.Check("gentle slower shake", CupGesture.Shake);

            var one = new Trace(CupGestureMode.Shake);
            one.Feed(18); one.Feed(3, 0.45f); one.Feed(3, -0.44f); one.Feed(45);
            one.Check("one translation does not submit the main menu");

            var quiet = new Trace(CupGestureMode.Directional);
            quiet.Feed(18);
            for (int i = 0; i < 70; i++) quiet.Feed(1, (i % 2 == 0 ? +1 : -1) * 0.07f);
            quiet.Check("small tremor");

            var tilt = new Trace(CupGestureMode.Directional);
            tilt.Feed(18);
            for (int i = 1; i <= 35; i++)
            {
                double radians = i * 0.6 * Math.PI / 180;
                tilt.Feed(1, (float)Math.Sin(radians), 0f, (float)Math.Cos(radians), 30f);
            }
            tilt.Feed(28, 0.358f, 0f, 0.934f); tilt.Check("tilt and hold");

            var offAxis = new Trace(CupGestureMode.Directional);
            offAxis.Feed(18); offAxis.Feed(3, 0.07f, 0.43f); offAxis.Feed(3, -0.06f, -0.41f);
            offAxis.Check("forward/backward motion");

            var gap = new Trace(CupGestureMode.Directional);
            gap.Feed(18); gap.Feed(3, 0.34f); gap.now += 0.55; gap.Feed(3, -0.29f);
            gap.Feed(18); gap.Stroke(-1); gap.Check("re-arm after packet loss", CupGesture.Left);

            var entering = new Trace(CupGestureMode.Directional);
            entering.Stroke(1); entering.Stroke(-1); entering.Check("moving as menu opens");

            Debug.Log("Cup Menu: all 11 synthetic IMU traces passed.");
        }
    }
}
