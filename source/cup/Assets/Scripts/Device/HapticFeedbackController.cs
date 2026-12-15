using System.Collections.Generic;
using CupCaper.GameplaySFX;
using UnityEngine;

// ゲームの揺れ、水の流出、衝突に応じてカップの振動と効果音を制御する。
public class HapticFeedbackController : MonoBehaviour
{
    [Header("参照")]
    [SerializeField] private CupDisturbanceSystem disturbance;
    [SerializeField] private CupCorrectionJudge judge;
    [SerializeField] private WaterSystem waterSystem;
    [Tooltip("画面上のカップの揺れを取得するコンポーネント。")]
    [SerializeField] private CupController cupController;
    // 模擬入力では送信先を設定しない。
    [SerializeField] private AtomUdpBridge atomBridge;
    private CupWaterSfxPlayer waterSfx;
    private bool tremorAudioStarted;

    // 課題の震えはゲーム側が加えた傾きに合わせ、プレイヤー自身の傾きは強度に含めない。
    [Header("チャレンジ中の震え")]
    [Tooltip("1秒あたりの振動パルス数（Hz）。")]
    [SerializeField] private float tremorRateHz = 6f;
    [Range(0f, 0.5f), Tooltip("パルスの間隔をランダムに変化させる割合（±）。")]
    [SerializeField] private float tremorRateJitter = 0.25f;
    [Range(0.1f, 0.9f), Tooltip("1回のパルス間隔のうち、モーターを駆動する割合。")]
    [SerializeField] private float tremorDutyCycle = 0.6f;
    [Tooltip("手の震えを表す振動の周波数（Hz）。")]
    [SerializeField] private float tremorCarrierHz = 60f;
    [Min(0f), Tooltip("振動を送る画面上の揺れの最小角度（度）。")]
    [SerializeField] private float minGameShakeDegrees = 0.5f;
    [Min(0f), Tooltip("震えが最大強度に達する角度（度）。0の場合はカップの最大傾斜角を使用。")]
    [SerializeField] private float tremorFullScaleDegrees = 38f;
    [Range(0f, 1f), Tooltip("水流の振動を重ねる間の震えの強度倍率。")]
    [SerializeField] private float tremorScaleWhileFlowing = 0.5f;
    [Min(0f), Tooltip("水流の開始・終了時に震えの強度を切り替える時間（秒）。")]
    [SerializeField] private float tremorScaleBlendTime = 0.25f;

    // 旋回や衝突で一度に減った水量は、流出速度の計算から除く。
    [Header("水流の振動")]
    [Tooltip("水がこぼれている間の振動を有効にする。")]
    [SerializeField] private bool flowHaptics = true;
    [Tooltip("水流を表す振動の周波数（Hz）。")]
    [SerializeField] private float flowCarrierHz = 150f;
    [Range(0f, 1f), Tooltip("流出速度が小さいときの水流の振動強度。")]
    [SerializeField] private float flowMinStrength = 0.15f;
    [Range(0f, 1f), Tooltip("流出速度が基準値以上になったときの水流の振動強度。")]
    [SerializeField] private float flowMaxStrength = 0.38f;
    [Min(0.01f), Tooltip("水流の振動が最大強度に達する流出速度（水量単位／秒）。")]
    [SerializeField] private float flowRateForMax = 8f;
    [Min(0.05f), Tooltip("平均流出速度を求める時間幅（秒）。")]
    [SerializeField] private float flowRateWindow = 0.25f;
    [Min(0.03f), Tooltip("水流の振動パルスを送る間隔（秒）。")]
    [SerializeField] private float flowPulseInterval = 0.09f;
    [Min(20), Tooltip("水流の各パルスでモーターを駆動する時間（ミリ秒）。")]
    [SerializeField] private int flowPulseMs = 50;
    [Range(0f, 0.5f), Tooltip("水音の強弱を振動の強さに反映する割合。")]
    [SerializeField] private float flowAudioModulation = 0.2f;

    [Header("水がこぼれ始めたときの振動")]
    [SerializeField] private float flowTapHz = 220f;
    [Range(0f, 1f)] [SerializeField] private float flowTapStrength = 0.27f;
    [Min(20)] [SerializeField] private int flowTapMs = 35;
    [Min(0f), Tooltip("水流の開始とみなす、計測区間内の最小流出量。")]
    [SerializeField] private float flowStartAmount = 0.15f;
    [Min(0f), Tooltip("流出が途切れてから水流が止まったとみなすまでの時間（秒）。")]
    [SerializeField] private float flowStopGrace = 0.12f;
    [Min(0f), Tooltip("再び開始時の振動を鳴らすために必要な、水流の停止時間（秒）。")]
    [SerializeField] private float flowRetapQuiet = 0.5f;

    private readonly struct FlowSample
    {
        public float SampleTime { get; }
        public float Amount { get; }

        public FlowSample(float sampleTime, float amount)
        {
            SampleTime = sampleTime;
            Amount = amount;
        }
    }

    private readonly Queue<FlowSample> flowSamples = new Queue<FlowSample>();
    private bool flowActive;
    private float lastFlowLossTime = float.NegativeInfinity;
    private float flowStoppedAt = float.NegativeInfinity;
    private float nextFlowPulseTime;
    private float eventBusyUntil;

    public AtomUdpBridge AtomBridge
    {
        get => atomBridge;
        set => atomBridge = value;
    }

    public bool FlowActive => flowActive;
    /// <summary>直近の観測区間で平均した流出速度（水量単位/秒）。</summary>
    public float FlowRate { get; private set; }
    public int FlowPulseCount { get; private set; }
    public int FlowTapCount { get; private set; }
    /// <summary>通信処理で上限・補正を適用する前の水流パルス強度。</summary>
    public float LastFlowStrength { get; private set; }

    private bool tremorActive;
    private float nextTremorPulseTime;
    private float tremorMix = 1f;

    public float TremorMix => tremorMix;

    private bool Layered => atomBridge == null || atomBridge.LayeredHaptics;

    private CupDisturbanceSystem boundDisturbance;
    private CupCorrectionJudge boundJudge;
    private WaterSystem boundWater;

    /// <summary>実機の有無にかかわらず記録する、送信補正前の震えの強度。</summary>
    public float LastTremorStrength { get; private set; }
    public int TremorPulseCount { get; private set; }
    public bool TremorActive => tremorActive;

    /// <summary>画面上の傾きと衝撃の振幅から求めた振動強度（0〜1）。プレイヤーの入力は除く。</summary>
    public float GameShakeLevel
    {
        get
        {
            float degrees = (judge != null ? judge.GameTilt.magnitude : 0f)
                          + (cupController != null ? cupController.ShakeAmplitude : 0f);
            if (degrees < minGameShakeDegrees)
            {
                return 0f;
            }
            float fullScale = tremorFullScaleDegrees > 0f ? tremorFullScaleDegrees
                            : cupController != null ? cupController.maxCupTilt : 60f;
            return Mathf.Clamp01(degrees / Mathf.Max(1f, fullScale));
        }
    }

    public void Configure(CupDisturbanceSystem disturbance, CupCorrectionJudge judge,
        WaterSystem waterSystem, CupController cupController)
    {
        this.disturbance = disturbance;
        this.judge = judge;
        this.waterSystem = waterSystem;
        this.cupController = cupController;
    }

    private void OnEnable() => Rebind();
    private void OnDisable() => Unbind();

    public void Rebind()
    {
        Unbind();
        if (cupController == null)
        {
            cupController = FindObjectOfType<CupController>(true);
        }
        if (waterSystem != null)
        {
            waterSfx = waterSystem.GetComponentInChildren<CupWaterSfxPlayer>(true);
        }
        if (waterSfx == null)
        {
            foreach (var candidate in FindObjectsOfType<CupWaterSfxPlayer>(true))
            {
                if (candidate.gameObject.scene != gameObject.scene)
                {
                    continue;
                }
                waterSfx = candidate;
                break;
            }
        }
        boundDisturbance = disturbance;
        boundJudge = judge;
        boundWater = waterSystem;
        if (boundDisturbance != null)
        {
            boundDisturbance.OnDisturbanceStart += StartTremor;
            boundDisturbance.OnDisturbanceEnd += StopTremor;
        }
        if (boundJudge != null)
        {
            boundJudge.OnCorrectionSuccess += PlayCorrectionSuccess;
            boundJudge.OnCorrectionFailed += PlayCorrectionFail;
        }
        if (boundWater != null)
        {
            boundWater.OnShakePulse += PlaySpillFeedback;
            boundWater.OnWaterLost += RecordWaterLost;
        }
    }

    private void Unbind()
    {
        if (boundDisturbance != null)
        {
            boundDisturbance.OnDisturbanceStart -= StartTremor;
            boundDisturbance.OnDisturbanceEnd -= StopTremor;
        }
        StopTremor();
        if (boundJudge != null)
        {
            boundJudge.OnCorrectionSuccess -= PlayCorrectionSuccess;
            boundJudge.OnCorrectionFailed -= PlayCorrectionFail;
        }
        if (boundWater != null)
        {
            boundWater.OnShakePulse -= PlaySpillFeedback;
            boundWater.OnWaterLost -= RecordWaterLost;
        }
        flowSamples.Clear();
        flowActive = false;
        lastFlowLossTime = float.NegativeInfinity;
        flowStoppedAt = float.NegativeInfinity;
        eventBusyUntil = 0f;
        tremorMix = 1f;
        waterSfx = null;
        boundDisturbance = null;
        boundJudge = null;
        boundWater = null;
    }

    // カップの表示更新後に、そのフレームの揺れを振動へ反映する。
    private void LateUpdate()
    {
        if (Time.timeScale <= 0f || Time.deltaTime <= 0f ||
            (waterSystem != null && waterSystem.gameStateManager != null &&
             waterSystem.gameStateManager.State != GamePlayState.Playing))
        {
            StopPulseAudio();
            return;
        }
        UpdateFlow();
        UpdateTremorMix();
        UpdateTremor();
    }

    private void UpdateTremorMix()
    {
        // 水流が重なる間は震えを徐々に弱め、両方の感触を残す。
        float target = Layered && tremorActive && flowActive && flowHaptics ? tremorScaleWhileFlowing : 1f;
        float step = tremorScaleBlendTime > 0f ? Time.deltaTime * Mathf.Max(0.01f, 1f - tremorScaleWhileFlowing) / tremorScaleBlendTime : 1f;
        tremorMix = Mathf.MoveTowards(tremorMix, target, step);
    }

    private void UpdateTremor()
    {
        if (!tremorActive || Time.time < nextTremorPulseTime)
        {
            return;
        }
        // 単発振動の再生中は、優先度の低い震えを送らない。
        if (Layered && Time.time < eventBusyUntil)
        {
            return;
        }

        // 画面がまだ揺れていない間は、次の送信時刻を遅らせずに待つ。
        float level = GameShakeLevel;
        if (level <= 0f)
        {
            return;
        }

        float interval = 1f / Mathf.Max(0.1f, tremorRateHz);
        interval *= 1f + Random.Range(-tremorRateJitter, tremorRateJitter);
        nextTremorPulseTime = Time.time + interval;

        float strength = level * (atomBridge != null ? atomBridge.MaxHapticStrength : 1f) * tremorMix;
        int durationMs = Mathf.RoundToInt(interval * tremorDutyCycle * 1000f);
        LastTremorStrength = strength;
        TremorPulseCount++;
        atomBridge?.SendLayerVibration(AtomUdpBridge.HapticLayer.Tremor, tremorCarrierHz, strength, durationMs);
        if (waterSfx != null && waterSfx.isActiveAndEnabled)
        {
            // 効果音は実機の振動強度の上限に左右されず、振動と同じ拍で鳴らす。
            waterSfx.PlayTremorPulse(level * tremorMix);
            tremorAudioStarted = true;
        }
    }

    private void RecordWaterLost(float amount, bool continuous)
    {
        if (!continuous || amount <= 0f)
        {
            return;
        }
        flowSamples.Enqueue(new FlowSample(Time.time, amount));
        lastFlowLossTime = Time.time;
    }

    private void UpdateFlow()
    {
        float now = Time.time;
        while (flowSamples.Count > 0 && flowSamples.Peek().SampleTime < now - flowRateWindow)
        {
            flowSamples.Dequeue();
        }

        float recentLoss = 0f;
        foreach (FlowSample sample in flowSamples)
        {
            recentLoss += sample.Amount;
        }
        FlowRate = recentLoss / flowRateWindow;

        bool running = now - lastFlowLossTime <= flowStopGrace;
        if (flowActive && !running)
        {
            flowActive = false;
            flowStoppedAt = now;
        }
        if (!flowActive && running && recentLoss >= flowStartAmount)
        {
            flowActive = true;
            nextFlowPulseTime = now;
            // 短い途切れはひと続きの水流として扱い、流れ始めの振動を繰り返さない。
            if (flowHaptics && now - flowStoppedAt >= flowRetapQuiet && CanSendFlow(now))
            {
                FlowTapCount++;
                atomBridge?.SendLayerVibration(AtomUdpBridge.HapticLayer.Flow, flowTapHz, flowTapStrength, flowTapMs);
                nextFlowPulseTime = now + Mathf.Max(flowPulseInterval, flowTapMs / 1000f);
            }
        }

        if (!flowActive || !flowHaptics || now < nextFlowPulseTime || !CanSendFlow(now))
        {
            return;
        }
        nextFlowPulseTime = now + flowPulseInterval;
        float strength = Mathf.Lerp(flowMinStrength, flowMaxStrength, Mathf.Clamp01(FlowRate / flowRateForMax));
        if (waterSfx != null && waterSfx.isActiveAndEnabled && flowAudioModulation > 0f &&
            waterSfx.TryGetSpillEnvelope(out float envelope))
        {
            float gain = 1f + flowAudioModulation * (2f * Mathf.Clamp01(envelope) - 1f);
            strength = Mathf.Clamp(strength * gain, flowMinStrength, flowMaxStrength);
        }
        LastFlowStrength = strength;
        FlowPulseCount++;
        atomBridge?.SendLayerVibration(AtomUdpBridge.HapticLayer.Flow, flowCarrierHz, strength, flowPulseMs);
    }

    // 単一チャンネルの実機では、水流で課題の震えを上書きしない。
    private bool CanSendFlow(float now) => now >= eventBusyUntil && (Layered || !tremorActive);

    private void SendEvent(float frequencyHz, float strength, int durationMs)
    {
        eventBusyUntil = Time.time + durationMs / 1000f;
        if (Layered)
        {
            StopPulseAudio();
        }
        atomBridge?.SendVibration(frequencyHz, strength, durationMs);
    }

    public void StartTremor()
    {
        tremorActive = true;
        nextTremorPulseTime = Time.time;
    }

    public void StopTremor()
    {
        tremorActive = false;
        StopPulseAudio();
    }

    private void StopPulseAudio()
    {
        if (tremorAudioStarted && waterSfx != null)
        {
            waterSfx.StopTremorAudio();
        }
        tremorAudioStarted = false;
    }

    public void PlayCorrectionSuccess()
    {
        SendEvent(200f, 0.25f, 100);
    }

    public void PlayCorrectionFail()
    {
        SendEvent(150f, 0.4f, 400);
    }

    public void PlayStageWarning(bool isDoor)
    {
        if (tremorActive)
        {
            return;
        }
        if (isDoor)
        {
            SendEvent(200f, 0.2f, 120);
        }
        else
        {
            SendEvent(120f, 0.35f, 200);
        }
    }

    public void PlaySpillFeedback(float shakeAmount)
    {
        // 小さな衝撃で課題の震えのリズムを中断しない。
        if (tremorActive)
        {
            return;
        }
        float t = Mathf.InverseLerp(4f, 16f, shakeAmount);
        float strength = Mathf.Lerp(0.19f, 0.55f, t);
        int durationMs = (int)Mathf.Lerp(120f, 300f, t);
        SendEvent(80f, strength, durationMs);
    }
}
