using System;
using UnityEngine;

namespace CupMenuControls
{
    // このフレームのパケットは、ブリッジが Update で渡し終えている。
    // 同じフレームの LateUpdate で CupGestureMenu が処理する前に認識するため、CupGestureMenu（-1100）より先に動かす。
    [DefaultExecutionOrder(-1200)]
    [DisallowMultipleComponent]
    public sealed class CupGestureInput : MonoBehaviour
    {
        public enum DeviceAxis { X, Y, Z }
        [Tooltip("プレイヤーの左右方向に対応するIMUの軸。")]
        [SerializeField] private DeviceAxis lateralAxis = DeviceAxis.X;
        [Tooltip("右へ振ると左のボタンが選ばれる場合に有効にする。")]
        [SerializeField] private bool invertLateral;
        [Range(0.11f, 0.8f)] [SerializeField] private float strokeThresholdG = 0.20f;
        [Range(0.15f, 1.2f)] [SerializeField] private float shakeThresholdG = 0.22f;

        [Header("リザルト・ゲームオーバー画面の傾けによる選択")]
        [Tooltip("リザルト・ゲームオーバー画面で、横に振る代わりにカップを左右に傾けて保持し、「もう一度」と「タイトルへ」を選ぶ。")]
        [SerializeField] private bool tiltForEndScreens = true;
        [Tooltip("左右を選ぶのに必要な、補正後の直立姿勢からの傾き（度）。")]
        [Range(10f, 45f)] [SerializeField] private float tiltSelectDegrees = 22f;
        [Tooltip("選択に必要な傾きの保持時間（秒）。")]
        [Range(0f, 1f)] [SerializeField] private float tiltHoldSeconds = 0.25f;
        [Tooltip("次の選択を始める前に、カップを戻す必要がある傾きの範囲（度）。")]
        [Range(3f, 20f)] [SerializeField] private float tiltNeutralDegrees = 10f;
        [Tooltip("右に傾けると左のボタンが選ばれる場合に有効にする。")]
        [SerializeField] private bool invertTilt;

        public event Action<CupGesture> Gesture;

        // 左右の傾き（度）。正は画面のカップが左へ傾く向き。ゲームの ImuCalibration が毎フレーム渡す（画面のカップと同じ符号）。
        private static float publishedTilt;
        private static double publishedAt = double.NegativeInfinity;
        public static void PublishTilt(float leftPositiveDegrees)
        {
            if (float.IsNaN(leftPositiveDegrees) || float.IsInfinity(leftPositiveDegrees)) return;
            publishedTilt = leftPositiveDegrees;
            publishedAt = Time.realtimeSinceStartupAsDouble;
        }
        public static float CurrentTilt => publishedTilt;
        private bool tiltNeutral;
        private double tiltNeutralSince = -1, tiltHoldSince = -1;
        private static event Action<Vector3, Vector3> Packet;
        private readonly CupGestureDetector detector = new CupGestureDetector();
        // AtomUdpBridge は1フレームに1回ソケットを読み切る。パケットはすべて順に保つ。
        private struct Reading { public Vector3 acc; public float gyroSpeed; }
        private readonly Reading[] batch = new Reading[12];
        private int count;
        private bool overflow, focus = true, paused;
        private double lastBatchEnd = -1;
        private CupGestureMode mode;
        private double disabledAt = double.NegativeInfinity;
        // メニュー画面を切り替えると数フレームだけモードが切れる。この時間内なら静止状態と重力を残し、
        // 新しい画面での最初の振りも数える。
        private const double ResumeWindow = 1.0;
        private int gripVersion;

        // 新しく解析したパケットごとに、メインスレッドで1回呼ぶ。加速度は重力込みの g、ジャイロは度/秒。
        public static void PublishRawPacket(Vector3 rawAcceleration, Vector3 rawGyro)
        {
            Packet?.Invoke(rawAcceleration, rawGyro);
        }

        private void OnEnable()
        {
            gripVersion = global::ImuCalibration.GripFrameVersion;
            Packet += QueuePacket;
        }
        private void OnDisable()
        {
            Packet -= QueuePacket;
            mode = CupGestureMode.Disabled;
            ResetSamples();
        }

        public void SetMode(CupGestureMode next)
        {
            if (mode == next) return;
            CupGestureMode previous = mode;
            mode = next;
            count = 0;
            overflow = false;
            lastBatchEnd = -1;
            ResetTilt();
            double now = Time.realtimeSinceStartupAsDouble;
            if (next == CupGestureMode.Disabled) { disabledAt = now; return; }
            if (previous == CupGestureMode.Disabled && now - disabledAt > ResumeWindow) detector.Reset();
            else detector.Resume();
        }

        private void ResetTilt()
        {
            tiltNeutral = false;
            tiltNeutralSince = tiltHoldSince = -1;
        }

        private void UpdateTilt()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - publishedAt > 0.3) { ResetTilt(); return; }  // 新しいカップのデータがない
            float tilt = invertTilt ? -publishedTilt : publishedTilt;
            float size = Mathf.Abs(tilt);
            if (!tiltNeutral)
            {
                // まっすぐな状態から始める。ボタンが出たときすでに傾いていても選ばない。
                if (size <= tiltNeutralDegrees)
                {
                    if (tiltNeutralSince < 0) tiltNeutralSince = now;
                    if (now - tiltNeutralSince >= 0.15) tiltNeutral = true;
                }
                else tiltNeutralSince = -1;
                return;
            }
            if (size < tiltSelectDegrees) { tiltHoldSince = -1; return; }
            if (tiltHoldSince < 0) tiltHoldSince = now;
            if (now - tiltHoldSince < tiltHoldSeconds) return;
            ResetTilt();  // 次の選択の前にまっすぐへ戻す
            Gesture?.Invoke(tilt > 0f ? CupGesture.Left : CupGesture.Right);
        }

        private void ResetSamples()
        {
            disabledAt = double.NegativeInfinity;
            count = 0;
            overflow = false;
            lastBatchEnd = -1;
            detector.Reset();
        }

        private void OnApplicationFocus(bool hasFocus) { focus = hasFocus; ResetSamples(); }
        private void OnApplicationPause(bool isPaused) { paused = isPaused; ResetSamples(); }

        private void QueuePacket(Vector3 acc, Vector3 gyro)
        {
            // ウィンドウのフォーカスは求めない。カップはこのゲーム専用のコントローラーで、ゲーム中の傾きもフォーカスなしで動く。
            // （エディターで Inspector などを押すと全パケットを捨てていた。）フォーカスが変わったときは、途中のサンプルを OnApplicationFocus で捨てる。
            if (mode == CupGestureMode.Disabled || paused) return;
            if (count >= batch.Length) { overflow = true; return; }
            batch[count++] = new Reading { acc = acc, gyroSpeed = gyro.magnitude };
        }

        private void LateUpdate()
        {
            // 持ち方調整の画面は、まっすぐに戻るまでカップを使う。古い基準で集めたサンプルを捨て、調整中の傾きでボタンが押されないようにする。
            int version = global::ImuCalibration.GripFrameVersion;
            if (global::ImuCalibration.GripCaptureInProgress || gripVersion != version)
            {
                gripVersion = version;
                ResetSamples();
                ResetTilt();
                return;
            }
            if (mode == CupGestureMode.Directional && tiltForEndScreens)
            {
                count = 0;  // 終了画面では左右の振りを使わない
                UpdateTilt();
                return;
            }
            if (count == 0) return;
            double end = Time.realtimeSinceStartupAsDouble;
            double gap = end - lastBatchEnd;
            if (overflow || count > 8 || (lastBatchEnd >= 0 && gap > CupGestureDetector.MaxPacketGap))
            {
                // 止まった後や再接続の後は、溜まった分を捨てる。新しく届いた静止のパケットで待機し直す。
                ResetSamples();
                return;
            }
            // 6つの値だけのパケットには送信側の時刻がない。1フレーム内にまとまったサンプルの間隔を推定し、
            // 長すぎるまとまりは捨てる。古い入力を再生し直すことはしない。
            double step = lastBatchEnd < 0 ? 0.020 : gap / count;
            lastBatchEnd = end;
            int samples = count;
            count = 0;
            for (int i = 0; i < samples; i++)
            {
                Vector3 a = batch[i].acc;
                float side, other, third;
                if (mode == CupGestureMode.Directional &&
                    global::ImuCalibration.TryProjectGripAcceleration(a, out Vector3 player))
                {
                    // 振りには直線の加速度を使う。補正した傾きの角度を使うと意味が変わる。重力は検出器側で引く。
                    side = player.x;
                    other = player.y;
                    third = player.z;
                }
                else
                {
                    // タイトルの振りと、補正していないメニューは生の軸のまま。
                    side = a.x; other = a.y; third = a.z;
                    if (lateralAxis == DeviceAxis.Y) { side = a.y; other = a.x; }
                    if (lateralAxis == DeviceAxis.Z) { side = a.z; third = a.x; }
                    if (invertLateral) side = -side;
                }
                double time = end - (samples - 1 - i) * step;
                CupGesture hit = detector.Sample(mode, time, side, other, third,
                    batch[i].gyroSpeed, strokeThresholdG, shakeThresholdG);
                if (hit != CupGesture.None)
                {
                    Gesture?.Invoke(hit);
                    // ハンドラーが別のシーン・画面を開いたり、その場でこの入力を止めたりすることがある。
                    return;
                }
            }
        }
    }
}
