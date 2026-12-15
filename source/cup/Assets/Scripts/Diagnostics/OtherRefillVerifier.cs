using System.Collections;
using System.IO;
using System.Reflection;
using CorridorHospital;
using CupRefillDispenser;
using UnityEngine;
using UnityEngine.SceneManagement;

// 自宅のキッチンと病院の家族ラウンジで、入力なしの補給を検証する。
public class OtherRefillVerifier : MonoBehaviour
{
    public static string LogPath => Path.Combine(Application.dataPath, "..", "Temp", "other_refill_verify.log");

    public static void Run()
    {
        var go = new GameObject("OtherRefillVerifier");
        DontDestroyOnLoad(go);
        go.AddComponent<OtherRefillVerifier>();
    }

    StreamWriter log;
    int passed, failed, loads;
    string label;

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
        Write("START " + System.DateTime.Now.ToString("HH:mm:ss"));
        label = "Main kitchen";
        yield return Load("CorridorHome_Main");
        yield return MainKitchen();
        label = "Hospital FamilyLounge";
        yield return Load("CorridorHospital_Gameplay");
        yield return Hospital();
        Write("SUMMARY passed=" + passed + " failed=" + failed);
        Write("DONE");
        Destroy(gameObject);
    }

    IEnumerator Load(string scene)
    {
        int before = loads;
        Time.timeScale = 1f;
        SceneManager.LoadScene(scene);
        while (loads == before || SceneManager.GetActiveScene().name != scene) yield return null;
        yield return null;
        yield return null;
    }

    IEnumerator Begin(GameStateManager state)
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

    static bool Shown(Component marker)
    {
        foreach (var t in marker.GetComponentsInChildren<Transform>(true))
            if (t.name == "Refill preview") return t.gameObject.activeInHierarchy;
        return false;
    }

    IEnumerator MainKitchen()
    {
        var state = FindObjectOfType<GameStateManager>();
        var bridge = FindObjectOfType<CorridorGameBridge>();
        var water = FindObjectOfType<WaterSystem>();
        var auto = FindObjectOfType<HomeAutoRefill>();
        var marker = FindObjectOfType<HomeRefillGlassMarker>();
        var runner = FindObjectOfType<AutoRunner90TurnController>();
        Check("one HomeAutoRefill + one HomeRefillGlassMarker on the kitchen table",
            bridge && auto && marker && FindObjectsOfType<HomeAutoRefill>().Length == 1 && FindObjectsOfType<HomeRefillGlassMarker>().Length == 1,
            marker ? marker.transform.parent.name + "/" + marker.name : "-");
        if (!(bridge && auto && marker && runner)) yield break;
        yield return Begin(state);
        yield return new WaitForSeconds(0.5f);
        var held = typeof(AutoRunner90TurnController).GetField("isHeld", BindingFlags.NonPublic | BindingFlags.Instance);

        Transform player = bridge.player;
        Vector3 point = bridge.refill.transform.position;
        Vector3 approach = FindApproach(point, player);
        var cc = player.GetComponent<CharacterController>();
        cc.enabled = false;
        player.position = new Vector3(approach.x, player.position.y, approach.z);
        Vector3 look = point - player.position; look.y = 0f;
        player.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
        cc.enabled = true;
        water.Decrease(water.CurrentWater - water.MaxWater * 0.4f, 0f);
        int refills0 = bridge.RefillCount;
        float water0 = -1f, serveStart = -1f, serveEnd = -1f, startFill = -1f, lastFill = -1f, waterAt = -1f, released = -1f;
        bool shownBefore = false, prompt = false;
        var promptField = typeof(CorridorGameBridge).GetField("promptVisible", BindingFlags.NonPublic | BindingFlags.Instance);
        for (float t = 0f; t < 15f; t += Time.deltaTime)
        {
            yield return null;
            if (promptField != null) prompt |= (bool)promptField.GetValue(bridge);
            if (serveStart < 0f) shownBefore |= Shown(marker);
            if (auto.IsServing)
            {
                if (serveStart < 0f) { serveStart = Time.time; startFill = auto.DisplayFill; water0 = water.CurrentWater; }
                lastFill = auto.DisplayFill;
            }
            if (bridge.RefillCount > refills0 && serveEnd < 0f) { serveEnd = Time.time; waterAt = water.CurrentWater; }
            if (serveEnd > 0f && released < 0f && !(bool)held.GetValue(runner)) released = Time.time;
            if (released > 0f && Time.time - released > 1f) break;
        }
        float units = bridge.refillAmountIsPercent ? water.PercentToUnits(bridge.refill.amount) : bridge.refill.amount;
        Check("no 'press F' prompt", !prompt);
        Check("glass shown on the table while available", shownBefore);
        Check("served about 2 s by itself", serveStart > 0f && serveEnd > 0f && serveEnd - serveStart > 1.8f && serveEnd - serveStart < 2.5f, serveEnd > 0f ? (serveEnd - serveStart).ToString("0.00") + " s" : "never served");
        Check("icon rose to the expected level", serveStart > 0f && Mathf.Abs(startFill - water0 / water.MaxWater) < 0.03f && Mathf.Abs(lastFill - Mathf.Min(1f, (water0 + units) / water.MaxWater)) < 0.03f,
            startFill.ToString("0.00") + " -> " + lastFill.ToString("0.00"));
        Check("water and refill count increased once", bridge.RefillCount == refills0 + 1 && Mathf.Abs(waterAt - Mathf.Min(water.MaxWater, water0 + units)) < 0.6f,
            "refills " + refills0 + " -> " + bridge.RefillCount + ", water " + water0.ToString("0.0") + " -> " + waterAt.ToString("0.0"));
        Check("movement resumed by itself", released > 0f);
        Check("after the refill: glass hidden", !Shown(marker));
    }

    // 補給地点の手前で、空きの広い側にプレイヤーを置く。
    static Vector3 FindApproach(Vector3 point, Transform player)
    {
        Vector3 best = point; float bestFree = -1f;
        foreach (Vector3 dir in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
        {
            Vector3 from = point + Vector3.up;
            float free = Physics.Raycast(from, dir, out RaycastHit hit, 6f, ~0, QueryTriggerInteraction.Ignore) && !hit.collider.transform.IsChildOf(player) ? hit.distance : 6f;
            if (free > bestFree) { bestFree = free; best = point + dir * Mathf.Min(2.5f, free - 0.5f); }
        }
        return best;
    }

    IEnumerator Hospital()
    {
        var state = FindObjectOfType<GameStateManager>();
        var bridge = FindObjectOfType<HospitalGameBridge>();
        var water = FindObjectOfType<WaterSystem>();
        var marker = FindObjectOfType<HospitalRefillGlassMarker>();
        Check("one HospitalRefillGlassMarker, no home components", marker && FindObjectsOfType<HospitalRefillGlassMarker>().Length == 1 && FindObjectsOfType<HomeAutoRefill>().Length == 0,
            marker ? marker.name : "-");
        if (!(bridge && marker)) yield break;
        yield return Begin(state);
        var runner = FindObjectOfType<AutoRunner90TurnController>();
        if (runner != null) runner.enabled = false;
        HospitalStage stage = bridge.stage;
        Transform player = bridge.player;
        var cc = player.GetComponent<CharacterController>();
        string[] walk = { "welcome", "choice1_left", "to_consultation", "choice2_left", "to_family_wing", "choice3_left" };
        int refills0 = bridge.RefillCount, performed0 = stage.RefillsPerformed;
        bool shownBefore = false, servingSeen = false;
        float water0 = -1f, waterAfter = -1f;
        foreach (string id in walk)
        {
            HospitalRoute route = stage.Definition.Route(id);
            for (int i = 1; i < route.points.Length; i++)
            {
                Vector3 target = stage.transform.TransformPoint(route.points[i].Value);
                float stuck = 0f;
                for (float t = 0f; t < 25f; t += Time.deltaTime)
                {
                    if (id == "choice3_left" && water0 < 0f) water.Decrease(water.CurrentWater - water.MaxWater * 0.4f, 0f);
                    else if (id != "choice3_left") water.Increase(water.MaxWater);
                    if (id == "choice3_left") shownBefore |= Shown(marker) && stage.RefillRemaining <= 0f && water0 < 0f;
                    if (stage.RefillRemaining > 0f)
                    {
                        if (water0 < 0f) water0 = water.CurrentWater;
                        servingSeen |= Shown(marker);
                    }
                    if (!cc.enabled) { yield return null; continue; }  // 補給地点までの自動移動が終わるのを待つ。
                    Vector3 to = target - player.position; to.y = 0f;
                    if (to.magnitude < 0.15f) break;
                    Vector3 prev = player.position;
                    player.rotation = Quaternion.LookRotation(to.normalized, Vector3.up);
                    cc.Move((to.normalized * Mathf.Min(bridge.walkSpeed, to.magnitude / Mathf.Max(Time.deltaTime, 1e-3f)) + Vector3.down * 2f) * Time.deltaTime);
                    yield return null;
                    stuck = (player.position - prev).sqrMagnitude < 1e-5f ? stuck + Time.deltaTime : 0f;
                    if (stuck > 2.5f)
                    {
                        cc.enabled = false; player.position = new Vector3(target.x, player.position.y, target.z); cc.enabled = true;
                        bridge.ResetWallGuard();
                        break;
                    }
                }
                if (bridge.RefillCount > refills0 && waterAfter < 0f) waterAfter = water.CurrentWater;
            }
            if (bridge.RefillCount > refills0) break;
        }
        for (float t = 0f; t < 5f && bridge.RefillCount == refills0; t += Time.deltaTime) yield return null;
        if (waterAfter < 0f) waterAfter = water.CurrentWater;
        yield return new WaitForSeconds(1f);
        Check("glass shown before the refill", shownBefore);
        Check("glass shown while the hospital's own refill runs", servingSeen);
        Check("hospital refill counted once (bridge and stage)", bridge.RefillCount == refills0 + 1 && stage.RefillsPerformed == performed0 + 1,
            "bridge " + refills0 + " -> " + bridge.RefillCount + ", stage " + performed0 + " -> " + stage.RefillsPerformed + ", water " + water0.ToString("0.0") + " -> " + waterAfter.ToString("0.0"));
        Check("after the refill: glass hidden", !Shown(marker));
    }
}
