using System.Collections;
using System.IO;
using System.Reflection;
using CupRefillDispenser;
using UnityEngine;
using UnityEngine.SceneManagement;

// 自宅ステージの休憩室で、残量別の自動補給と、ポーズ・再挑戦時の挙動を検証する。
public class HomeRefillVerifier : MonoBehaviour
{
    public static string LogPath => Path.Combine(Application.dataPath, "..", "Temp", "home_refill_verify.log");
    static string scene = "CorridorHomeChoices_Gameplay_Quality";
    static string sides = "RRR";
    static string[] scenarios = { "low", "full", "nearfull", "pause", "gameover" };

    public static void Run() =>
        RunScenarios("CorridorHomeChoices_Gameplay_Quality", "low", "full", "nearfull", "pause", "gameover");

    public static void RunQuick() => RunScenarios("CorridorHomeChoices_Gameplay_Quality", "low");
    public static void RunBasic() => RunScenarios("CorridorHomeChoices_Gameplay", "low");

    static void RunScenarios(string sceneName, params string[] selectedScenarios)
    {
        scene = sceneName;
        sides = "RRR";
        scenarios = selectedScenarios;
        Spawn();
    }

    static void Spawn()
    {
        var go = new GameObject("HomeRefillVerifier");
        DontDestroyOnLoad(go);
        go.AddComponent<HomeRefillVerifier>();
    }

    StreamWriter log;
    int passed, failed, loads;
    GameStateManager state;
    AutoRunner90TurnController runner;
    ChoiceRouteAssist assist;
    WaterSystem water;
    CorridorChoicesGameBridge bridge;
    HomeAutoRefill auto;
    HomeRefillGlassMarker marker;
    Transform player;
    FieldInfo heldField, promptField, lastFillField;
    string label;

    void Awake()
    {
        heldField = typeof(AutoRunner90TurnController).GetField("isHeld", BindingFlags.NonPublic | BindingFlags.Instance);
        promptField = typeof(CorridorChoicesGameBridge).GetField("promptVisible", BindingFlags.NonPublic | BindingFlags.Instance);
        lastFillField = typeof(RefillGlassMarker).GetField("lastFill", BindingFlags.NonPublic | BindingFlags.Instance);
    }

    void OnEnable()
    {
        File.WriteAllText(LogPath, "");
        log = new StreamWriter(LogPath, true) { AutoFlush = true };
        SceneManager.sceneLoaded += OnLoaded;
        StartCoroutine(RunAll());
    }

    void OnDisable()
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

    void Write(string line) => log.WriteLine(line);

    void Check(string name, bool ok, string detail = "")
    {
        if (ok) passed++; else failed++;
        Write((ok ? "PASS " : "FAIL ") + "[" + label + "] " + name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
    }

    IEnumerator RunAll()
    {
        Write("START " + System.DateTime.Now.ToString("HH:mm:ss") + " " + scene);
        foreach (string s in scenarios)
        {
            label = scene.Replace("CorridorHomeChoices_", "") + "/" + s;
            yield return Load();
            if (!Bind()) continue;
            yield return Begin();
            yield return Scenario(s);
        }
        Write("SUMMARY passed=" + passed + " failed=" + failed);
        Write("DONE");
        Destroy(gameObject);
    }

    IEnumerator Load()
    {
        int before = loads;
        Time.timeScale = 1f;
        if (SceneUtility.GetBuildIndexByScenePath("Assets/Scenes/" + scene + ".unity") >= 0) SceneManager.LoadScene(scene);
        else
        {
#if UNITY_EDITOR
            // ビルド対象外の検証シーンはエディターから直接開く。
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/" + scene + ".unity", new LoadSceneParameters(LoadSceneMode.Single));
            Write("INFO " + scene + " is not in the build settings; loaded from its file");
#endif
        }
        for (float t = 0f; (loads == before || SceneManager.GetActiveScene().name != scene) && t < 20f; t += Time.unscaledDeltaTime) yield return null;
        yield return null;
        yield return null;
    }

    bool Bind()
    {
        state = FindObjectOfType<GameStateManager>();
        runner = FindObjectOfType<AutoRunner90TurnController>();
        assist = FindObjectOfType<ChoiceRouteAssist>();
        water = FindObjectOfType<WaterSystem>();
        bridge = FindObjectOfType<CorridorChoicesGameBridge>();
        auto = FindObjectOfType<HomeAutoRefill>();
        marker = FindObjectOfType<HomeRefillGlassMarker>();
        player = runner != null ? runner.transform : null;
        bool ok = state && runner && assist && water && bridge && auto && marker;
        Check("systems present (1 HomeAutoRefill, 1 HomeRefillGlassMarker)", ok && FindObjectsOfType<HomeAutoRefill>().Length == 1 && FindObjectsOfType<HomeRefillGlassMarker>().Length == 1,
            "marker at " + (marker ? marker.name : "-"));
        return ok;
    }

    IEnumerator Begin()
    {
        for (float t = 0f; state.State != GamePlayState.Playing && t < 8f; t += Time.unscaledDeltaTime)
        {
            state.BeginPlaying();
            if (state.State != GamePlayState.Playing) state.BeginAfterCountdown();
            yield return null;
        }
        Check("run started", state.State == GamePlayState.Playing, state.State.ToString());
        var disturbance = FindObjectOfType<CupDisturbanceSystem>();
        if (disturbance != null) { disturbance.SetIntervals(999f, 999f, 999f); disturbance.EndCurrent(); }
    }

    bool Held => (bool)heldField.GetValue(runner);
    bool Shown
    {
        get
        {
            const string previewName = "Refill preview";
            Transform preview = marker.transform.Find(previewName);
            if (preview != null) return preview.gameObject.activeInHierarchy;

            foreach (Transform child in marker.GetComponentsInChildren<Transform>(true))
                if (child.name == previewName) return child.gameObject.activeInHierarchy;
            return false;
        }
    }
    float MarkerFill => (float)lastFillField.GetValue(marker);

    IEnumerator Scenario(string kind)
    {
        yield return DriveUntil(() => Local(player.position).y > 33.6f, 2, true);
        float ratio = kind == "full" ? 1f : kind == "nearfull" ? 0.95f : 0.4f;
        water.Decrease(Mathf.Max(0f, water.CurrentWater - water.MaxWater * ratio), 0f);
        if (kind == "full") water.Increase(water.MaxWater);
        int refills0 = bridge.RefillCount;
        float water0 = water.CurrentWater;
        Write("INFO water set to " + water.WaterRatio.ToString("0.00") + " (" + water.CurrentWater.ToString("0.0") + "/" + water.MaxWater + "), refills " + refills0 + "/" + bridge.maxRefills);

        float firstShown = -1f, fillMin = 1f, fillMax = 0f, heldAt = -1f, serveStart = -1f, serveEnd = -1f, releasedAt = -1f;
        float serveStartFill = -1f, lastDisplay = -1f, facingDot = -2f, waterAtCommit = -1f, waterAtServe = -1f;
        bool promptEver = false, decreased = false, pausedFrozen = true, shotFar = false, shotNear = false;
        bool pausedDone = false, gameOverDone = false, soundHeard = false;
        float start = Time.time;
        while (Time.time - start < 40f)
        {
            yield return null;
            if (state.State == GamePlayState.GameOver) break;
            Vector2 here = Local(player.position);
            // 方向転換による消費が影響しないよう、補給判定まで試験用の水量を保つ。
            if (serveStart < 0f && !Held)
            {
                float want = water.MaxWater * ratio;
                if (water.CurrentWater > want + 0.01f) water.Decrease(water.CurrentWater - want, 0f);
                else if (water.CurrentWater < want - 0.01f) water.Increase(want - water.CurrentWater);
            }
            promptEver |= (bool)promptField.GetValue(bridge);
            if (Shown)
            {
                if (firstShown < 0f) firstShown = Time.time;
                if (!auto.IsServing && serveStart < 0f) { fillMin = Mathf.Min(fillMin, MarkerFill); fillMax = Mathf.Max(fillMax, MarkerFill); }
                if (!shotFar && kind == "low") { shotFar = true; yield return Shot("approach"); }
            }
            if (Held && heldAt < 0f) { heldAt = Time.time; water0 = water.CurrentWater; }
            if (auto.IsServing)
            {
                if (serveStart < 0f) { serveStart = Time.time; serveStartFill = auto.DisplayFill; water0 = waterAtServe = water.CurrentWater; }
                if (lastDisplay >= 0f && auto.DisplayFill < lastDisplay - 1e-4f) decreased = true;
                lastDisplay = auto.DisplayFill;
                var serveAudio = auto.GetComponent<AudioSource>();
                if (serveAudio != null && serveAudio.isPlaying && Time.time - serveStart < 0.3f) soundHeard = true;
                Vector3 toDispenser = marker.transform.position - player.position; toDispenser.y = 0f;
                facingDot = Vector3.Dot(player.forward, toDispenser.normalized);
                if (!shotNear && kind == "low" && Time.time - serveStart > 0.6f) { shotNear = true; yield return Shot("serving"); }
                if (kind == "pause" && !pausedDone && Time.time - serveStart > 0.8f)
                {
                    pausedDone = true;
                    float before = auto.DisplayFill;
                    state.TogglePause();
                    yield return Real(1.0f);
                    pausedFrozen = Mathf.Abs(auto.DisplayFill - before) < 1e-4f && bridge.RefillCount == refills0;
                    Check("pause while serving: fill frozen, nothing committed", pausedFrozen, "display " + before.ToString("0.000") + " -> " + auto.DisplayFill.ToString("0.000"));
                    state.TogglePause();
                }
                if (kind == "gameover" && !gameOverDone && Time.time - serveStart > 0.8f)
                {
                    gameOverDone = true;
                    water.Decrease(water.CurrentWater + 1f, 0f);
                    yield return null;
                }
            }
            if (bridge.RefillCount > refills0 && serveEnd < 0f) { serveEnd = Time.time; waterAtCommit = water.CurrentWater; }
            if (heldAt > 0f && releasedAt < 0f && !Held && (serveEnd > 0f || kind == "full")) releasedAt = Time.time;
            if (Assist(here)) { }
            if (here.y > 39.5f || (releasedAt > 0f && Time.time - releasedAt > 1.5f)) break;
        }

        Check("no 'press F' prompt shown", !promptEver);
        if (kind == "full")
        {
            Check("full cup: no stop, no serving, glass hidden", heldAt < 0f && serveStart < 0f && firstShown < 0f && bridge.RefillCount == refills0,
                "held " + (heldAt > 0f) + ", served " + (serveStart > 0f) + ", shown " + (firstShown > 0f));
            yield break;
        }
        if (kind == "gameover")
        {
            Check("game over while serving: no refill counted", state.State == GamePlayState.GameOver && bridge.RefillCount == refills0, state.State + ", refills " + bridge.RefillCount);
            Check("game over: glass hidden", !Shown);
            int before = loads;
            state.RestartScene();
            while (loads == before) yield return null;
            yield return null; yield return null;
            label += "+retry";
            if (!Bind()) yield break;
            yield return Begin();
            yield return Scenario("low");
            yield break;
        }

        Check("glass shown while the refill is available", firstShown > 0f);
        var src = auto.GetComponent<AudioSource>();
        Check("Refill.wav plays when the refill starts (SFX group)", soundHeard && auto.serveClip != null && auto.serveClip.name == "Refill" && src != null && src.outputAudioMixerGroup != null && src.outputAudioMixerGroup.name == "SFX",
            (auto.serveClip ? auto.serveClip.name : "no clip") + ", playing at start " + soundHeard + ", group " + (src && src.outputAudioMixerGroup ? src.outputAudioMixerGroup.name : "-"));
        Check("idle glass animates 20% -> 78%", fillMin < 0.25f && fillMax > 0.73f && fillMax < 0.80f, "fill " + fillMin.ToString("0.00") + "-" + fillMax.ToString("0.00"));
        Check("player stopped and faced the dispenser", heldAt > 0f && facingDot > 0.85f, "facing dot " + facingDot.ToString("0.00"));
        float serveTime = serveEnd - serveStart;
        Check("served about 2 s, no key pressed", serveStart > 0f && serveEnd > 0f && serveTime > 1.8f && serveTime < (kind == "pause" ? 3.4f : 2.4f), serveTime.ToString("0.00") + " s");
        float units = bridge.refillAmountIsPercent ? water.PercentToUnits(bridge.refill.amount) : bridge.refill.amount;
        float expected = Mathf.Min(water.MaxWater, water0 + units);
        Check("icon rose from the current level to the expected level", Mathf.Abs(serveStartFill - water0 / water.MaxWater) < 0.03f && !decreased && Mathf.Abs(lastDisplay - expected / water.MaxWater) < 0.03f,
            serveStartFill.ToString("0.00") + " -> " + lastDisplay.ToString("0.00") + " (expected " + (expected / water.MaxWater).ToString("0.00") + ")");
        Check("water and refill count increased once", bridge.RefillCount == refills0 + 1 && Mathf.Abs(waterAtCommit - expected) < 0.6f && water.CurrentWater <= water.MaxWater + 1e-3f,
            "refills " + refills0 + " -> " + bridge.RefillCount + ", water " + water0.ToString("0.0") + " -> " + waterAtCommit.ToString("0.0") + " (max " + water.MaxWater + ")");
        Check("movement resumed by itself", releasedAt > 0f && !Held, releasedAt > 0f ? "resumed " + (releasedAt - serveEnd).ToString("0.00") + " s after the refill" : "still held");
        Check("after the refill: glass hidden (no uses left / not available)", !auto.IsAvailable && !Shown);
    }

    IEnumerator DriveUntil(System.Func<bool> done, int keepFullUntilSection, bool keepFull)
    {
        for (float t = 0f; t < 40f && !done() && state.State == GamePlayState.Playing; t += Time.deltaTime)
        {
            if (keepFull) water.Increase(water.MaxWater);
            Assist(Local(player.position));
            yield return null;
        }
    }

    float lastTurn;
    bool Assist(Vector2 here)
    {
        if (!assist.IsStoppedAtNode || runner.IsTurning || Held || Time.time - lastTurn < 0.3f) return false;
        if (!NearestNode(here, out var node)) return false;
        float angle = Choose(node);
        if (angle == 0f) return false;
        runner.RequestTurn(angle);
        lastTurn = Time.time;
        return true;
    }

    float Choose(ChoiceRouteAssist.Node node)
    {
        Vector2 fwd = LocalDir(player.forward);
        if (node.name.EndsWith("Junction"))
        {
            int section = node.name[0] - '0';
            char side = section - 1 < sides.Length ? sides[section - 1] : 'R';
            return side == 'L' ? -90f : 90f;
        }
        foreach (var dir in Exits(node.exits))
        {
            float cross = fwd.x * dir.y - fwd.y * dir.x;
            if (Vector2.Dot(fwd, dir) > 0.7f) return 0f;
            if (Mathf.Abs(cross) > 0.7f) return cross > 0f ? -90f : 90f;
        }
        return 0f;
    }

    static System.Collections.Generic.List<Vector2> Exits(ChoiceRouteAssist.Exit e)
    {
        var list = new System.Collections.Generic.List<Vector2>();
        if ((e & ChoiceRouteAssist.Exit.North) != 0) list.Add(Vector2.up);
        if ((e & ChoiceRouteAssist.Exit.East) != 0) list.Add(Vector2.right);
        if ((e & ChoiceRouteAssist.Exit.South) != 0) list.Add(Vector2.down);
        if ((e & ChoiceRouteAssist.Exit.West) != 0) list.Add(Vector2.left);
        return list;
    }

    bool NearestNode(Vector2 here, out ChoiceRouteAssist.Node node)
    {
        node = default; bool found = false; float d = 0.5f;
        foreach (var n in assist.nodes) { float dist = (n.position - here).magnitude; if (dist < d) { d = dist; node = n; found = true; } }
        return found;
    }

    Vector2 Local(Vector3 world) { Vector3 l = assist.space.InverseTransformPoint(world); return new Vector2(l.x, l.z); }
    Vector2 LocalDir(Vector3 world) { Vector3 l = assist.space.InverseTransformDirection(world); return new Vector2(l.x, l.z).normalized; }

    IEnumerator Shot(string name)
    {
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(Application.dataPath, "..", "Temp", "refill_" + scene.Replace("CorridorHomeChoices_", "") + "_" + name + ".png"));
    }

    static IEnumerator Real(float seconds)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < end) yield return null;
    }
}
