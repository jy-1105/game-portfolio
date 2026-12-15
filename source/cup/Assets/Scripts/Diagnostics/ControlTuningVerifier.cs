using System.Collections;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

// 模擬入力で水平維持の猶予、デッドゾーン、課題の傾き幅を検証する。
public class ControlTuningVerifier : MonoBehaviour
{
    public static string LogPath => Path.Combine(Application.dataPath, "..", "Temp", "control_tuning_verify.log");
    const string Scene = "CorridorHomeChoices_Gameplay_Quality";

    public static void Run()
    {
        var go = new GameObject("ControlTuningVerifier");
        DontDestroyOnLoad(go);
        go.AddComponent<ControlTuningVerifier>();
    }

    StreamWriter log;
    int passed, failed, loads, successes, fails;
    GameStateManager state;
    CupDisturbanceSystem disturbance;
    CupCorrectionJudge judge;
    ImuCalibration calibration;
    WaterSystem water;
    HapticFeedbackController haptics;
    PropertyInfo tiltProperty;
    FieldInfo graceField;
    System.Func<Vector2> injectTilt;

    void Start()
    {
        File.WriteAllText(LogPath, "");
        log = new StreamWriter(LogPath, true) { AutoFlush = true };
        tiltProperty = typeof(ImuCalibration).GetProperty("CalibratedTilt");
        graceField = typeof(CupCorrectionJudge).GetField("holdBreakGrace", BindingFlags.NonPublic | BindingFlags.Instance);
        SceneManager.sceneLoaded += OnLoaded;
        StartCoroutine(RunAll());
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnLoaded;
        log?.Dispose();
    }

    void OnLoaded(Scene loaded, LoadSceneMode mode)
    {
        loads++;
        foreach (GameObject root in loaded.GetRootGameObjects())
        {
            foreach (ImuCalibration c in root.GetComponentsInChildren<ImuCalibration>(true)) c.SetProviderSource(null);
            foreach (AtomUdpBridge b in root.GetComponentsInChildren<AtomUdpBridge>(true)) b.enabled = false;
        }
    }

    void Update()
    {
        if (injectTilt != null && calibration != null) tiltProperty.SetValue(calibration, injectTilt());
        if (water != null && state != null && state.State == GamePlayState.Playing) water.Increase(water.MaxWater);
    }

    void Write(string line) => log.WriteLine(line);

    void Check(string name, bool ok, string detail = "")
    {
        if (ok) passed++; else failed++;
        Write((ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
    }

    IEnumerator RunAll()
    {
        Write("START " + System.DateTime.Now.ToString("HH:mm:ss"));
        DeadZone();

        int before = loads;
        SceneManager.LoadScene(Scene);
        while (loads == before || SceneManager.GetActiveScene().name != Scene) yield return null;
        yield return null;
        yield return null;
        state = FindObjectOfType<GameStateManager>();
        disturbance = FindObjectOfType<CupDisturbanceSystem>();
        judge = FindObjectOfType<CupCorrectionJudge>();
        calibration = FindObjectOfType<ImuCalibration>();
        water = FindObjectOfType<WaterSystem>();
        haptics = FindObjectOfType<HapticFeedbackController>();
        judge.OnCorrectionSuccess += () => successes++;
        judge.OnCorrectionFailed += () => fails++;
        for (float t = 0f; state.State != GamePlayState.Playing && t < 8f; t += Time.unscaledDeltaTime)
        {
            state.BeginPlaying();
            if (state.State != GamePlayState.Playing) state.BeginAfterCountdown();
            yield return null;
        }
        Check("run started", state.State == GamePlayState.Playing, state.State.ToString());
        var runner = FindObjectOfType<AutoRunner90TurnController>();
        if (runner != null) runner.enabled = false;
        calibration.enabled = false;
        disturbance.SetIntervals(999f, 999f, 999f);
        injectTilt = () => disturbance.IsActive ? -judge.GameTilt : Vector2.zero;
        for (float w = 0f; disturbance.IsActive && w < 10f; w += Time.deltaTime) yield return null;
        yield return Real(0.5f);

        yield return Range();
        float threshold = judge.Balance.strongTiltThreshold;
        float hold = judge.Balance.successHoldTime;
        Write("INFO spill angle " + threshold + " deg, hold " + hold + " s, grace " + graceField.GetValue(judge));

        // 短い震えとして、0.5秒ごとに0.08秒だけ閾値を超える。
        System.Func<float, Vector2> spikes = t => (t % 0.5f) > 0.42f ? new Vector2(0f, threshold + 4f) : new Vector2(0f, 2f);
        float with = -1f;
        yield return Hold("grace on: level hold with short spikes", spikes, r => with = r);
        Check("B: short spikes no longer restart the hold (success)", with > 0f && with < hold + 1.0f, with > 0f ? "success after " + with.ToString("0.00") + " s of holding" : "no success in 6 s");

        float graceWas = (float)graceField.GetValue(judge);
        graceField.SetValue(judge, 0f);
        float without = -1f;
        yield return Hold("grace off (old rule): same input", spikes, r => without = r);
        graceField.SetValue(judge, graceWas);
        Check("B: old rule on the same input never succeeds (comparison)", without < 0f, without > 0f ? "succeeded after " + without.ToString("0.00") + " s" : "failed / timed out");

        // 水平を長く外れた場合は、安定時間を数え直す。
        System.Func<float, Vector2> realBreak = t => t > 1.2f && t < 1.6f ? new Vector2(0f, threshold + 6f) : new Vector2(0f, 2f);
        float broken = -1f;
        yield return Hold("grace on: 0.4 s real loss of level at 1.2 s", realBreak, r => broken = r);
        Check("B: a real loss of level (> grace) still restarts the hold", broken > 1.6f + hold - 0.1f, broken > 0f ? "success at " + broken.ToString("0.00") + " s (expected >= " + (1.6f + hold).ToString("0.0") + ")" : "no success");

        Write("SUMMARY passed=" + passed + " failed=" + failed);
        Write("DONE");
        Destroy(gameObject);
    }

    // 模擬入力の開始から成功までの時間を測る。失敗またはタイムアウトなら −1 を返す。
    IEnumerator Hold(string label, System.Func<float, Vector2> offset, System.Action<float> result)
    {
        int s0 = successes, f0 = fails;
        disturbance.ForceTrigger();
        for (float t = 0f; !disturbance.IsActive && t < 2f; t += Time.deltaTime) yield return null;
        yield return null;
        float start = Time.time;
        injectTilt = () => -judge.GameTilt + offset(Time.time - start);
        while (successes == s0 && fails == f0 && Time.time - start < 7f) yield return null;
        float elapsed = Time.time - start;
        injectTilt = () => disturbance.IsActive ? -judge.GameTilt : Vector2.zero;
        Write("INFO " + label + ": " + (successes > s0 ? "success" : fails > f0 ? "fail" : "none") + " after " + elapsed.ToString("0.00") + " s");
        result(successes > s0 ? elapsed : -1f);
        yield return Real(0.5f);
    }

    IEnumerator Range()
    {
        float lo = float.MaxValue, hi = 0f, levelSum = 0f;
        int n = 0;
        for (int i = 0; i < 40; i++)
        {
            disturbance.ForceTrigger();
            for (float t = 0f; !disturbance.IsActive && t < 2f; t += Time.deltaTime) yield return null;
            for (float t = 0f; t < 0.2f; t += Time.deltaTime) yield return null;
            float m = disturbance.DisturbanceTilt.magnitude;
            lo = Mathf.Min(lo, m); hi = Mathf.Max(hi, m);
            levelSum += haptics != null ? haptics.GameShakeLevel : 0f;
            n++;
            disturbance.EndCurrent();
            yield return null;
        }
        Check("D: challenge tilts stay within 15-30 deg", lo >= 14.9f && hi <= 30.1f, n + " challenges, " + lo.ToString("0.0") + "-" + hi.ToString("0.0") + " deg");
        float avg = levelSum / Mathf.Max(1, n);
        float old = 35f / 60f;  // 比較の基準として、傾き35度を基準角60度で正規化する。
        Check("D: challenge tremor strength close to the old feel", Mathf.Abs(avg - old) < 0.1f, "mean level " + avg.ToString("0.00") + " vs old " + old.ToString("0.00"));
    }

    void DeadZone()
    {
        float dz = 1.5f, maxJump = 0f, last = 0f;
        bool monotone = true;
        for (float x = 0f; x <= 5f; x += 0.01f)
        {
            float y = ImuCalibration.SoftDeadZone(new Vector2(0f, x), dz).y;
            if (x > 0f) { maxJump = Mathf.Max(maxJump, y - last); monotone &= y >= last - 1e-5f; }
            last = y;
        }
        Check("C: soft dead zone has no step (max change per 0.01 deg <= 0.016)", maxJump <= 0.016f && monotone, "max step " + maxJump.ToString("0.0000"));
        Check("C: 0 at rest, identity from 2x dead zone",
            ImuCalibration.SoftDeadZone(Vector2.zero, dz) == Vector2.zero && ImuCalibration.SoftDeadZone(new Vector2(3f, 0f), dz) == new Vector2(3f, 0f));
        Vector2 diag = ImuCalibration.SoftDeadZone(new Vector2(1f, 1f), dz);
        Check("C: diagonal keeps its direction", Mathf.Abs(diag.x - diag.y) < 1e-5f && diag.x > 0f, diag.ToString("0.000"));
        Vector2 small = ImuCalibration.SoftDeadZone(new Vector2(0f, 0.5f), dz);
        Check("C: tiny tilt (0.5 deg) mostly suppressed (< 0.2)", small.y < 0.2f, small.y.ToString("0.000"));
    }

    static IEnumerator Real(float seconds)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < end) yield return null;
    }
}
