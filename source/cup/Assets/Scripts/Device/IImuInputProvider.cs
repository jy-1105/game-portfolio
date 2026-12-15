/// <summary>実機と模擬入力で共有する、補正前の傾き（度）と接続状態。</summary>
public interface IImuInputProvider
{
    bool IsConnected { get; }
    float RawRollDeg { get; }
    float RawPitchDeg { get; }

    /// <summary>回転の速さ（度/秒）。</summary>
    float GyroMagnitude { get; }
}
