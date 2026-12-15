using System.Collections;
using System.IO;
using CorridorHospital;
using UnityEngine;
using UnityEngine.SceneManagement;

// 病院ステージの分岐で、入室後と合流後に扉が逆戻りを防ぐか検証する。
public class HospitalDoorCloserVerifier : MonoBehaviour
{
    public static string LogPath => Path.Combine(Application.dataPath, "..", "Temp", "hospital_doors_verify.log");
    const string Scene = "CorridorHospital_Gameplay";

    public static void Run()
    {
        var go = new GameObject("HospitalDoorCloserVerifier");
        DontDestroyOnLoad(go);
        go.AddComponent<HospitalDoorCloserVerifier>();
    }

    StreamWriter log;
    int passed, failed, loads;
    GameStateManager state;
    HospitalGameBridge bridge;
    HospitalStage stage;
    HospitalChoiceDoorCloser closer;
    CharacterController controller;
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
            foreach (ImuCalibration c in root.GetComponentsInChildren<ImuCalibration>(true)) c.SetProviderSource(null);
            foreach (AtomUdpBridge b in root.GetComponentsInChildren<AtomUdpBridge>(true)) b.enabled = false;
        }
    }

    void Update()
    {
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
        yield return Load();
        state = FindObjectOfType<GameStateManager>();
        bridge = FindObjectOfType<HospitalGameBridge>();
        stage = bridge != null ? bridge.stage : null;
        closer = FindObjectOfType<HospitalChoiceDoorCloser>();
        water = FindObjectOfType<WaterSystem>();
        player = bridge != null ? bridge.player : null;
        controller = player != null ? player.GetComponent<CharacterController>() : null;
        Check("door closer present and running", closer != null && closer.enabled && stage != null && controller != null);
        if (closer == null || !closer.enabled) { Finish(); yield break; }

        for (float t = 0f; state.State != GamePlayState.Playing && t < 8f; t += Time.unscaledDeltaTime)
        {
            state.BeginPlaying();
            if (state.State != GamePlayState.Playing) state.BeginAfterCountdown();
            yield return null;
        }
        Check("run started", state.State == GamePlayState.Playing, state.State.ToString());
        var runner = FindObjectOfType<AutoRunner90TurnController>();
        if (runner != null) runner.enabled = false;
        var disturbance = FindObjectOfType<CupDisturbanceSystem>();
        if (disturbance != null) { disturbance.SetIntervals(999f, 999f, 999f); disturbance.EndCurrent(); }

        Check("12 doorways (3 choices x 4)", closer.SectionCount == 3 && closer.DoorCount == 12, closer.SectionCount + " sections, " + closer.DoorCount + " doors");
        CheckOpenings();

        string[] walk = { "welcome", "choice1_left", "to_consultation", "choice2_left", "to_family_wing", "choice3_right", "to_family" };
        int section = 0;
        foreach (string routeId in walk)
        {
            HospitalRoute route = stage.Definition.Route(routeId);
            bool branch = route.kind != "common";
            for (int i = 1; i < route.points.Length; i++)
            {
                yield return WalkTo(route.points[i].Value, routeId);
                if (branch && section < closer.SectionCount)
                {
                    Check(routeId + " point " + i + ": exits still open while in the room", !closer.IsClosed(section));
                    if (i == 1)
                    {
                        yield return Real(1.0f);
                        Check(routeId + ": entrances closed once inside the room", closer.EntrancesClosed(section));
                        Vector3 junction = route.points[0].Value;
                        Vector3 corner = route.points[1].Value;
                        Vector3 back = junction - corner; back.y = 0f; back.Normalize();
                        yield return Push(back, 2.5f);
                        float fromJunction = Vector3.Dot(Local(player.position) - junction, -back);
                        Check(routeId + ": can't walk back out through the entrance", fromJunction > closer.doorwayOffset + 0.15f,
                            "stopped " + fromJunction.ToString("0.00") + " m from the junction (doorway at " + closer.doorwayOffset + " m)");
                        yield return WalkTo(corner, routeId);
                    }
                }
            }
            if (branch)
            {
                HospitalRoute next = stage.Definition.Route(walk[System.Array.IndexOf(walk, routeId) + 1]);
                Vector3 merge = route.points[route.points.Length - 1].Value;
                Vector3 on = merge + (next.points[1].Value - next.points[0].Value).normalized * 2.5f;
                yield return WalkTo(on, next.id);
                yield return Real(1.0f);
                Check(closer.SectionName(section) + ": closed after passing the merge", closer.IsClosed(section), "sequence " + stage.SequenceIndex + " route " + stage.CurrentRoute.id);
                yield return Shot(closer.SectionName(section), merge, route);
                yield return TryGoBack(section, merge, route);
                yield return WalkTo(on, next.id);
                section++;
            }
        }
        Check("all three choices closed by the goal corridor", closer.IsClosed(0) && closer.IsClosed(1) && closer.IsClosed(2));
        Finish();
    }

    // 扉の中央が開き、両端の外側には壁が続いているか測る。
    void CheckOpenings()
    {
        Transform space = stage.transform;
        for (int s = 0; s < closer.SectionCount; s++)
            for (int d = 0; d < closer.DoorsIn(s); d++)
            {
                Vector3 center = closer.DoorCenter(s, d);
                Vector3 local = space.InverseTransformPoint(center);
                Vector3 node = NearestNode(local);
                Vector3 toward = local - node; toward.y = 0f; toward.Normalize();
                Vector3 side = Vector3.Cross(Vector3.up, toward);
                Vector3 nodeW = space.TransformPoint(new Vector3(node.x, 1.2f, node.z));
                bool laneOpen = !Hit(nodeW, space.TransformDirection(toward), closer.doorwayOffset + 0.4f, out float _);
                bool wallA = Hit(nodeW + space.TransformDirection(side) * 1.25f, space.TransformDirection(toward), closer.doorwayOffset + 0.4f, out float da);
                bool wallB = Hit(nodeW - space.TransformDirection(side) * 1.25f, space.TransformDirection(toward), closer.doorwayOffset + 0.4f, out float db);
                Check("doorway " + closer.SectionName(s) + "#" + d + " at (" + local.x.ToString("0.0") + "," + local.z.ToString("0.0") + ") is a wall opening",
                    laneOpen && wallA && wallB && Mathf.Abs(da - closer.doorwayOffset) < 0.25f && Mathf.Abs(db - closer.doorwayOffset) < 0.25f,
                    "lane open " + laneOpen + ", wall beside " + da.ToString("0.00") + "/" + db.ToString("0.00") + " m");
            }
    }

    Vector3 NearestNode(Vector3 local)
    {
        Vector3 best = Vector3.zero; float bestD = float.MaxValue;
        foreach (HospitalChoice c in stage.Definition.choices)
            foreach (string id in new[] { c.leftRoute, c.rightRoute })
            {
                HospitalRoute r = stage.Definition.Route(id);
                foreach (Vector3 p in new[] { r.points[0].Value, r.points[r.points.Length - 1].Value })
                {
                    float dist = (new Vector3(p.x, 0f, p.z) - new Vector3(local.x, 0f, local.z)).sqrMagnitude;
                    if (dist < bestD) { bestD = dist; best = p; }
                }
            }
        return best;
    }

    bool Hit(Vector3 from, Vector3 dir, float length, out float distance)
    {
        distance = 0f;
        foreach (RaycastHit h in Physics.RaycastAll(from, dir, length, ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.collider.attachedRigidbody != null) continue;
            if (h.collider.transform.IsChildOf(player)) continue;
            if (h.collider.name.Contains(" door ")) continue;  // 検証対象の扉自体は壁と数えない。
            string doorId; float open; bool moving;
            if (stage.TryGetDoorLeaf(h.collider, out doorId, out open, out moving)) continue;
            if (distance == 0f || h.distance < distance) distance = h.distance;
        }
        return distance > 0f;
    }

    IEnumerator TryGoBack(int section, Vector3 merge, HospitalRoute route)
    {
        HospitalChoice choice = stage.Definition.Choice(closer.SectionName(section));
        yield return WalkTo(merge, "back to merge");
        foreach (string id in new[] { choice.leftRoute, choice.rightRoute })
        {
            HospitalRoute room = stage.Definition.Route(id);
            Vector3 inside = room.points[room.points.Length - 2].Value;
            Vector3 dir = inside - merge; dir.y = 0f; dir.Normalize();
            float before = Vector3.Dot(Local(player.position) - merge, dir);
            yield return Push(dir, 2.0f);
            float reached = Vector3.Dot(Local(player.position) - merge, dir);
            Check(closer.SectionName(section) + ": can't walk back into " + id, reached < closer.doorwayOffset - 0.15f,
                "got " + reached.ToString("0.00") + " m toward the room (doorway at " + closer.doorwayOffset + " m)");
            yield return WalkTo(merge, "back to merge");
        }
    }

    Vector3 Local(Vector3 world) => stage.transform.InverseTransformPoint(world);

    IEnumerator Push(Vector3 localDir, float seconds)
    {
        Vector3 world = stage.transform.TransformDirection(localDir);
        player.rotation = Quaternion.LookRotation(world, Vector3.up);
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            controller.Move((world * bridge.walkSpeed + Vector3.down * 2f) * Time.deltaTime);
            yield return null;
        }
    }

    IEnumerator WalkTo(Vector3 targetLocal, string label)
    {
        Vector3 target = stage.transform.TransformPoint(targetLocal);
        float stuck = 0f;
        Vector3 last = player.position;
        for (float t = 0f; t < 25f; t += Time.deltaTime)
        {
            Vector3 to = target - player.position; to.y = 0f;
            if (to.magnitude < 0.15f) yield break;
            Vector3 dir = to.normalized;
            player.rotation = Quaternion.LookRotation(dir, Vector3.up);
            controller.Move((dir * Mathf.Min(bridge.walkSpeed, to.magnitude / Mathf.Max(Time.deltaTime, 0.001f)) + Vector3.down * 2f) * Time.deltaTime);
            yield return null;
            stuck = (player.position - last).sqrMagnitude < 0.0001f ? stuck + Time.deltaTime : 0f;
            last = player.position;
            if (stuck > 2.5f)
            {
                // 通路で足止めされたままなら経由点へ移し、分岐扉の検証を続ける。
                Write("INFO stuck on the way to " + label + " at " + Local(player.position).ToString("0.0") + "; waiting / stepping");
                yield return Real(2.5f);
                Vector3 still = target - player.position; still.y = 0f;
                if (still.magnitude > 0.3f)
                {
                    controller.enabled = false;
                    player.position = new Vector3(target.x, player.position.y, target.z);
                    controller.enabled = true;
                    bridge.ResetWallGuard();
                }
                yield break;
            }
        }
    }

    IEnumerator Shot(string name, Vector3 merge, HospitalRoute route)
    {
        Vector3 inside = route.points[route.points.Length - 2].Value;
        yield return WalkTo(merge, "shot");
        Vector3 look = stage.transform.TransformDirection(inside - merge); look.y = 0f;
        player.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
        yield return Real(0.3f);
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(Application.dataPath, "..", "Temp", "hospital_doors_" + name + ".png"));
        yield return null;
    }

    IEnumerator Load()
    {
        int before = loads;
        Time.timeScale = 1f;
        SceneManager.LoadScene(Scene);
        while (loads == before || SceneManager.GetActiveScene().name != Scene) yield return null;
        yield return null;
        yield return null;
    }

    void Finish()
    {
        Write("SUMMARY passed=" + passed + " failed=" + failed);
        Write("DONE");
        Destroy(gameObject);
    }

    static IEnumerator Real(float seconds)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < end) yield return null;
    }
}
