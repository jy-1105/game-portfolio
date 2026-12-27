using System;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>実機の持ち方、または模擬入力のゼロ点を基準に、プレイヤーから見た傾きを求める。</summary>
public class ImuCalibration : MonoBehaviour
{
    [Header("参照")]
    [Tooltip("IMU入力を読み取るコンポーネント（IImuInputProvider）。")]
    [SerializeField] private MonoBehaviour providerSource;

    [Header("軸と感度（実機の取り付け向きは持ち方調整で決定）")]
    [FormerlySerializedAs("invertX")] [SerializeField] private bool invertPitch = true;
    [FormerlySerializedAs("invertY")] [SerializeField] private bool invertRoll;
    [FormerlySerializedAs("sensitivityX")] [SerializeField] private float pitchSensitivity = 1f;
    [FormerlySerializedAs("sensitivityY")] [SerializeField] private float rollSensitivity = 1f;
    [Tooltip("表示と判定に使う前後・左右の傾きの倍率。1なら実機と同じ角度。")]
    [Min(0f)] [SerializeField] private float tiltGain = 1.5f;

    [Header("フィルタ")]
    [Tooltip("平滑化の時定数（秒）。大きいほど滑らかになるが、反応が遅れる")]
    [FormerlySerializedAs("smoothing")] [Min(0f)] [SerializeField] private float smoothingTime = 0.12f;
    [Tooltip("前後・左右を合わせた傾きのデッドゾーン（度）。設定値の2倍で補正なしの傾きに戻る。")]
    [Min(0f)] [SerializeField] private float deadZone = 1.5f;

    /// <summary>補正後の傾き（度）。x = 前後（ピッチ）、y = 左右（ロール）。</summary>
    public Vector2 CalibratedTilt { get; private set; }

    /// <summary>持ち方の調整またはゼロ点補正が済み、補正後の傾きがゼロに戻ったときに通知する。</summary>
    public event Action OnCalibrated;

    public event Action OnGripCalibrationRequested;
    public bool IsConnected => Provider != null && Provider.IsConnected;
    public bool IsMock => MockProvider != null;
    public MockImuInputProvider MockProvider => providerSource as MockImuInputProvider;
    public bool UsesRealGrip => providerSource is AtomUdpBridge;
    public float GyroMagnitude => Provider != null ? Provider.GyroMagnitude : 0f;
    public float RawRollDeg => Provider != null ? Provider.RawRollDeg : 0f;
    public float RawPitchDeg => Provider != null ? Provider.RawPitchDeg : 0f;
    public bool GripReady => !UsesRealGrip || (sharedGripValid && !GripCaptureInProgress);
    public bool HasFreshGripSample
    {
        get
        {
            var bridge = providerSource as AtomUdpBridge;
            if (bridge == null || !bridge.isActiveAndEnabled || !bridge.IsConnected || bridge.ReceivedPackets < 1)
            {
                return false;
            }
            double age = Time.realtimeSinceStartupAsDouble - bridge.LastPacketRealtime;
            return age >= 0d && age <= CupGripCalibration.MaximumAge &&
                   CupGripFrame.FiniteVector(bridge.Accel) && CupGripFrame.FiniteVector(bridge.Gyro);
        }
    }
    public bool CanUseGrip => !UsesRealGrip || (GripReady && HasFreshGripSample &&
                              ((AtomUdpBridge)providerSource).AtomIp == sharedDevice);
    public bool GripActive => capture.Active;
    public GripCalibrationPhase GripPhase => capture.Phase;
    public float GripProgress => capture.Progress;

    public void SetProviderSource(MonoBehaviour source) => providerSource = source;

    /// <summary>模擬入力の平滑化の残りだけを消す。ゼロ点と実機の補正値は変えない。</summary>
    public void ClearMockTilt()
    {
        if (IsMock)
        {
            CalibratedTilt = Vector2.zero;
        }
    }

    private IImuInputProvider Provider => providerSource as IImuInputProvider;
    private readonly CupGripCalibration capture = new CupGripCalibration();
    private static CupGripFrame sharedGrip;
    private static string sharedDevice;
    private static bool sharedGripValid;
    private static ImuCalibration captureOwner;
    public static bool GripCaptureInProgress => captureOwner != null && captureOwner.GripActive;
    public static int GripFrameVersion { get; private set; }

    // 実機は持ち方の座標系を使う。角度入力ではゼロ点との差を使う。
    private float rollZero, pitchZero;
    private bool hasZero;
    private static bool sharedZeroValid;
    private static float sharedRollZero, sharedPitchZero;
    private string captureDevice;
    private long inspectedPacket = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession()
    {
        // ドメインリロードなしで再生した場合も、前回の補正を持ち越さない。
        sharedGripValid = sharedZeroValid = false;
        sharedDevice = null;
        captureOwner = null;
        GripFrameVersion = 0;
    }

    public static bool TryProjectGripAcceleration(Vector3 sensorSpecificForce, out Vector3 player)
    {
        player = Vector3.zero;
        if (!sharedGripValid || GripCaptureInProgress || !CupGripFrame.FiniteVector(sensorSpecificForce))
        {
            return false;
        }
        player = sharedGrip.ProjectAcceleration(sensorSpecificForce);
        return true;
    }

    private void Start()
    {
        if (Provider == null)
        {
            Debug.LogError($"[{nameof(ImuCalibration)}] providerSource に IImuInputProvider が設定されていません。", this);
            enabled = false;
            return;
        }
        if (UsesRealGrip)
        {
            return;
        }
        if (sharedZeroValid)
        {
            rollZero = sharedRollZero;
            pitchZero = sharedPitchZero;
            hasZero = true;
        }
        else
        {
            Calibrate();
        }
    }

    private void OnDisable() => CancelGripCalibration();

    public void RequestGripCalibration()
    {
        if (UsesRealGrip)
        {
            OnGripCalibrationRequested?.Invoke();
        }
    }

    public void BeginGripCalibration()
    {
        if (!UsesRealGrip)
        {
            return;
        }
        if (captureOwner != null && captureOwner != this)
        {
            captureOwner.CancelGripCalibration();
        }
        captureOwner = this;
        captureDevice = null;
        capture.Begin();
        CalibratedTilt = Vector2.zero;
    }

    public void CancelGripCalibration()
    {
        capture.Cancel();
        if (captureOwner == this)
        {
            captureOwner = null;
        }
        captureDevice = null;
    }

    private void Update()
    {
        if (!UsesRealGrip && Input.GetKeyDown(KeyCode.C))
        {
            Calibrate();
        }
        if (!IsConnected)
        {
            capture.Interrupt();
            CalibratedTilt = Vector2.zero;
            return;
        }

        Vector2 target;
        if (providerSource is AtomUdpBridge bridge)
        {
            if (!TryGetDeviceTilt(bridge, out target))
            {
                return;
            }
        }
        else
        {
            if (!hasZero)
            {
                Calibrate();
            }
            target = new Vector2(Mathf.DeltaAngle(pitchZero, Provider.RawPitchDeg),
                                 Mathf.DeltaAngle(rollZero, Provider.RawRollDeg));
            if (invertPitch)
            {
                target.x = -target.x;
            }
            if (invertRoll)
            {
                target.y = -target.y;
            }
        }
        // ポーズ中はゲーム時間が進まないため、メニューには平滑化前の左右の傾き（左が正）を渡す。
        // 方向キーの模擬入力はメニューのキー操作と二重にならないよう渡さない。
        if (UsesRealGrip)
        {
            CupMenuControls.CupGestureInput.PublishTilt(target.y * Mathf.Sign(rollSensitivity));
        }
        target.x *= pitchSensitivity * tiltGain;
        target.y *= rollSensitivity * tiltGain;
        target = SoftDeadZone(target, deadZone);
        float alpha = smoothingTime > 0f ? 1f - Mathf.Exp(-Time.deltaTime / smoothingTime) : 1f;
        CalibratedTilt = Vector2.Lerp(CalibratedTilt, target, alpha);
    }

    private bool TryGetDeviceTilt(AtomUdpBridge bridge, out Vector2 target)
    {
        target = Vector2.zero;
        double now = Time.realtimeSinceStartupAsDouble;
        if (!HasFreshGripSample)
        {
            capture.Interrupt();
            CalibratedTilt = Vector2.zero;
            return false;
        }
        if (bridge.ReceivedPackets != inspectedPacket)
        {
            inspectedPacket = bridge.ReceivedPackets;
            string device = bridge.AtomIp;
            if (sharedGripValid && device != sharedDevice)
            {
                sharedGripValid = false;
                GripFrameVersion++;
            }
            if (GripActive && captureDevice != device)
            {
                capture.Interrupt();
                captureDevice = device;
            }
        }
        if (GripActive)
        {
            capture.Feed(bridge.ReceivedPackets, bridge.LastPacketRealtime, now, bridge.Accel, bridge.Gyro);
            if (capture.Phase == GripCalibrationPhase.Complete)
            {
                sharedGrip = capture.Frame;
                sharedDevice = bridge.AtomIp;
                sharedGripValid = true;
                captureOwner = null;
                // 持ち方を合わせ直したら、キーボード操作からカップ操作に戻す。
                CupInputMode.UseCup();
                GripFrameVersion++;
                CalibratedTilt = Vector2.zero;
                OnCalibrated?.Invoke();
            }
            return false;
        }
        if (!GripReady)
        {
            CalibratedTilt = Vector2.zero;
            return false;
        }
        target = sharedGrip.MeasureTilt(bridge.Accel);
        return true;
    }

    /// <summary>小さな傾きを方向を保ったまま弱める。大きさが設定幅の2倍に達すると元の値に戻る。</summary>
    public static Vector2 SoftDeadZone(Vector2 tilt, float deadZone)
    {
        if (deadZone <= 0f)
        {
            return tilt;
        }
        float size = tilt.magnitude;
        float edge = deadZone * 2f;
        if (size >= edge)
        {
            return tilt;
        }
        float u = size / edge;
        return tilt * (u * (2f - u));
    }

    /// <summary>実機は持ち方を取り直し、角度入力は現在の角度をゼロ点にする。方向キーのゼロ点は常に 0 度。</summary>
    public void Calibrate()
    {
        if (UsesRealGrip)
        {
            RequestGripCalibration();
            return;
        }
        if (IsMock)
        {
            // 方向キーを押している途中の角度をゼロ点にすると、離した後もカップが傾いたままになる。
            TryApplyZero(0f, 0f);
        }
        else if (IsConnected)
        {
            TryApplyZero(Provider.RawPitchDeg, Provider.RawRollDeg);
        }
    }

    /// <summary>角度入力用のゼロ点補正。実機では前方向の測定も必要になる。</summary>
    public bool TryApplyZero(float rawPitchDeg, float rawRollDeg)
    {
        if (UsesRealGrip || !IsConnected || float.IsNaN(rawPitchDeg) || float.IsInfinity(rawPitchDeg) ||
            float.IsNaN(rawRollDeg) || float.IsInfinity(rawRollDeg))
        {
            return false;
        }
        rollZero = sharedRollZero = rawRollDeg;
        pitchZero = sharedPitchZero = rawPitchDeg;
        hasZero = sharedZeroValid = true;
        CalibratedTilt = Vector2.zero;
        OnCalibrated?.Invoke();
        return true;
    }
}
