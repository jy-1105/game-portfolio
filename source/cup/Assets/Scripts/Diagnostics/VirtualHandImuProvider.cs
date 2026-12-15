#if UNITY_EDITOR
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;

/// <summary>
/// 実機と同じ入力経路に模擬の傾きを送り、難易度を検証する。
/// 反応の遅れや手ぶれを変え、カップを立て直す操作の違いを再現する。
/// </summary>
[DefaultExecutionOrder(-500)]
public sealed class VirtualHandImuProvider : MonoBehaviour, IImuInputProvider
{
    [System.Serializable]
    public struct Profile
    {
        public string name;
        public float delay;      // 傾きに気づくまでの秒数
        public float response;   // 手の傾きが目標に近づく時定数（秒）
        public float gain;       // 外力による傾きを打ち消す割合（1 で全量）
        public float drift;      // ゆっくりしたずれの大きさ（度、画面の角度）
        public float tremor;     // 細かい震えの大きさ（度、画面の角度）

        public Profile(string name, float delay, float response, float gain, float drift, float tremor)
        {
            this.name = name; this.delay = delay; this.response = response; this.gain = gain; this.drift = drift; this.tremor = tremor;
        }
    }

    public static readonly Profile Skilled = new Profile("skilled", 0.35f, 0.25f, 0.95f, 1.5f, 1.0f);
    public static readonly Profile Average = new Profile("average", 0.60f, 0.40f, 0.85f, 3.0f, 2.5f);
    public static readonly Profile Struggling = new Profile("struggling", 0.90f, 0.60f, 0.72f, 4.5f, 4.0f);
    /// <summary>課題中のデバイスの振動を模すために加える揺れ幅（画面上の角度、度）。</summary>
    public static float challengeTremor = 1.5f;

    public static Profile ByName(string name)
    {
        switch (name)
        {
            case "skilled": return Skilled;
            case "struggling": return Struggling;
            default: return Average;
        }
    }

    public Profile profile = Average;
    public CupCorrectionJudge judge;
    public ImuCalibration calibration;

    public bool IsConnected => true;
    public float RawRollDeg { get; private set; }
    public float RawPitchDeg { get; private set; }
    public float GyroMagnitude { get; private set; }

    readonly Queue<KeyValuePair<float, Vector2>> seen = new Queue<KeyValuePair<float, Vector2>>();
    Vector2 hand;
    Vector2 observed;
    float seedX, seedY, clock;
    float pitchScale = 1.5f, rollScale = 1.5f;

    static Profile armedProfile;
    static int armedSeed;
    static bool armed;

    /// <summary>持ち方調整で実機入力を待たずに済むよう、次のシーンの Start より前に模擬入力を接続する。</summary>
    public static void ArmForNextScene(Profile profile, int seed)
    {
        armedProfile = profile;
        armedSeed = seed;
        if (!armed) UnityEngine.SceneManagement.SceneManager.sceneLoaded += AttachArmed;
        armed = true;
    }

    static void AttachArmed(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= AttachArmed;
        armed = false;
        Attach(armedProfile, armedSeed);
    }

    public static VirtualHandImuProvider Attach(Profile profile, int seed)
    {
        var judge = FindObjectOfType<CupCorrectionJudge>();
        var calibration = FindObjectOfType<ImuCalibration>();
        if (judge == null || calibration == null) return null;
        var hand = calibration.gameObject.AddComponent<VirtualHandImuProvider>();
        hand.profile = profile;
        hand.judge = judge;
        hand.calibration = calibration;
        var random = new System.Random(seed);
        hand.seedX = (float)random.NextDouble() * 100f;
        hand.seedY = (float)random.NextDouble() * 100f + 200f;
        foreach (AtomUdpBridge bridge in FindObjectsOfType<AtomUdpBridge>()) bridge.enabled = false;
        calibration.SetProviderSource(hand);
        hand.ReadScales();
        calibration.TryApplyZero(0f, 0f);
        return hand;
    }

    // 画面上の傾きをセンサーの角度に戻すため、各軸の感度・倍率・符号を読み取る。
    void ReadScales()
    {
        const BindingFlags f = BindingFlags.Instance | BindingFlags.NonPublic;
        System.Type t = typeof(ImuCalibration);
        float gain = (float)t.GetField("tiltGain", f).GetValue(calibration);
        float ps = (float)t.GetField("pitchSensitivity", f).GetValue(calibration);
        float rs = (float)t.GetField("rollSensitivity", f).GetValue(calibration);
        bool ip = (bool)t.GetField("invertPitch", f).GetValue(calibration);
        bool ir = (bool)t.GetField("invertRoll", f).GetValue(calibration);
        pitchScale = ps * gain * (ip ? -1f : 1f);
        rollScale = rs * gain * (ir ? -1f : 1f);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f || judge == null) return;
        clock += dt;

        seen.Enqueue(new KeyValuePair<float, Vector2>(clock, judge.GameTilt));
        while (seen.Count > 0 && seen.Peek().Key <= clock - profile.delay) observed = seen.Dequeue().Value;

        // 緩やかな姿勢のずれはノイズで、細かい手ぶれは複数の正弦波で表す。
        Vector2 drift = new Vector2(Mathf.PerlinNoise(seedX, clock * 0.35f) - 0.5f, Mathf.PerlinNoise(seedY, clock * 0.35f) - 0.5f) * (2f * profile.drift);
        Vector2 tremor = new Vector2(Mathf.Sin(clock * 2f * Mathf.PI * 6.3f + seedX) + 0.5f * Mathf.Sin(clock * 2f * Mathf.PI * 8.9f),
                                     Mathf.Sin(clock * 2f * Mathf.PI * 7.1f + seedY) + 0.5f * Mathf.Sin(clock * 2f * Mathf.PI * 5.7f)) *
                         ((profile.tremor + (judge.Disturbance != null && judge.Disturbance.IsActive ? challengeTremor : 0f)) / 1.5f);
        Vector2 target = -observed * profile.gain + drift;
        float alpha = profile.response > 0f ? 1f - Mathf.Exp(-dt / profile.response) : 1f;
        Vector2 previous = hand;
        hand = Vector2.Lerp(hand, target, alpha);
        Vector2 output = hand + tremor;

        RawPitchDeg = output.x / pitchScale;
        RawRollDeg = output.y / rollScale;
        GyroMagnitude = ((hand - previous) / dt).magnitude / Mathf.Max(0.01f, Mathf.Abs(pitchScale));
    }
}

/// <summary>傾き・旋回・衝突ごとの水の減少量と補給量を、試行ごとに記録する。</summary>
public sealed class PlaytestRecorder
{
    public static string LogPath => Path.Combine(Application.dataPath, "..", "Temp", "difficulty_playtest.log");

    readonly WaterSystem water;
    readonly CupCorrectionJudge judge;
    public float flow, burst, added;
    public int turns, bursts;

    public PlaytestRecorder(WaterSystem water, CupCorrectionJudge judge)
    {
        this.water = water;
        this.judge = judge;
        water.OnWaterLost += (amount, continuous) => { if (continuous) flow += amount; else { burst += amount; bursts++; } };
        water.OnWaterAdded += amount => added += amount;
        water.OnPlayerTurn += () => turns++;
    }

    public string Report(string stage, string profile, int seed, GameStateManager state)
    {
        var presenter = Object.FindObjectOfType<GameResultPresenter>(true);
        float max = water.MaxWater;
        float turnLoss = turns * water.balance.turnCost;
        float failLoss = judge.FailCount * water.balance.failPenalty;
        float hazard = Mathf.Max(0f, burst - turnLoss - failLoss);
        string P(float units) => (units / max * 100f).ToString("0.0", CultureInfo.InvariantCulture);
        string line = "RUN stage=" + stage + " profile=" + profile + " seed=" + seed +
                      " state=" + state.State +
                      " remain=" + (water.WaterRatio * 100f).ToString("0.0", CultureInfo.InvariantCulture) +
                      " time=" + state.PlayTimeSeconds.ToString("0", CultureInfo.InvariantCulture) +
                      " ok=" + judge.SuccessCount + " fail=" + judge.FailCount +
                      " turns=" + turns +
                      " | lost% turn=" + P(turnLoss) + " failPen=" + P(failLoss) + " tiltFlow=" + P(flow) + " hazard=" + P(hazard) +
                      " refill+" + P(added) +
                      (presenter != null && presenter.ResultCommitted
                          ? " | base=" + presenter.CommittedResult.baseRank + " rank=" + presenter.CommittedResult.rank + " spilled%=" + presenter.CommittedResult.spilledPercent.ToString("0", CultureInfo.InvariantCulture)
                          : " | no result");
        File.AppendAllText(LogPath, line + "\n");
        return line;
    }
}
#endif
