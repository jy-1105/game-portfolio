using CorridorHome;
using CupCaper.GameplaySFX;
using UnityEngine;

// カップの動きと実際の水量変化から、水の揺れ・こぼれ・補充の音を鳴らす。
public class CupWaterSfxBridge : MonoBehaviour
{
    [Header("効果音プレイヤー")]
    public CupWaterSfxPlayer sfx;

    [Header("ゲーム進行")]
    public GameStateManager gameStateManager;
    public WaterSystem waterSystem;
    public CupCorrectionJudge judge;
    [Tooltip("動きと傾きを読み取る表示用カップ。")]
    public CupController cupController;
    [Tooltip("入力の補正や接続状態の変化を検出するための参照。")]
    public ImuCalibration calibration;
    [Tooltip("給水範囲を離れたときに給水音を止めるための参照。")]
    public CorridorRefill refill;
    public Transform player;

    [Header("カップの動きと水の揺れ音")]
    [Tooltip("水の揺れ音を鳴らし始めるカップの傾き速度（度/秒）。")]
    public float tiltSpeedThreshold = 30f;
    [Tooltip("水の揺れ音が最も強くなる傾き速度（度/秒）。")]
    public float tiltSpeedFull = 240f;
    [Tooltip("水の揺れ音を鳴らし始める水平方向の加速度（m/s²）。")]
    public float accelThreshold = 8f;
    [Tooltip("水の揺れ音が最も強くなる水平方向の加速度（m/s²）。")]
    public float accelFull = 32f;
    [Tooltip("効果音に使う動きの値を滑らかにする時間（秒）。")]
    public float motionSmoothing = 0.05f;
    [Tooltip("揺れ音を鳴らす強さの目安。0.85ならピークから15％下がった時点で鳴る。")]
    [Range(0.5f, 0.99f)] public float peakRelease = 0.85f;
    [Tooltip("揺れ音を再び鳴らすために、直近の最小値から必要な強さの上昇量（0～1）。")]
    [Range(0.02f, 1f)] public float rearmRise = 0.15f;
    [Tooltip("揺れ音を鳴らすときの最小の強さ。")]
    [Range(0f, 1f)] public float sloshMinIntensity = 0.3f;
    [Range(0f, 1f)] public float sloshMaxIntensity = 1f;
    [Tooltip("残量がわずかなときの揺れ音の倍率。満水時は1、空なら無音。")]
    [Range(0f, 1f)] public float emptyCupSloshGain = 0.5f;
    [Tooltip("開始・再開・補正・接続の切り替え・瞬間移動後に揺れ音を抑える時間（秒）。")]
    public float sensorSettleSeconds = 0.4f;
    [Tooltip("1フレームの移動を瞬間移動とみなし、揺れ音の基準を取り直す距離（m）。")]
    public float teleportDistance = 0.75f;
    [Tooltip("水がこぼれた直後に揺れ音を抑える時間（秒）。")]
    public float sloshQuietAfterSpill = 0.3f;
    [Tooltip("水が流れ続けている間も揺れ音を鳴らす。")]
    public bool sloshDuringFlow = false;

    [Header("水の流出音")]
    [Tooltip("単発の流出音が最大になる水の減少量（満水量に対する％）。")]
    public float burstFullPercent = 35f;
    [Range(0f, 1f)] public float burstMinIntensity = 0.2f;
    [Tooltip("水流音が最大になる流出速度（満水量に対する％/秒）。")]
    public float flowFullPercentPerSecond = 12f;
    [Range(0f, 1f)] public float flowMinIntensity = 0.4f;
    [Tooltip("水が流れているとみなす最低流出速度（満水量に対する％/秒）。")]
    public float flowStartPercentPerSecond = 0.2f;
    [Tooltip("流出が止まってから水流音を終えるまでの時間（秒）。")]
    public float flowStopDelay = 0.12f;

    [Header("給水")]
    [Tooltip("水量が増えた後も給水音を鳴らす時間（秒）。")]
    public float refillSoundSeconds = 0.9f;

    [Header("カップの接触音")]
    [Tooltip("カップの接触音を続けて鳴らすときの最短間隔（秒）。")]
    public float cupTouchMinInterval = 0.25f;

    WaterSystem boundWater;
    ImuCalibration boundCalibration;

    bool wasPlaying;
    bool lastConnected;

    // 同じフレームの判定が終わった後、LateUpdate でまとめて再生する。
    float pendingBurstUnits;
    float pendingFlowUnits;
    bool pendingRefill;
    bool rebaselineRequested;

    bool flowing;
    float lastFlowTime;
    float lastBurstTime = float.NegativeInfinity;

    bool refillActive;
    float refillEndTime;

    float lastTouchTime = float.NegativeInfinity;

    int motionSamples;
    float settleUntil;
    Vector2 audioTilt, prevAudioTilt;
    Vector3 prevCupPosition, prevCupVelocity;
    float smoothTiltSpeed, smoothAccel;
    bool sloshArmed = true;
    float sloshPeak, sloshDip;

    bool IsPlaying => gameStateManager == null || gameStateManager.State == GamePlayState.Playing;

    void OnEnable() => Rebind();

    void OnDisable()
    {
        Unbind();
        StopGameplayAudio();
        wasPlaying = false;
    }

    public void Rebind()
    {
        Unbind();
        boundWater = waterSystem;
        boundCalibration = calibration;
        if (boundWater != null)
        {
            boundWater.OnWaterLost += HandleWaterLost;
            boundWater.OnWaterAdded += HandleWaterAdded;
        }
        if (boundCalibration != null) boundCalibration.OnCalibrated += RequestRebaseline;
        lastConnected = calibration != null && calibration.IsConnected;
    }

    void Unbind()
    {
        if (boundWater != null)
        {
            boundWater.OnWaterLost -= HandleWaterLost;
            boundWater.OnWaterAdded -= HandleWaterAdded;
        }
        if (boundCalibration != null) boundCalibration.OnCalibrated -= RequestRebaseline;
        boundWater = null;
        boundCalibration = null;
    }

    void HandleWaterLost(float units, bool continuous)
    {
        if (!IsPlaying) return;
        if (continuous) pendingFlowUnits += units;
        else pendingBurstUnits += units;
    }

    void HandleWaterAdded(float units)
    {
        if (IsPlaying) pendingRefill = true;
    }

    void RequestRebaseline() => rebaselineRequested = true;

    // 接触通知が続いても、同じ接触音を短時間に重ねない。
    public void NotifyCupContact()
    {
        if (!IsPlaying || sfx == null || Time.time - lastTouchTime < cupTouchMinInterval) return;
        lastTouchTime = Time.time;
        sfx.PlayCupTouch();
    }

    void LateUpdate()
    {
        if (!IsPlaying)
        {
            if (wasPlaying) StopGameplayAudio();
            wasPlaying = false;
            ClearPending();
            return;
        }
        if (!wasPlaying)
        {
            wasPlaying = true;
            ResetWaterState();
            Rebaseline();
        }

        bool connected = calibration != null && calibration.IsConnected;
        if (connected != lastConnected || rebaselineRequested) Rebaseline();
        lastConnected = connected;
        rebaselineRequested = false;

        float dt = Time.deltaTime;
        if (sfx == null || dt <= 0f)
        {
            ClearPending();
            return;
        }

        UpdateSpill(dt);
        UpdateRefill();
        UpdateSlosh(dt);
        ClearPending();
    }

    void UpdateSpill(float dt)
    {
        float maxWater = waterSystem != null ? Mathf.Max(1f, waterSystem.FeedbackWater) : 1f;

        if (pendingBurstUnits > 0f)
        {
            float percent = pendingBurstUnits / maxWater * 100f;
            sfx.PlaySpillBurst(Mathf.Lerp(burstMinIntensity, 1f, Ratio(percent, 0f, burstFullPercent)));
            lastBurstTime = Time.time;
        }

        // フレームごとの減少量を毎秒の流量に直して、音量を決める。
        float ratePercent = pendingFlowUnits / dt / maxWater * 100f;
        if (pendingFlowUnits > 0f && ratePercent >= flowStartPercentPerSecond)
        {
            flowing = true;
            lastFlowTime = Time.time;
            sfx.SetSpillIntensity(Mathf.Lerp(flowMinIntensity, 1f, Ratio(ratePercent, 0f, flowFullPercentPerSecond)));
        }
        else if (flowing && Time.time - lastFlowTime > flowStopDelay)
        {
            // 流れを止める際のしずく音は一度だけ鳴らす。
            flowing = false;
            sfx.StopSpill(true);
        }
    }

    void UpdateRefill()
    {
        if (pendingRefill)
        {
            refillActive = true;
            refillEndTime = Time.time + Mathf.Max(0.05f, refillSoundSeconds);
            sfx.SetRefill(true);
        }
        if (!refillActive) return;

        bool leftRange = refill != null && player != null && !refill.InRange(player);
        if (Time.time >= refillEndTime || leftRange)
        {
            refillActive = false;
            sfx.SetRefill(false);
        }
    }

    void UpdateSlosh(float dt)
    {
        Transform cup = cupController != null && cupController.cup != null ? cupController.cup : transform;
        Vector3 position = cup.position;

        // 画面で見える傾きと音をそろえるため、描画時と同じ角度・速度制限を使う。
        Vector2 target = judge != null ? judge.CurrentCupTilt : Vector2.zero;
        float maxTilt = cupController != null ? cupController.maxCupTilt : 60f;
        if (target.magnitude > maxTilt) target = target.normalized * maxTilt;
        float maxSpeed = cupController != null ? cupController.maxTiltSpeed : 220f;
        audioTilt = Vector2.MoveTowards(audioTilt, target, maxSpeed * dt);

        if (motionSamples > 0 && (position - prevCupPosition).magnitude > teleportDistance)
            Rebaseline();

        float tiltSpeed = 0f, accel = 0f;
        Vector3 velocity = Vector3.zero;
        if (motionSamples >= 1)
        {
            tiltSpeed = (audioTilt - prevAudioTilt).magnitude / dt;
            velocity = (position - prevCupPosition) / dt;
        }
        if (motionSamples >= 2)
        {
            Vector3 a = (velocity - prevCupVelocity) / dt;
            accel = new Vector2(a.x, a.z).magnitude; // 歩行の上下動を水の揺れに数えない。
        }
        prevAudioTilt = audioTilt;
        prevCupPosition = position;
        prevCupVelocity = velocity;
        if (motionSamples < 3)
        {
            motionSamples++;
            return;
        }

        float alpha = motionSmoothing <= 0f ? 1f : 1f - Mathf.Exp(-dt / motionSmoothing);
        smoothTiltSpeed = Mathf.Lerp(smoothTiltSpeed, tiltSpeed, alpha);
        smoothAccel = Mathf.Lerp(smoothAccel, accel, alpha);

        if (Time.time < settleUntil)
        {
            sloshArmed = true;
            sloshPeak = 0f;
            return;
        }

        float intensity = Mathf.Max(
            Ratio(smoothTiltSpeed, tiltSpeedThreshold, tiltSpeedFull),
            Ratio(smoothAccel, accelThreshold, accelFull));
        bool moving = smoothTiltSpeed >= tiltSpeedThreshold || smoothAccel >= accelThreshold;

        if (sloshArmed)
        {
            if (!moving)
            {
                sloshPeak = 0f;
                return;
            }
            sloshPeak = Mathf.Max(sloshPeak, intensity);
            if (intensity < sloshPeak * peakRelease)
            {
                FireSlosh(sloshPeak);
                sloshArmed = false;
                sloshDip = intensity;
            }
        }
        else if (!moving)
        {
            sloshArmed = true;
            sloshPeak = 0f;
        }
        else
        {
            sloshDip = Mathf.Min(sloshDip, intensity);
            if (intensity > sloshDip + rearmRise)
            {
                sloshArmed = true;
                sloshPeak = intensity;
            }
        }
    }

    void FireSlosh(float peak)
    {
        if (waterSystem != null && waterSystem.CurrentWater <= 0f) return;
        if (!sloshDuringFlow && flowing) return;
        if (Time.time - lastBurstTime < sloshQuietAfterSpill) return;
        float fill = waterSystem != null ? waterSystem.WaterRatio : 1f;
        float intensity = Mathf.Lerp(sloshMinIntensity, sloshMaxIntensity, peak);
        sfx.PlaySlosh(intensity * Mathf.Lerp(emptyCupSloshGain, 1f, fill));
    }

    // 再接続などで位置が飛んだ直後は、動きの基準を取り直す。
    void Rebaseline()
    {
        motionSamples = 0;
        audioTilt = prevAudioTilt = judge != null ? judge.CurrentCupTilt : Vector2.zero;
        smoothTiltSpeed = smoothAccel = 0f;
        sloshArmed = true;
        sloshPeak = sloshDip = 0f;
        settleUntil = Time.time + Mathf.Max(0f, sensorSettleSeconds);
    }

    void ResetWaterState()
    {
        flowing = false;
        refillActive = false;
        lastBurstTime = float.NegativeInfinity;
        lastTouchTime = float.NegativeInfinity;
        ClearPending();
    }

    void StopGameplayAudio()
    {
        if (sfx != null) sfx.StopAll();
        ResetWaterState();
    }

    void ClearPending()
    {
        pendingBurstUnits = 0f;
        pendingFlowUnits = 0f;
        pendingRefill = false;
    }

    static float Ratio(float value, float from, float to)
    {
        return to > from ? Mathf.Clamp01((value - from) / (to - from)) : (value >= from ? 1f : 0f);
    }
}
