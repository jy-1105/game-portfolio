using UnityEngine;

// 起動時に入力元を選び、模擬入力では実機の受信ポートを開かない。
[DefaultExecutionOrder(-100)]
public class ImuInputSelector : MonoBehaviour
{
    [Tooltip("有効時はATOMのUDP入力、無効時は矢印キーによる模擬入力を使う。")]
    public bool useRealDevice = true;

    [Header("参照")]
    public AtomUdpBridge atomBridge;
    public MockImuInputProvider mockProvider;
    public ImuCalibration calibration;
    [Tooltip("実機入力時に振動命令を送るための参照。")]
    public HapticFeedbackController haptic;

    void Awake() => Apply();

    // シーン生成時は参照を設定した後にも呼ばれる。
    // プレイヤーが「キーボード操作」を選んだ場合は、シーンの設定より優先する。
    public void Apply()
    {
        bool real = useRealDevice && atomBridge != null && (!CupInputMode.Keyboard || CupInputMode.ProbingDevice);
        if (!real && mockProvider == null) mockProvider = gameObject.AddComponent<MockImuInputProvider>();
        if (atomBridge != null) atomBridge.enabled = real;
        if (mockProvider != null) mockProvider.enabled = !real;

        MonoBehaviour provider = real ? (MonoBehaviour)atomBridge : mockProvider;
        if (calibration != null) calibration.SetProviderSource(provider);
        if (haptic != null) haptic.AtomBridge = real ? atomBridge : null;
    }
}
