using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

/// <summary>ATOM Matrix から加速度・角速度を受信し、振動・LED の指示を返す。</summary>
public class AtomUdpBridge : MonoBehaviour, IImuInputProvider
{
    private const float ConnectionTimeout = 1f;
    private const float MinFrequencyHz = 20f;
    private const float MaxFrequencyHz = 500f;
    private const int MinDurationMs = 20;
    private const int MaxDurationMs = 1000;

    [Header("ポート")]
    [SerializeField] private int imuReceivePort = 5005;
    [SerializeField] private int hapticSendPort = 5006;

    [Header("振動")]
    [Tooltip("振動の強さの上限（0～1）。")]
    [Range(0f, 1f)]
    [SerializeField] private float maxHapticStrength = 1f;

    [Tooltip("すべての振動に掛ける強さの倍率（1で変更なし）。上限を超えた分は切り捨てる。")]
    [Range(1f, 3f)]
    [SerializeField] private float hapticGain = 1.4f;

    [Tooltip("弱い振動を感じ取りやすくする補正係数（0で補正なし）。")]
    [Range(0f, 1f)]
    [SerializeField] private float hapticBoost = 0.10f;

    [Tooltip("手の震えと水流を別々に送り、カップ側で合成するかどうか。")]
    [SerializeField] private bool layeredHaptics = true;

    [Header("ログ")]
    [SerializeField] private bool logImu;
    [SerializeField] private bool logHaptic;

    private UdpClient imuReceiver;
    private UdpClient hapticSender;
    private IPEndPoint senderEndPoint = new IPEndPoint(IPAddress.Any, 0);
    private IPAddress atomAddress;
    private float lastReceiveTime = float.NegativeInfinity;

    private bool peerAdvertisesLeds;
    private ChallengeLed lastLedCommand;

    public enum ChallengeLed
    {
        Off,
        Warning,
        Fail,
        Success
    }

    // LED の対応状況は直近の有効なパケットで判定する。
    public bool SupportsChallengeLeds => isActiveAndEnabled && peerAdvertisesLeds &&
        IsConnected && atomAddress != null && hapticSender != null;

    public Vector3 Accel { get; private set; }
    public Vector3 Gyro { get; private set; }
    public string AtomIp => atomAddress != null ? atomAddress.ToString() : "";

    /// <summary>有効なパケットの受信数。値が同じでも新しいサンプルを区別できる。</summary>
    public long ReceivedPackets { get; private set; }

    /// <summary>最後に有効なパケットを受信した実時間（秒）。</summary>
    public double LastPacketRealtime { get; private set; }

    public float MaxHapticStrength => maxHapticStrength;

    public float HapticBoost => hapticBoost;

    /// <summary>上限に近いほど補正を弱め、微弱な振動を感じ取りやすくする。</summary>
    public static float ApplyBoost(float s, float boost, float cap)
    {
        if (cap <= 0f)
        {
            return 0f;
        }
        if (boost <= 0f)
        {
            return s;
        }
        return Mathf.Clamp(s + boost * s * (1f - s / cap), 0f, cap);
    }

    public bool IsConnected => Time.unscaledTime - lastReceiveTime < ConnectionTimeout;
    public float GyroMagnitude => Gyro.magnitude;

    public float RawRollDeg => Mathf.Atan2(Accel.y, Accel.z) * Mathf.Rad2Deg;
    public float RawPitchDeg => Mathf.Atan2(-Accel.x, new Vector2(Accel.y, Accel.z).magnitude) * Mathf.Rad2Deg;

    private void Start()
    {
        try
        {
            imuReceiver = new UdpClient(imuReceivePort);
            imuReceiver.Client.Blocking = false;
            hapticSender = new UdpClient();
        }
        catch (SocketException e)
        {
            Debug.LogError($"[{nameof(AtomUdpBridge)}] ポート{imuReceivePort}を開けません: {e.Message}", this);
            Close();
            enabled = false;
        }
    }

    private void Update()
    {
        try
        {
            while (imuReceiver.Available > 0)
            {
                byte[] packet = imuReceiver.Receive(ref senderEndPoint);
                string message = Encoding.UTF8.GetString(packet);
                if (!TryParseImu(message, out Vector3 accel, out Vector3 gyro, out bool advertisesLeds))
                {
                    continue;
                }

                ApplySensorSample(accel, gyro, advertisesLeds);
            }
        }
        catch (SocketException e)
        {
            Debug.LogWarning($"[{nameof(AtomUdpBridge)}] 受信エラー: {e.Message}", this);
        }
    }

    private void ApplySensorSample(Vector3 accel, Vector3 gyro, bool advertisesLeds)
    {
        // 送信元を切り替える前に、前のデバイスの LED を消す。
        if (!senderEndPoint.Address.Equals(atomAddress))
        {
            ClearLastLed();
        }
        if (!advertisesLeds)
        {
            lastLedCommand = ChallengeLed.Off;
        }
        peerAdvertisesLeds = advertisesLeds;
        Accel = accel;
        Gyro = gyro;
        atomAddress = senderEndPoint.Address;
        lastReceiveTime = Time.unscaledTime;
        ReceivedPackets++;
        LastPacketRealtime = Time.realtimeSinceStartupAsDouble;

        // フレーム内の短い動きも検出できるよう、有効なサンプルを受信順に渡す。
        CupMenuControls.CupGestureInput.PublishRawPacket(accel, gyro);

        if (logImu)
        {
            Debug.Log($"[{nameof(AtomUdpBridge)}] ACC: {accel} / GYRO: {gyro}", this);
        }
    }

    private void OnDisable()
    {
        ClearLastLed();
        peerAdvertisesLeds = false;
    }

    private void ClearLastLed()
    {
        if (lastLedCommand != ChallengeLed.Off)
        {
            TrySendChallengeLed(ChallengeLed.Off);
        }
        lastLedCommand = ChallengeLed.Off;
    }

    public bool TrySendChallengeLed(ChallengeLed signal)
    {
        // 無効化時にも、最後の消灯だけは送れるようにする。
        if (!peerAdvertisesLeds || atomAddress == null || hapticSender == null || !IsConnected ||
            (signal != ChallengeLed.Off && !isActiveAndEnabled))
        {
            return false;
        }

        string command;
        switch (signal)
        {
            case ChallengeLed.Warning:
                command = "LED,WARN";
                break;
            case ChallengeLed.Fail:
                command = "LED,FAIL";
                break;
            case ChallengeLed.Success:
                command = "LED,OK";
                break;
            case ChallengeLed.Off:
                if (lastLedCommand == ChallengeLed.Off)
                {
                    return true;
                }
                command = "LED,OFF";
                break;
            default:
                return false;
        }
        if (!Send(command))
        {
            return false;
        }
        lastLedCommand = signal;
        return true;
    }

    private void OnDestroy()
    {
        Close();
    }

    public void SendVibration(float frequencyHz, float strength, int durationMs)
    {
        if (atomAddress == null)
        {
            return;
        }
        Prepare(ref frequencyHz, ref strength, ref durationMs);
        Send(string.Format(CultureInfo.InvariantCulture, "VIB,{0:F1},{1:F2},{2}", frequencyHz, strength, durationMs));
    }

    /// <summary>継続的な振動の種類。単発のイベント振動は実機側で優先される。</summary>
    public enum HapticLayer
    {
        Tremor = 1,
        Flow = 2
    }

    /// <summary>手の震えと水流の振動を送る。合成が無効のときは単発振動として送る。</summary>
    public void SendLayerVibration(HapticLayer layer, float frequencyHz, float strength, int durationMs)
    {
        if (!layeredHaptics)
        {
            SendVibration(frequencyHz, strength, durationMs);
            return;
        }
        if (atomAddress == null)
        {
            return;
        }
        Prepare(ref frequencyHz, ref strength, ref durationMs);
        string command = string.Format(
            CultureInfo.InvariantCulture, "VIBL,{0},{1:F1},{2:F2},{3},{4:F2}",
            (int)layer, frequencyHz, strength, durationMs, maxHapticStrength);
        Send(command);
    }

    public bool LayeredHaptics => layeredHaptics;

    // 強度の上限と補正は、単発・継続のいずれも送信直前に一度だけ適用する。
    private void Prepare(ref float frequencyHz, ref float strength, ref int durationMs)
    {
        frequencyHz = Mathf.Clamp(frequencyHz, MinFrequencyHz, MaxFrequencyHz);
        strength = Mathf.Clamp(strength * hapticGain, 0f, maxHapticStrength);
        strength = ApplyBoost(strength, hapticBoost, maxHapticStrength);
        durationMs = Mathf.Clamp(durationMs, MinDurationMs, MaxDurationMs);
    }

    private bool Send(string command)
    {
        byte[] data = Encoding.UTF8.GetBytes(command);

        try
        {
            hapticSender.Send(data, data.Length, new IPEndPoint(atomAddress, hapticSendPort));
            if (logHaptic)
            {
                Debug.Log($"[{nameof(AtomUdpBridge)}] 送信: {command}", this);
            }
            return true;
        }
        catch (SocketException e)
        {
            Debug.LogWarning($"[{nameof(AtomUdpBridge)}] UDP送信に失敗: {e.Message}", this);
            return false;
        }
    }

    [ContextMenu("Test Vibration")]
    private void TestVibration()
    {
        SendVibration(150f, 0.2f, 250);
    }

    // 先頭6列は加速度と角速度。任意の7列目で LED 対応を判別する。
    private bool TryParseImu(string message, out Vector3 accel, out Vector3 gyro, out bool advertisesLeds)
    {
        accel = Vector3.zero;
        gyro = Vector3.zero;
        advertisesLeds = false;

        string[] values = message.Split(',');
        if (values.Length < 6)
        {
            return false;
        }

        var numbers = new float[6];
        for (int i = 0; i < 6; i++)
        {
            if (!float.TryParse(values[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])
                || float.IsNaN(numbers[i]) || float.IsInfinity(numbers[i]))
            {
                Debug.LogWarning($"[{nameof(AtomUdpBridge)}] 不正なIMUデータ: {message}", this);
                return false;
            }
        }

        advertisesLeds = values.Length >= 7 && values[6].Trim() == "LED1";
        accel = new Vector3(numbers[0], numbers[1], numbers[2]);
        gyro = new Vector3(numbers[3], numbers[4], numbers[5]);
        return true;
    }

    private void Close()
    {
        imuReceiver?.Close();
        imuReceiver = null;
        hapticSender?.Close();
        hapticSender = null;
    }
}
