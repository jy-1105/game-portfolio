using System.Collections;
using System.IO;
using CorridorHomeChoices;
using UnityEngine;
using UnityEngine.SceneManagement;

// 指定順に左右の部屋を通り、住宅の各区間で合流地点まで歩けるか検証する。
public class HouseRoutePassVerifier : MonoBehaviour
{
    public static string LogPath => Path.Combine(Application.dataPath, "..", "Temp", "house_route_verify.log");
    const string Scene = "CorridorHomeChoices_Gameplay_Quality";
    static string sides = "RRRRR";
    static int lastSection = 5;
    static float[] delays = { 0f };
    /// <summary>任意の脇道にも手前から旋回入力を入れる。</summary>
    public static bool takeGaps;
    /// <summary>検証中の子どもの走行速度。0ならシーンの設定を使う。</summary>
    public static float kidSpeed;
    public static bool traceKids;
#if UNITY_EDITOR
    /// <summary>通常の課題と補給を有効にし、模擬入力でゴールまでの水量変化を測る。</summary>
    public static bool playtest;
    public static string[] playtestProfiles = { "average" };
    public static float playtestSpeed = 2f;
    int runIndex;
    string currentProfile = "average";
    int currentSeed;
#endif
    float nextTrace;

    public static void Run(string choices, int upToSection) => Run(choices, upToSection, new[] { 0f });

    /// <summary>出発を遅らせ、同じ経路でも動く障害物と異なるタイミングで出会うようにする。</summary>
    public static void Run(string choices, int upToSection, float[] startDelays)
    {
        sides = choices;
        lastSection = upToSection;
        delays = startDelays;
        var go = new GameObject("HouseRoutePassVerifier");
        DontDestroyOnLoad(go);
        go.AddComponent<HouseRoutePassVerifier>();
    }

    StreamWriter log;
    int passed, failed, loads;
    GameStateManager state;
    AutoRunner90TurnController runner;
    ChoiceRouteAssist assist;
    WaterSystem water;
    Transform player;

    void Start()
    {
        File.WriteAllText(LogPath, "");
        log = new StreamWriter(LogPath, true) { AutoFlush = true };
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
#if UNITY_EDITOR
            if (playtest)
            {
                foreach (AtomUdpBridge b in root.GetComponentsInChildren<AtomUdpBridge>(true)) b.enabled = false;
                continue;
            }
#endif
            foreach (ImuCalibration c in root.GetComponentsInChildren<ImuCalibration>(true)) c.SetProviderSource(null);
            foreach (AtomUdpBridge b in root.GetComponentsInChildren<AtomUdpBridge>(true)) b.enabled = false;
        }
    }

    void Update()
    {
#if UNITY_EDITOR
        if (playtest)
        {
            if (state != null && state.State == GamePlayState.Playing) Time.timeScale = playtestSpeed;
            return;
        }
#endif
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
        Write("START " + System.DateTime.Now.ToString("HH:mm:ss") + " sides " + sides + " up to section " + lastSection);
#if UNITY_EDITOR
        if (playtest)
        {
            foreach (string profile in playtestProfiles)
                foreach (float delay in delays)
                {
                    currentProfile = profile;
                    currentSeed = 1000 + runIndex++ * 7;
                    yield return RunOnce(delay);
                }
            Time.timeScale = 1f;
            Write("DONE");
            Destroy(gameObject);
            yield break;
        }
#endif
        foreach (float delay in delays) yield return RunOnce(delay);
        Write("SUMMARY passed=" + passed + " failed=" + failed);
        Write("DONE");
        Destroy(gameObject);
    }

    IEnumerator RunOnce(float delay)
    {
        Write("RUN start delay " + delay + " s");
        int before = loads;
        Time.timeScale = 1f;
#if UNITY_EDITOR
        if (playtest) VirtualHandImuProvider.ArmForNextScene(VirtualHandImuProvider.ByName(currentProfile), currentSeed);
#endif
        SceneManager.LoadScene(Scene);
        while (loads == before || SceneManager.GetActiveScene().name != Scene) yield return null;
        yield return null;
        yield return null;
        state = FindObjectOfType<GameStateManager>();
        runner = FindObjectOfType<AutoRunner90TurnController>();
        assist = FindObjectOfType<ChoiceRouteAssist>();
        water = FindObjectOfType<WaterSystem>();
        player = runner.transform;
#if UNITY_EDITOR
        PlaytestRecorder recorder = null;
        if (playtest)
        {
            Random.InitState(currentSeed);
            recorder = new PlaytestRecorder(water, FindObjectOfType<CupCorrectionJudge>());
        }
#endif
        for (float t = 0f; state.State != GamePlayState.Playing && t < 8f; t += Time.unscaledDeltaTime)
        {
            state.BeginPlaying();
            if (state.State != GamePlayState.Playing) state.BeginAfterCountdown();
            yield return null;
        }
        Check("run started", state.State == GamePlayState.Playing, state.State.ToString());
        var disturbance = FindObjectOfType<CupDisturbanceSystem>();
#if UNITY_EDITOR
        if (!playtest)
#endif
        if (disturbance != null) { disturbance.SetIntervals(999f, 999f, 999f); disturbance.EndCurrent(); }
        if (delay > 0f)
        {
            runner.SetHeld(true);
            for (float t = 0f; t < delay; t += Time.deltaTime) yield return null;
            runner.SetHeld(false);
        }

        var kids = new System.Collections.Generic.List<CorridorChild>();
        foreach (var a in FindObjectsOfType<CorridorChild>()) if (a.runWhenPlayerNear) { kids.Add(a); if (kidSpeed > 0f) a.runSpeed = kidSpeed; }
        string idle = "";
        foreach (var k in kids) idle += k.name + (k.IsRunning ? " RUNNING" : " idle") + "; ";
        Check("kids idle before the player comes near", kids.TrueForAll(k => !k.IsRunning), idle);
        var maxSpeed = new System.Collections.Generic.Dictionary<CorridorChild, float>();
        var maxOff = new System.Collections.Generic.Dictionary<CorridorChild, float>();
        var lastPos = new System.Collections.Generic.Dictionary<CorridorChild, Vector3>();
        var minGap = new System.Collections.Generic.Dictionary<CorridorChild, float>();
        var blocked = new System.Collections.Generic.Dictionary<CorridorChild, float>();
        foreach (var k in kids) { maxSpeed[k] = 0f; maxOff[k] = 0f; lastPos[k] = k.BodyPosition; minGap[k] = 99f; blocked[k] = 0f; }

        int section = 1;
        float stillFor = 0f, sectionStart = Time.time, nextLog = 0f, nextSpeedSample = 0f;
        Vector3 last = player.position;
        while (section <= lastSection && Time.time - sectionStart < 30f && state.State == GamePlayState.Playing)
        {
            yield return null;
            Vector2 here = Local(player.position);
            if (Time.time >= nextLog) { nextLog = Time.time + 0.5f; Write("POS " + Time.time.ToString("0.0") + " (" + here.x.ToString("0.00") + "," + here.y.ToString("0.00") + ") heading " + Heading() + (assist.IsStoppedAtNode ? " at-node" : "")); }

            if (takeGaps && !runner.IsTurning && !assist.IsStoppedAtNode)
                foreach (var n in assist.nodes)
                {
                    if (!n.name.Contains("gap in")) continue;
                    Vector2 fwd = LocalDir(player.forward), to = n.position - here;
                    float along = Vector2.Dot(to, fwd);
                    if (along > 0.2f && along < 0.9f && Mathf.Abs(fwd.x * to.y - fwd.y * to.x) < 0.1f && Time.time - lastGapTurn > 1f)
                    {
                        runner.RequestTurn(90f); lastGapTurn = Time.time;
                        Write("INFO pressed right before " + n.name);
                    }
                }
            if (assist.IsStoppedAtNode && !runner.IsTurning)
            {
                float angle = NearestNode(here, out ChoiceRouteAssist.Node node) ? ChooseTurn(node, section) : 0f;
                if (angle != 0f)
                {
                    runner.RequestTurn(angle);
                    yield return null;
                }
            }

            if (Find(section + " Merge", out ChoiceRouteAssist.Node merge) && (here - merge.position).magnitude < 0.3f)
            {
                Check("section " + section + " (" + Side(section) + "): reached the merge", true, (Time.time - sectionStart).ToString("0.0") + " s");
                section++;
                sectionStart = Time.time;
            }

            bool sample = Time.time >= nextSpeedSample;
            if (sample) nextSpeedSample = Time.time + 0.2f;
            if (traceKids && Time.time >= nextTrace)
                foreach (var k in kids)
                {
                    Vector3 tk = k.BodyPosition - player.position; tk.y = 0f;
                    if (tk.magnitude > 4f) continue;
                    nextTrace = Time.time + 0.1f;
                    Vector2 kp = Local(k.BodyPosition);
                    Write("TRACE " + Time.time.ToString("0.00") + " player (" + here.x.ToString("0.00") + "," + here.y.ToString("0.00") + ") " + Heading() + (runner.ForwardBlocked ? " BLOCKED" : "") + (assist.IsStoppedAtNode ? " at-node" : "") +
                        " | " + k.name + " (" + kp.x.ToString("0.00") + "," + kp.y.ToString("0.00") + ") wait " + k.WaitRemaining.ToString("0.00") + (k.IsStopped ? " stopped" : "") + " timed " + k.TimedRuns);
                }
            foreach (var k in kids)
            {
                Vector3 to = k.BodyPosition - player.position; to.y = 0f;
                minGap[k] = Mathf.Min(minGap[k], to.magnitude - k.Radius - 0.25f);
                if (runner.ForwardBlocked && to.magnitude < k.Radius + 0.6f) blocked[k] += Time.deltaTime;
                maxOff[k] = Mathf.Max(maxOff[k], OffLine(k));
                if (!sample) continue;
                // 物理更新によるばらつきを抑えるため、0.2秒間の移動量から速度を求める。
                Vector3 kp = k.BodyPosition, step = kp - lastPos[k]; step.y = 0f;
                if (k.IsRunning) maxSpeed[k] = Mathf.Max(maxSpeed[k], step.magnitude / 0.2f);
                lastPos[k] = kp;
            }
            float moved = (player.position - last).magnitude;
            last = player.position;
            if (moved < 0.002f && !assist.IsStoppedAtNode && !runner.IsTurning) stillFor += Time.deltaTime; else
            {
                if (stillFor > 1.5f) Write("STOP " + stillFor.ToString("0.0") + " s at (" + here.x.ToString("0.00") + "," + here.y.ToString("0.00") + ")");
                stillFor = 0f;
            }
            if (stillFor > 1.5f && Mathf.Abs(stillFor - 1.5f) < Time.deltaTime * 1.5f) Write("STUCK? at (" + here.x.ToString("0.00") + "," + here.y.ToString("0.00") + ") heading " + Heading() + " | in front: " + Ahead());
        }
#if UNITY_EDITOR
        if (playtest)
        {
            // 最後の合流地点からゴールまで同じ規則で歩く。
            float goalStart = Time.time;
            while (state.State == GamePlayState.Playing && Time.time - goalStart < 60f)
            {
                yield return null;
                if (assist.IsStoppedAtNode && !runner.IsTurning)
                {
                    float angle = NearestNode(Local(player.position), out ChoiceRouteAssist.Node node) ? ChooseTurn(node, 99) : 0f;
                    if (angle != 0f) { runner.RequestTurn(angle); yield return null; }
                }
            }
            Time.timeScale = 1f;
            for (int i = 0; i < 5; i++) yield return null;
            Write(recorder.Report("house", currentProfile, currentSeed, state));
            yield break;
        }
#endif
        if (section <= lastSection) Check("section " + section + " (" + Side(section) + "): reached the merge", false, "stopped at " + Local(player.position).ToString("0.00") + " after " + (Time.time - sectionStart).ToString("0.0") + " s, state " + state.State + " | in front: " + Ahead());
        foreach (var k in kids)
        {
            Write("KID " + k.name + ": run starts " + k.RunStarts + ", turn-arounds " + k.TurnArounds + ", max speed " + maxSpeed[k].ToString("0.00") + " m/s, max off its line " + maxOff[k].ToString("0.000") + " m, closest gap to player " + minGap[k].ToString("0.00") + " m, player blocked by it " + blocked[k].ToString("0.00") + " s");
            Check(k.name + " stays on its own line (never heads for the player)", maxOff[k] < 0.05f, maxOff[k].ToString("0.000") + " m");
        }
    }

    static float OffLine(CorridorChild k)
    {
        Transform p = k.transform.parent;
        Vector3 a = p ? p.TransformPoint(k.pointA) : k.pointA, b = p ? p.TransformPoint(k.pointB) : k.pointB, x = k.BodyPosition;
        Vector2 A = new Vector2(a.x, a.z), B = new Vector2(b.x, b.z), X = new Vector2(x.x, x.z), d = B - A;
        float t = d.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(X - A, d) / d.sqrMagnitude) : 0f;
        return (X - (A + d * t)).magnitude;
    }

    float lastGapTurn = -10f;

    char Side(int section) => section - 1 < sides.Length ? sides[section - 1] : 'R';

    float ChooseTurn(ChoiceRouteAssist.Node node, int section)
    {
        Vector3 f = player.forward; Vector2 fwd = LocalDir(f);
        if (node.name.EndsWith("Junction")) return Side(section) == 'L' ? -90f : 90f;
        foreach (var dir in Exits(node.exits))
        {
            float cross = fwd.x * dir.y - fwd.y * dir.x;  // 正なら左側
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

    bool Find(string name, out ChoiceRouteAssist.Node node)
    {
        foreach (var n in assist.nodes) if (n.name == name) { node = n; return true; }
        node = default; return false;
    }

    bool NearestNode(Vector2 here, out ChoiceRouteAssist.Node node)
    {
        node = default; bool found = false; float d = 0.5f;
        foreach (var n in assist.nodes) { float dist = (n.position - here).magnitude; if (dist < d) { d = dist; node = n; found = true; } }
        return found;
    }

    Vector2 Local(Vector3 world) { Vector3 l = assist.space.InverseTransformPoint(world); return new Vector2(l.x, l.z); }
    Vector2 LocalDir(Vector3 world) { Vector3 l = assist.space.InverseTransformDirection(world); return new Vector2(l.x, l.z).normalized; }
    string Heading() { Vector2 f = LocalDir(player.forward); return Mathf.Abs(f.x) > Mathf.Abs(f.y) ? (f.x > 0 ? "E" : "W") : (f.y > 0 ? "N" : "S"); }

    string Ahead()
    {
        var cc = player.GetComponent<CharacterController>();
        float r = cc.radius;
        Vector3 bottom = player.position + Vector3.up * (r + cc.stepOffset + 0.02f), top = player.position + Vector3.up * (cc.height - r);
        string s = "";
        foreach (var hit in Physics.CapsuleCastAll(bottom, top, r, player.forward, 0.6f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.transform.IsChildOf(player)) continue;
            s += hit.collider.name + " @" + hit.distance.ToString("0.00") + "; ";
        }
        foreach (var a in CorridorChild.Active)
        {
            Vector3 to = a.BodyPosition - player.position; to.y = 0f;
            if (to.magnitude < 1.2f) s += "actor " + a.name + " " + to.magnitude.ToString("0.00") + " m" + (a.IsStopped ? " (stopped)" : "") + "; ";
        }
        return s.Length == 0 ? "nothing" : s;
    }
}
