using System.Collections;
using System.IO;
using System.Reflection;
using CupRimShimmer;
using UnityEngine;
using UnityEngine.SceneManagement;

// 家と病院のカップの縁で、傾き・成功・中断に応じて反射が変わるか検証する。
public class RimGlintVerifier : MonoBehaviour
{
    public static string LogPath => Path.Combine(Application.dataPath, "..", "Temp", "rim_glint_verify.log");
    static readonly string[] Stages = { "CorridorHomeChoices_Gameplay_Quality", "CorridorHospital_Gameplay" };
    static readonly int GlintA = Shader.PropertyToID("_GlintA");
    static readonly int GlintB = Shader.PropertyToID("_GlintB");
    static readonly int GlintC = Shader.PropertyToID("_GlintC");

    static bool cancelOnly, shotsOnly;

    /// <summary>両ステージで最初の課題だけを撮影する。</summary>
    public static void RunShotsOnly()
    {
        cancelOnly = false;
        shotsOnly = true;
        var go = new GameObject("RimGlintVerifier");
        DontDestroyOnLoad(go);
        go.AddComponent<RimGlintVerifier>();
    }

    /// <summary>両ステージで障害物による中断だけを検証する。</summary>
    public static void RunCancelOnly()
    {
        cancelOnly = true;
        shotsOnly = false;
        var go = new GameObject("RimGlintVerifier");
        DontDestroyOnLoad(go);
        go.AddComponent<RimGlintVerifier>();
    }

    public static void Run()
    {
        cancelOnly = false;
        shotsOnly = false;
        var go = new GameObject("RimGlintVerifier");
        DontDestroyOnLoad(go);
        go.AddComponent<RimGlintVerifier>();
    }

    StreamWriter log;
    int passed, failed, loads;
    string scene;
    GameStateManager state;
    CupDisturbanceSystem disturbance;
    CupCorrectionJudge judge;
    ImuCalibration calibration;
    WaterSystem water;
    CupRimGlint glint;
    MeshRenderer rim;
    Vector3 rimExtents;
    PropertyInfo tiltProperty;
    System.Func<Vector2> injectTilt;
    MaterialPropertyBlock block;
    int successes, fails;

    void Start()
    {
        block = new MaterialPropertyBlock();
        File.WriteAllText(LogPath, "");
        log = new StreamWriter(LogPath, true) { AutoFlush = true };
        tiltProperty = typeof(ImuCalibration).GetProperty("CalibratedTilt");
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
    }

    void Write(string line) => log.WriteLine(line);

    void Check(string name, bool ok, string detail = "")
    {
        if (ok) passed++; else failed++;
        Write((ok ? "PASS " : "FAIL ") + "[" + scene + "] " + name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
    }

    IEnumerator RunAll()
    {
        Write("START " + System.DateTime.Now.ToString("HH:mm:ss"));
        foreach (string stage in Stages)
        {
            scene = stage;
            yield return Load(stage);
            if (!Bind()) continue;
            yield return Begin(true);
            if (cancelOnly) { yield return Cancel(); continue; }
            if (shotsOnly) { yield return StartTiltAndSuccess(); continue; }
            yield return Structure();
            yield return StartTiltAndSuccess();
            yield return HoldBreakAndSuccess();
            yield return Fail();
            yield return Cancel();
            yield return PauseResume();
            yield return GameOverAndRetry();
        }
        Write("SUMMARY passed=" + passed + " failed=" + failed);
        Write("DONE");
        Destroy(gameObject);
    }

    IEnumerator Load(string name)
    {
        int before = loads;
        Time.timeScale = 1f;
        SceneManager.LoadScene(name);
        while (loads == before || SceneManager.GetActiveScene().name != name) yield return null;
        yield return null;
        yield return null;
    }

    bool Bind()
    {
        state = FindObjectOfType<GameStateManager>();
        disturbance = FindObjectOfType<CupDisturbanceSystem>();
        judge = FindObjectOfType<CupCorrectionJudge>();
        calibration = FindObjectOfType<ImuCalibration>();
        water = FindObjectOfType<WaterSystem>();
        bool ok = state && disturbance && judge && calibration && water;
        Check("game systems present", ok);
        if (judge != null)
        {
            judge.OnCorrectionSuccess -= CountSuccess; judge.OnCorrectionSuccess += CountSuccess;
            judge.OnCorrectionFailed -= CountFail; judge.OnCorrectionFailed += CountFail;
        }
        return ok;
    }

    void CountSuccess() { successes++; }
    void CountFail() { fails++; }

    IEnumerator Begin(bool fresh)
    {
        yield return null;
        for (float t = 0f; state.State != GamePlayState.Playing && t < 8f; t += Time.unscaledDeltaTime)
        {
            state.BeginPlaying();
            if (state.State != GamePlayState.Playing) state.BeginAfterCountdown();
            yield return null;
        }
        Check("run started", state.State == GamePlayState.Playing, state.State.ToString());
        var runner = FindObjectOfType<AutoRunner90TurnController>();
        if (runner != null) runner.enabled = false;
        var bridge = FindObjectOfType<HospitalGameBridge>();
        if (bridge != null) bridge.enabled = false;  // ドアや台車の処理によって、検証用の課題が中断されるのを防ぐ。
        disturbance.SetIntervals(999f, 999f, 999f);
        calibration.enabled = false;
        injectTilt = () => disturbance.IsActive ? -judge.GameTilt : Vector2.zero;
        for (float w = 0f; disturbance.IsActive && w < 10f; w += Time.unscaledDeltaTime) yield return null;
        yield return Real(0.9f);  // 前の成功演出が消えるまで待つ。
        injectTilt = () => Vector2.zero;
        glint = FindObjectOfType<CupRimGlint>();
        Transform reflection = glint != null ? glint.transform.Find("Cup Rim Reflection") : null;
        rim = reflection != null ? reflection.GetComponent<MeshRenderer>() : null;
        rimExtents = reflection != null ? reflection.GetComponent<MeshFilter>().sharedMesh.bounds.extents : Vector3.zero;
    }

    IEnumerator Structure()
    {
        CupRimGlint[] all = FindObjectsOfType<CupRimGlint>(true);
        string path = glint != null ? glint.transform.parent.name + "/" + glint.name : "-";
        Check("one CupRimGlint, on CupCaper_GripPivot/Glass", all.Length == 1 && path == "CupCaper_GripPivot/Glass", all.Length + " at " + path);
        int reflections = 0;
        foreach (Transform t in FindObjectsOfType<Transform>(true)) if (t.name == "Cup Rim Reflection") reflections++;
        Check("one Cup Rim Reflection in the scene", reflections == 1 && rim != null, reflections.ToString());
        bool everOn = false;
        for (float t = 0f; t < 1f; t += Time.deltaTime) { everOn |= rim != null && rim.enabled; yield return null; }
        Check("rim renderer off during normal play", !everOn && !disturbance.IsActive);
        var glass = glint != null ? glint.GetComponent<MeshRenderer>() : null;
        Check("glass still drawn by its own material", glass != null && glass.enabled && glass.sharedMaterial != null, glass != null && glass.sharedMaterial ? glass.sharedMaterial.shader.name : "-");
    }

    // 左右に傾けたときの反射と、成功直前に光が集まる様子を確かめる。
    IEnumerator StartTiltAndSuccess()
    {
        int s0 = successes;
        yield return Trigger();
        float firstSweep = float.NaN, lastSweep = float.NaN, sweepPeak = 0f;
        float t0 = Time.time;
        injectTilt = () => -judge.GameTilt + new Vector2(0f, 10f);
        while (Time.time - t0 < 0.85f)
        {
            yield return null;
            Vector4 c = Prop(GlintC);
            if (c.z > 0.02f) { if (float.IsNaN(firstSweep)) firstSweep = c.x; lastSweep = c.x; }
            sweepPeak = Mathf.Max(sweepPeak, c.z);
        }
        float travel = float.IsNaN(firstSweep) ? 0f : Mathf.DeltaAngle(firstSweep * 360f, lastSweep * 360f);
        Check("start: one sweep across the lip", sweepPeak > 0.5f && travel > 60f, "peak " + sweepPeak.ToString("0.00") + ", travel " + travel.ToString("0") + "°");
        yield return Shot("start_sweep");

        yield return Real(0.3f);
        Check("tilt one way: reflection sits on the low side of the lip", LowSide(Prop(GlintA).x), Describe());
        yield return Shot("tilt_side1");
        injectTilt = () => -judge.GameTilt + new Vector2(0f, -10f);
        yield return Real(0.6f);
        Check("tilt the other way: reflection moves to the new low side", LowSide(Prop(GlintA).x), Describe());
        yield return Shot("tilt_side2");

        injectTilt = () => -judge.GameTilt;
        float early = -1f, late = -1f, earlyHold = 0f, lateHold = 0f;
        while (disturbance.IsActive && successes == s0)
        {
            yield return null;
            float hold = judge.HoldProgress;
            Vector4 a = Prop(GlintA), b = Prop(GlintB);
            float gap = Mathf.Abs(Mathf.DeltaAngle(a.x * 360f, b.x * 360f));
            if (early < 0f && hold > 0.25f && b.z > 0.3f) { early = gap; earlyHold = hold; yield return Shot("hold_early"); }
            if (late < 0f && hold > 0.85f) { late = gap; lateHold = hold; yield return Shot("hold_late"); }
        }
        Check("level: two reflections gather as the hold grows", early > 0f && late >= 0f && late < early,
            "gap " + early.ToString("0") + "° at hold " + earlyHold.ToString("0.00") + " -> " + late.ToString("0") + "° at " + lateHold.ToString("0.00"));
        yield return SuccessFlash(s0);
    }

    IEnumerator SuccessFlash(int s0)
    {
        float at = Time.time;
        Check("success event fired", successes > s0);
        yield return null;
        Check("success: end event came right after (challenge closed)", !disturbance.IsActive);
        float lastOn = at;
        bool sweep = false;
        while (Time.time - at < 1.3f)
        {
            if (rim.enabled) { lastOn = Time.time; sweep |= Prop(GlintC).z > 0.3f; }
            yield return null;
        }
        float length = lastOn - at;
        Check("success: one more sweep, then gone after ~0.78 s", sweep && length > 0.68f && length < 0.86f && !rim.enabled, "visible " + length.ToString("0.00") + " s, sweep " + sweep);
        injectTilt = () => Vector2.zero;
    }

    // 水平を崩してから戻し、反射が再び集まるか確かめる。
    IEnumerator HoldBreakAndSuccess()
    {
        int s0 = successes;
        yield return Trigger();
        yield return Real(0.9f);
        injectTilt = () => -judge.GameTilt;
        for (float t = 0f; judge.HoldProgress < 0.55f && t < 3f; t += Time.deltaTime) yield return null;
        float pairGain = Prop(GlintB).z;
        injectTilt = () => -judge.GameTilt + new Vector2(0f, 12f);
        yield return Real(0.45f);
        float brokenGain = Prop(GlintB).z;
        Check("losing level: second reflection fades, one remains on the low side",
            judge.HoldProgress == 0f && pairGain > 0.3f && brokenGain < 0.05f && rim.enabled && LowSide(Prop(GlintA).x),
            "B gain " + pairGain.ToString("0.00") + " -> " + brokenGain.ToString("0.00") + ", " + Describe());
        injectTilt = () => -judge.GameTilt;
        for (float t = 0f; disturbance.IsActive && successes == s0 && t < 6f; t += Time.deltaTime) yield return null;
        yield return SuccessFlash(s0);
    }

    // 時間切れでは成功時の発光を出さない。
    IEnumerator Fail()
    {
        int f0 = fails, s0 = successes;
        yield return Trigger();
        injectTilt = () => Vector2.zero;
        for (float t = 0f; fails == f0 && state.State == GamePlayState.Playing && t < 10f; t += Time.deltaTime)
        {
            if (water != null) water.Increase(water.MaxWater);
            yield return null;
        }
        Check("fail event fired", fails > f0, state.State.ToString());
        yield return null;
        bool on = false;
        for (float t = 0f; t < 1f; t += Time.deltaTime) { on |= rim.enabled; yield return null; }
        Check("fail: off at once, no success flash", !on && successes == s0);
        if (water != null) water.Increase(water.MaxWater);
    }

    IEnumerator Cancel()
    {
        int s0 = successes;
        yield return Trigger();
        // 中断前に成功しないよう、カップは傾けたままにする。
        injectTilt = () => -judge.GameTilt + new Vector2(0f, 10f);
        yield return Real(1.2f);
        bool onBefore = rim.enabled;
        // 障害物による中断を、課題の強制終了で再現する。
        disturbance.SetIntervals(999f, 999f, 999f);
        disturbance.EndCurrent();
        yield return null;
        yield return null;
        bool on = false;
        for (float t = 0f; t < 1f; t += Time.deltaTime) { on |= rim.enabled; yield return null; }
        Check("cancelled by obstacle: off at once, no success flash", onBefore && !disturbance.IsActive && !on && successes == s0, "visible before " + onBefore + ", successes " + (successes - s0));
    }

    IEnumerator PauseResume()
    {
        int s0 = successes;
        yield return Trigger();
        injectTilt = () => -judge.GameTilt + new Vector2(0f, 10f);
        yield return Real(1.0f);
        Vector4 before = Prop(GlintA);
        state.TogglePause();
        yield return Real(0.6f);
        Vector4 during = Prop(GlintA);
        Check("pause: light frozen in place", state.State == GamePlayState.Paused && rim.enabled && before == during, Describe());
        state.TogglePause();
        injectTilt = () => -judge.GameTilt;
        for (float t = 0f; disturbance.IsActive && successes == s0 && t < 6f; t += Time.deltaTime) yield return null;
        Check("resume: challenge completes after pause", successes > s0, state.State.ToString());
        yield return Real(1.0f);
        Check("after it: renderer off, still one reflection", !rim.enabled && CountReflections() == 1);
    }

    IEnumerator GameOverAndRetry()
    {
        yield return Trigger();
        injectTilt = () => -judge.GameTilt + new Vector2(0f, 10f);
        yield return Real(1.0f);
        water.Decrease(water.CurrentWater + 1f, 0f);
        yield return null;
        yield return null;
        Check("game over: light off", state.State == GamePlayState.GameOver && !rim.enabled, state.State.ToString());
        injectTilt = null;
        int before = loads;
        state.RestartScene();
        while (loads == before) yield return null;
        yield return null;
        yield return null;
        if (!Bind()) yield break;
        yield return Begin(false);
        Check("retry: one glint, one reflection, renderer off", FindObjectsOfType<CupRimGlint>(true).Length == 1 && CountReflections() == 1 && rim != null && !rim.enabled);
        int s0 = successes;
        yield return Trigger();
        float peak = 0f;
        for (float t = 0f; t < 0.85f; t += Time.deltaTime) { peak = Mathf.Max(peak, Prop(GlintC).z); yield return null; }
        Check("retry: next challenge starts with a fresh sweep", peak > 0.5f, "peak " + peak.ToString("0.00"));
        injectTilt = () => -judge.GameTilt;
        for (float t = 0f; disturbance.IsActive && successes == s0 && t < 6f; t += Time.deltaTime) yield return null;
        yield return SuccessFlash(s0);
    }

    IEnumerator Trigger()
    {
        if (water != null) water.Increase(water.MaxWater);
        disturbance.ForceTrigger();
        for (float t = 0f; !disturbance.IsActive && t < 2f; t += Time.deltaTime) yield return null;
        Check("challenge started (ForceTrigger)", disturbance.IsActive);
    }

    Vector4 Prop(int id)
    {
        if (rim == null) return Vector4.zero;
        rim.GetPropertyBlock(block);
        return block.GetVector(id);
    }

    // 指定した円周位置が対向点より低いかをワールド座標で調べる。
    bool LowSide(float angle)
    {
        float y = LipPoint(angle).y, opposite = LipPoint(angle + 0.5f).y;
        return y < opposite - 1e-5f;
    }

    Vector3 LipPoint(float angle)
    {
        float a = angle * Mathf.PI * 2f;
        return rim.transform.TransformPoint(new Vector3(rimExtents.x * Mathf.Cos(a), 0f, rimExtents.z * Mathf.Sin(a)));
    }

    string Describe()
    {
        Vector4 a = Prop(GlintA);
        float y = LipPoint(a.x).y, opposite = LipPoint(a.x + 0.5f).y;
        return "A angle " + a.x.ToString("0.00") + " gain " + a.z.ToString("0.00") + ", lip dy " + ((y - opposite) * 1000f).ToString("0.0") + " mm";
    }

    static int CountReflections()
    {
        int n = 0;
        foreach (Transform t in FindObjectsOfType<Transform>(true)) if (t.name == "Cup Rim Reflection") n++;
        return n;
    }

    IEnumerator Shot(string name)
    {
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(Application.dataPath, "..", "Temp", "rim_" + (scene.Contains("Hospital") ? "hospital" : "house") + "_" + name + ".png"));
    }

    static IEnumerator Real(float seconds)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < end) yield return null;
    }
}
