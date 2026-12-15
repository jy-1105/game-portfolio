#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using CorridorHospital;
using CupCaper.TitleUI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// 実機を使わず、移動・扉・台車・補給など病院ステージの動作を再生モードで検証する。
public sealed class HospitalGameplayVerifier : MonoBehaviour
{
    const string SceneName = "CorridorHospital_Gameplay";
    const float BodyRadius = 0.25f;

    public static string LogPath => Path.Combine(Application.dataPath, "..", "Temp", "hospital_verify.log");

    public static void Run(float speed, string only)
    {
        var go = new GameObject("HospitalVerifier");
        DontDestroyOnLoad(go);
        var verifier = go.AddComponent<HospitalGameplayVerifier>();
        verifier.speed = speed;
        verifier.only = only;
    }

    float speed = 3f;
    string only;
    StreamWriter log;
    readonly List<string> consoleErrors = new List<string>();
    int passed, failed;

    GameStateManager state;
    HospitalStage stage;
    HospitalGameBridge bridge;
    WaterSystem water;
    CupDisturbanceSystem disturbance;
    ImuCalibration calibration;
    Transform player;
    AutoRunner90TurnController runner;
    List<Vector3> path;
    int waypoint;

    sealed class Trace
    {
        public readonly HashSet<string> overlaps = new HashSet<string>();
        public float maxDt, minCartDistance = 99f, burstLoss, flowLoss, added, peakExternal;
        public int turns, refills, addedEvents, closedPanelFrames, challengesDuringEvents, challengeStarts;
        public bool stall;
    }

    Trace trace;
    Dictionary<string, float> startOpenness;

    void Start()
    {
        Application.logMessageReceived += Capture;
        File.WriteAllText(LogPath, "");
        log = new StreamWriter(LogPath, true) { AutoFlush = true };
        StartCoroutine(RunAll());
    }

    void OnDestroy()
    {
        Application.logMessageReceived -= Capture;
        log?.Dispose();
    }

    void Capture(string message, string stack, LogType type)
    {
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            consoleErrors.Add(message);
    }

    void Write(string line) => log.WriteLine(line);

    void Check(string name, bool ok, string detail = "")
    {
        if (ok) passed++; else failed++;
        Write((ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
    }

    bool Wanted(string name) => string.IsNullOrEmpty(only) || only.Split(',').Contains(name);

    IEnumerator RunAll()
    {
        if (Wanted("bend")) yield return Combo(2);
        if (Wanted("combos"))
            for (int mask = 0; mask < 8; mask++)
                yield return Combo(mask);
        if (Wanted("turn")) yield return TurnResponse();
        if (Wanted("cycle")) yield return CycleAndTiming();
        if (Wanted("sloppy")) yield return SloppyWalk();
        if (Wanted("late")) yield return LateArrival();
        if (Wanted("guide")) yield return GuideSwitch();
        if (Wanted("pause")) yield return PauseMidDoor();
        if (Wanted("retrydoor")) yield return RetryMidDoor();
        if (Wanted("waterout")) yield return WaterOutAtDoor();
        if (Wanted("refillpos")) yield return RefillNeedsDispenser();
        if (Wanted("refill")) yield return RefillThenRetry();
        if (Wanted("counter")) yield return CounterTilt();
        if (Wanted("stall")) yield return StallThroughDoor();
        if (Wanted("title")) yield return TitleRoundTrip();
        if (only != null && only.Split(',').Contains("playtest")) yield return Playtest();
        if (only != null && only.Contains("shots")) yield return Shots();

        Time.timeScale = 1f;
        Check("console errors", consoleErrors.Count == 0, string.Join(" || ", consoleErrors.Take(5)));
        Write("SUMMARY passed=" + passed + " failed=" + failed);
        Write("DONE");
        Destroy(gameObject);
    }

    IEnumerator Combo(int mask)
    {
        string[] plan = { Side(mask, 0), Side(mask, 1), Side(mask, 2) };
        string name = "combo " + string.Join("", plan.Select(p => p.Substring(0, 1).ToUpper()));
        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        yield return Drive(plan, () => state.State != GamePlayState.Playing, 400f);

        Check(name + " cleared", state.State == GamePlayState.Clear, "state=" + state.State + " route=" + stage.RouteHistory);
        if (state.State != GamePlayState.Clear)
            Write("INFO stuck at " + stage.transform.InverseTransformPoint(player.position).ToString("F2") + " route=" + stage.CurrentRoute.id +
                  " d=" + stage.RouteDistance.ToString("0.00") + " forward=" + player.forward.ToString("F2") + " waypoint=" + waypoint + "/" + (path != null ? path.Count : 0) +
                  " next=" + (path != null && waypoint < path.Count ? path[waypoint].ToString("F1") : "-") + " held=" + runner.IsHeld + " turning=" + runner.IsTurning +
                  " path=" + (path == null ? "-" : string.Join(" ", path.Select(p => "(" + p.x.ToString("0.0") + "," + p.z.ToString("0.0") + ")"))));
        string expected = "choice1:" + plan[0] + " / choice2:" + plan[1] + " / choice3:" + plan[2];
        Check(name + " route", stage.RouteHistory == expected, stage.RouteHistory);
        Check(name + " finished", stage.IsFinished && stage.CompletedChoices == 3);

        var results = FindObjectOfType<GameResultPresenter>(true);
        Check(name + " result", results.ResultCommitted && results.ResultController.gameObject.activeInHierarchy,
            "rank=" + results.CommittedResult.rank + " water=" + results.CommittedResult.remainingFraction.ToString("0.00") +
            " time=" + results.CommittedResult.clearTimeSeconds.ToString("0.0") + " challenges=" + results.CommittedResult.challengeSuccessCount);

        int expectedDoors = plan[1] == "right" ? 3 : 2;
        Check(name + " door count", stage.DoorsPassed == expectedDoors, "passed=" + stage.DoorsPassed);

        Check(name + " refill at most once", trace.refills <= 1 && bridge.RefillCount == trace.refills && stage.RefillsPerformed <= 1, "water added " + trace.refills + " times, stops " + stage.RefillsPerformed);
        Check(name + " water only through tilt", trace.burstLoss == 0f, "burst=" + trace.burstLoss + " flow=" + trace.flowLoss.ToString("0.0"));
        CheckCommon(name);
    }

    IEnumerator TurnResponse()
    {
        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        autoTurn = false;
        float walked = 0f;
        while (walked < 0.4f) { walked += Time.deltaTime; yield return null; }

        Quaternion before = player.rotation;
        float routeProgress = stage.RouteDistance;
        runner.RequestTurn(90f);
        Check("free turn starts on the press frame", runner.IsTurning, "route d=" + routeProgress.ToString("0.0"));
        while (runner.IsTurning) yield return null;
        Check("free turn is exactly 90 degrees right", Mathf.Abs(Vector3.SignedAngle(before * Vector3.forward, player.forward, Vector3.up) - 90f) < 0.5f);

        runner.RequestTurn(-90f);
        Check("turn inside the cooldown is ignored", !runner.IsTurning);
        while (runner.TurnCooldownRemaining > 0f) yield return null;
        before = player.rotation;
        runner.RequestTurn(-90f);
        Check("free turn left starts immediately", runner.IsTurning);
        while (runner.IsTurning) yield return null;
        Check("free turn left is exactly 90 degrees", Mathf.Abs(Vector3.SignedAngle(before * Vector3.forward, player.forward, Vector3.up) + 90f) < 0.5f);

        while (runner.TurnCooldownRemaining > 0f) yield return null;
        runner.RequestTurn(90f);
        while (runner.IsTurning) yield return null;
        float time = 0f;
        Vector3 last = player.position;
        float still = 0f;
        while (time < 6f && still < 0.5f)
        {
            time += Time.deltaTime;
            still = (player.position - last).sqrMagnitude < 1e-6f ? still + Time.deltaTime : 0f;
            last = player.position;
            KeepClean();
            yield return null;
        }
        Check("wall stops the player", still >= 0.5f, "time=" + time.ToString("0.0"));
        Check("wall is not a game over", state.State == GamePlayState.Playing, state.State.ToString());

        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        autoTurn = false;
        yield return Drive(Default, () => stage.RouteDistance >= 7f, 60f);
        before = player.rotation;
        runner.RequestTurn(90f);
        Check("free turn near a door", runner.IsTurning);
        while (runner.IsTurning) yield return null;
        Check("free turn near a door is 90 degrees", Mathf.Abs(Vector3.SignedAngle(before * Vector3.forward, player.forward, Vector3.up) - 90f) < 0.5f);

        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        autoTurn = false;
        walked = 0f;
        while (walked < 0.4f) { walked += Time.deltaTime; yield return null; }
        runner.RequestTurn(90f);
        yield return null;
        state.TogglePause();
        yield return null;
        Quaternion frozen = player.rotation;
        for (int i = 0; i < 20; i++) yield return null;
        Check("free turn frozen by pause", Quaternion.Angle(frozen, player.rotation) < 0.01f);
        state.TogglePause();
        Time.timeScale = speed;
        float limit = 0f;
        while (runner.IsTurning && limit < 5f) { limit += Time.unscaledDeltaTime; yield return null; }
        Check("free turn finishes after pause", !runner.IsTurning);
        autoTurn = true;
        CheckCommon("turn");
    }

    bool IntroDoorMoving() => stage.RouteDistance >= 4f && Visual("door_intro").Openness > 0.1f && Visual("door_intro").Openness < 0.9f;

    float PlayerZ => stage.transform.InverseTransformPoint(player.position).z;

    IEnumerator CycleAndTiming()
    {
        yield return Fresh();
        trace = new Trace();
        HospitalDoorVisual door = Visual("door_intro"), far = Visual("door_final");
        float leafZ = stage.transform.InverseTransformPoint(door.leftLeaf.position).z;
        state.BeginPlaying();
        autoTurn = false;

        // 入力を止めてドアだけを動かし、開閉を観察する。
        yield return Drive(Default, () => PlayerZ >= leafZ - 0.75f, 60f);
        runner.forwardSpeed = 0f;
        var rises = new List<float>();
        float last = door.Openness, farMin = far.Openness, farMax = far.Openness, start = stage.ElapsedSeconds;
        while (rises.Count < 4 && stage.ElapsedSeconds - start < 20f && state.State == GamePlayState.Playing)
        {
            KeepClean();
            if (door.Openness > 0.5f && last <= 0.5f) rises.Add(stage.ElapsedSeconds);
            last = door.Openness;
            farMin = Mathf.Min(farMin, far.Openness); farMax = Mathf.Max(farMax, far.Openness);
            yield return null;
        }
        float period = rises.Count >= 2 ? (rises[rises.Count - 1] - rises[0]) / (rises.Count - 1) : -1f;
        Check("door opens and closes every 3 s", Mathf.Abs(period - 3f) < 0.06f, "period=" + period.ToString("0.000") + " openings=" + rises.Count);
        Check("door cycles with no input", rises.Count >= 3);
        Check("doors far from the player cycle too", farMax - farMin > 0.9f, farMin.ToString("0.00") + ".." + farMax.ToString("0.00"));
        Check("no stop or Space state", !stage.IsWaitingAtDoor && string.IsNullOrEmpty(stage.ActiveDoorId));

        yield return WaitDoor(() => door.Openness < 0.02f);
        Physics.SyncTransforms();
        Vector3 chest = player.position + Vector3.up * 1.2f + player.right * 0.2f;  // 扉の継ぎ目を避けた位置
        bool hitClosed =Physics.Raycast(chest, player.forward, out RaycastHit closedHit, 3f) && closedHit.collider.transform.IsChildOf(door.transform);
        Check("closed door blocks the opening", hitClosed);
        yield return WaitDoor(() => door.Openness > 0.98f);
        Physics.SyncTransforms();
        chest = player.position + Vector3.up * 1.2f + player.right * 0.2f;
        bool hitOpen =Physics.Raycast(chest, player.forward, out RaycastHit openHit, 3f) && openHit.collider.transform.IsChildOf(door.transform);
        Check("open door leaves the opening clear", !hitOpen);

        yield return WaitDoor(() => door.Openness < 0.02f);
        runner.forwardSpeed = bridge.walkSpeed;
        float farthestWhileShut = float.NegativeInfinity;
        while (door.Openness < 0.25f && state.State == GamePlayState.Playing)
        {
            KeepClean();
            farthestWhileShut = Mathf.Max(farthestWhileShut, PlayerZ);
            Sample();
            yield return null;
        }
        Check("player cannot pass a shut door", farthestWhileShut < leafZ - 0.1f, "z=" + farthestWhileShut.ToString("0.00") + " leaf=" + leafZ.ToString("0.00"));
        yield return Drive(Default, () => stage.DoorsPassed >= 1 || state.State != GamePlayState.Playing, 20f);
        Check("player walks through once it opens", stage.DoorsPassed == 1 && PlayerZ > leafZ, "z=" + PlayerZ.ToString("0.00"));
        CheckCommon("cycle");

        // 戸口に立ったままでも扉に挟まれないことを確かめる。
        yield return Fresh();
        trace = new Trace();
        door = Visual("door_intro");
        state.BeginPlaying();
        autoTurn = false;
        yield return Drive(Default, () => Mathf.Abs(PlayerZ - leafZ) < 0.12f || state.State != GamePlayState.Playing, 60f);
        runner.forwardSpeed = 0f;
        float lowest = door.Openness, held = stage.ElapsedSeconds;
        while (stage.ElapsedSeconds - held < 5f && state.State == GamePlayState.Playing)
        {
            KeepClean();
            lowest = Mathf.Min(lowest, door.Openness);
            Sample();
            yield return null;
        }
        Check("door waits for someone in the doorway", lowest > 0.3f, "lowest=" + lowest.ToString("0.00"));
        CheckCommon("doorway");
        runner.forwardSpeed = bridge.walkSpeed;
        yield return Drive(Default, () => PlayerZ > leafZ + 1.2f, 20f);
        float closedAfter = float.PositiveInfinity, waited = 0f;
        while (waited < 3f) { closedAfter = Mathf.Min(closedAfter, door.Openness); waited += Time.deltaTime; KeepClean(); yield return null; }
        Check("door closes again after they leave", closedAfter < 0.02f, "lowest=" + closedAfter.ToString("0.00"));
        autoTurn = true;
    }

    // 実際の入力の早さに合わせ、通路の中心から少し外して旋回する。
    IEnumerator SloppyWalk()
    {
        string[][] plans = { new[] { "right", "left", "left" }, new[] { "left", "right", "right" } };
        foreach (float lead in new[] { -0.9f, -0.4f, 1.0f })
            foreach (string[] plan in plans)
            {
                string name = "sloppy lead " + lead + " " + string.Join("", plan.Select(s => s.Substring(0, 1).ToUpper()));
                yield return Fresh();
                trace = new Trace();
                turnLead = lead;
                state.BeginPlaying();
                yield return Drive(plan, () => state.State != GamePlayState.Playing, 150f);
                turnLead = 0.42f;
                Vector3 at = stage.transform.InverseTransformPoint(player.position);
                Check(name + " cleared", state.State == GamePlayState.Clear,
                    "state=" + state.State + " at (" + at.x.ToString("0.0") + "," + at.z.ToString("0.0") + ") route=" + stage.CurrentRoute.id + " d=" + stage.RouteDistance.ToString("0.0") +
                    " history=" + stage.RouteHistory + " doors=" + stage.DoorsPassed + " refillStops=" + stage.RefillsPerformed + " waypoint=" + waypoint + "/" + (path != null ? path.Count : 0));
            }
    }

    // 扉が閉じかけた瞬間に着いても、次の周期で通過できるか確かめる。
    IEnumerator LateArrival()
    {
        foreach (float closingAt in new[] { 0.9f, 0.6f, 0.35f, 0.15f })
        {
            yield return Fresh();
            trace = new Trace();
            HospitalDoorVisual door = Visual("door_intro");
            float leafZ = stage.transform.InverseTransformPoint(door.leftLeaf.position).z;
            state.BeginPlaying();
            autoTurn = false;
            yield return Drive(Default, () => PlayerZ >= leafZ - 0.75f, 60f);
            runner.forwardSpeed = 0f;
            yield return WaitDoor(() => door.Openness > 0.98f);
            yield return WaitDoor(() => door.Openness <= closingAt);
            runner.forwardSpeed = bridge.walkSpeed;
            float start = stage.ElapsedSeconds;
            yield return Drive(Default, () => stage.DoorsPassed >= 1 || stage.ElapsedSeconds - start > 12f, 30f);
            Check("arriving as the door closes (" + closingAt + ") still gets through", stage.DoorsPassed == 1,
                (stage.ElapsedSeconds - start).ToString("0.0") + " s, open=" + door.Openness.ToString("0.00"));
            CheckCommon("late " + closingAt);
            autoTurn = true;
        }
    }

    IEnumerator GuideSwitch()
    {
        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        Text guide = bridge.guideText;
        bool seenWhileOff = false;
        yield return Drive(Default, () =>
        {
            seenWhileOff |= guide.gameObject.activeInHierarchy;
            return stage.PreviewChoice != null;
        }, 60f);
        yield return null;
        seenWhileOff |= guide.gameObject.activeInHierarchy;
        Check("guide stays hidden by default", !bridge.showStageGuide && !seenWhileOff);

        autoTurn = false;
        bridge.showStageGuide = true;
        yield return null;
        yield return null;
        Check("guide returns when switched on", guide.gameObject.activeInHierarchy && guide.text.Contains("A:"), guide.text.Replace("\n", " / "));
        bridge.showStageGuide = false;
        yield return null;
        yield return null;
        Check("guide hides when switched off", !guide.gameObject.activeInHierarchy);
        autoTurn = true;
    }

    IEnumerator WaitDoor(System.Func<bool> condition)
    {
        float limit = 0f;
        while (!condition() && limit < 40f && state.State == GamePlayState.Playing)
        {
            KeepClean();
            limit += Time.deltaTime;
            yield return null;
        }
    }

    IEnumerator PauseMidDoor()
    {
        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        yield return Drive(Default, IntroDoorMoving, 120f);

        var visual = Visual("door_intro");
        yield return null;
        float openness = visual.Openness;
        state.TogglePause();
        yield return null;
        Vector3 position = player.position;
        float distance = stage.RouteDistance, spilled = water.CurrentWater, playTime = state.PlayTimeSeconds;

        for (int i = 0; i < 40; i++) yield return null;

        Check("pause stage paused", stage.IsPaused && !stage.IsRunning, "timeScale=" + Time.timeScale);
        Check("pause door frozen", Mathf.Abs(visual.Openness - openness) < 0.2f, openness + " -> " + visual.Openness);
        Check("pause player frozen", (player.position - position).sqrMagnitude < 1e-8f && Mathf.Approximately(stage.RouteDistance, distance));
        Check("pause water and timer frozen", Mathf.Approximately(water.CurrentWater, spilled) && Mathf.Approximately(state.PlayTimeSeconds, playTime));

        float frozen = visual.Openness;
        for (int i = 0; i < 20; i++) yield return null;
        Check("pause door stays frozen", Mathf.Approximately(visual.Openness, frozen));

        state.TogglePause();
        Time.timeScale = speed;
        yield return Drive(Default, () => stage.DoorsPassed >= 1, 60f);
        Check("pause resumes and passes door", stage.DoorsPassed == 1, "doors=" + stage.DoorsPassed);
        CheckCommon("pause");
    }

    IEnumerator RetryMidDoor()
    {
        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        yield return Drive(Default, IntroDoorMoving, 120f);
        yield return null;
        yield return null;
        state.RestartScene();
        yield return WaitForScene(SceneName);
        Bind();
        CheckClean("retry mid-door");
    }

    IEnumerator WaterOutAtDoor()
    {
        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        yield return Drive(Default, IntroDoorMoving, 120f);
        var visual = Visual("door_intro");
        water.Decrease(water.CurrentWater + 1f, 0f);
        yield return null;
        yield return null;
        Vector3 position = player.position;
        float openness = visual.Openness, distance = stage.RouteDistance;

        for (int i = 0; i < 30; i++) yield return null;

        Check("water-out game over", state.State == GamePlayState.GameOver, "state=" + state.State);
        Check("water-out game over ui", FindObjectOfType<GameOverPresenter>(true).gameOverUI.gameObject.activeInHierarchy);
        Check("water-out no clear result", !FindObjectOfType<GameResultPresenter>(true).ResultCommitted);
        Check("water-out player stopped", (player.position - position).sqrMagnitude < 1e-8f && Mathf.Approximately(distance, stage.RouteDistance));
        Check("water-out door stopped", Mathf.Approximately(openness, visual.Openness));
        Check("water-out stage stopped", !stage.HasStarted && !stage.IsRunning);
        Check("water-out cue audio stopped", stage.warningAudioSource == null || !stage.warningAudioSource.isPlaying);
        state.RestartScene();
        yield return WaitForScene(SceneName);
        Bind();
        CheckClean("retry after water-out");
    }

    void PlaceAt(Vector3 local)
    {
        var controller = player.GetComponent<CharacterController>();
        controller.enabled = false;
        player.position = stage.transform.TransformPoint(local) + stage.transform.up * bridge.playerRootHeight;
        controller.enabled = true;
    }

    IEnumerator RefillNeedsDispenser()
    {
        Vector3 service = new Vector3(18f, 0f, 63.5f);
        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        autoTurn = false;
        runner.forwardSpeed = 0f;
        water.Decrease(water.MaxWater * 0.5f, 0f);

        PlaceAt(new Vector3(18f, 0f, 60f));
        for (int i = 0; i < 20; i++) { KeepClean(); yield return null; }
        Check("no refill 3.5 m from the dispenser", stage.RefillRemaining <= 0f && stage.RefillsPerformed == 0 && !runner.IsHeld);
        var spot = GameObject.Find("DispenserSpotlight");
        Check("dispenser spotlight is on", spot != null && spot.GetComponent<Light>().isActiveAndEnabled);

        float before = water.CurrentWater;
        Quaternion heading = player.rotation;
        PlaceAt(service + Vector3.left * 2f);
        yield return null;
        Check("player is held while walked over", runner.IsHeld);
        yield return WaitDoor(() => stage.RefillRemaining > 0f);
        Vector3 at = stage.transform.InverseTransformPoint(player.position);
        Check("walked in front of the dispenser", Mathf.Abs(at.x - service.x) < 0.02f && Mathf.Abs(at.z - service.z) < 0.02f, at.ToString("F2"));
        Check("facing the dispenser", Vector3.Angle(player.forward, stage.transform.forward) < 1f, player.forward.ToString("F2"));
        Check("player held while refilling", runner.IsHeld);
        float limit = 0f;
        while (stage.RefillRemaining > 0f && limit < 10f) { KeepClean(); limit += Time.deltaTime; yield return null; }
        yield return null;
        Check("refill gives 30%", Mathf.Abs(water.CurrentWater - before - water.PercentToUnits(30f)) < 1f, "gained " + (water.CurrentWater - before).ToString("0.0"));
        limit = 0f;
        while (runner.IsHeld && limit < 5f) { KeepClean(); limit += Time.deltaTime; yield return null; }
        Check("refill releases the player", !runner.IsHeld);
        Check("heading is restored after the refill", Quaternion.Angle(player.rotation, heading) < 1f);

        for (int i = 0; i < 20; i++) { KeepClean(); yield return null; }
        Check("refill only once", stage.RefillsPerformed == 1 && bridge.RefillCount == 1 && stage.RefillRemaining <= 0f, "stops=" + stage.RefillsPerformed);

        // 満水時は素通りし、後の補給機会を残す。
        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        autoTurn = false;
        runner.forwardSpeed = 0f;
        PlaceAt(service);
        for (int i = 0; i < 20; i++) { KeepClean(); yield return null; }
        Check("full cup does not stop at the dispenser", stage.RefillRemaining <= 0f && stage.RefillsPerformed == 0 && !runner.IsHeld);
        water.Decrease(30f, 0f);
        yield return WaitDoor(() => stage.RefillRemaining > 0f);
        Check("refill still available after spilling", stage.RefillRemaining > 0f);
        autoTurn = true;
    }

    IEnumerator RefillThenRetry()
    {
        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        string[] plan = { "right", "left", "left" };
        water.Decrease(water.MaxWater * 0.5f, 0f);
        yield return Drive(plan, () => stage.RefillRemaining > 0f, 400f);
        Check("refill reached", stage.RefillRemaining > 0f, "route=" + stage.CurrentRoute.id + " d=" + stage.RouteDistance);

        water.Decrease(Mathf.Max(0f, water.CurrentWater - water.MaxWater * 0.5f), 0f);
        float before = water.CurrentWater;
        Vector3 position = player.position;
        float start = stage.ElapsedSeconds;
        bool moved = false;
        while (stage.RefillRemaining > 0f && state.State == GamePlayState.Playing)
        {
            KeepClean();
            if ((player.position - position).sqrMagnitude > 1e-6f) moved = true;
            yield return null;
        }
        Check("refill held still", !moved);
        Check("refill hold time", Mathf.Abs(stage.ElapsedSeconds - start - 2f) < 0.35f, (stage.ElapsedSeconds - start).ToString("0.00") + " s");
        float gained = water.CurrentWater - before;
        Check("refill amount 30%", Mathf.Abs(gained - water.PercentToUnits(30f)) < water.PercentToUnits(4f), "gained=" + gained + " of " + water.MaxWater);
        Check("refill counted once", bridge.RefillCount == 1 && stage.RefillsPerformed == 1, "bridge=" + bridge.RefillCount);

        float afterRefill = water.CurrentWater;
        yield return Drive(plan, () => stage.RouteDistance > stage.Definition.refill.distanceAlongRoute + 2f || state.State != GamePlayState.Playing, 60f);
        Check("refill not repeated", bridge.RefillCount == 1 && water.CurrentWater <= afterRefill + 0.01f, "water=" + water.CurrentWater);

        state.RestartScene();
        yield return WaitForScene(SceneName);
        Bind();
        CheckClean("retry after refill");
    }

    System.Action frameHook;

    IEnumerator CounterTilt()
    {
        string[] plan = { "left", "right", "right" };
        System.Func<bool> pastCart = () => (stage.CurrentRoute.id == "choice1_left" && stage.RouteDistance >= 11f) || state.State != GamePlayState.Playing;
        PropertyInfo tilt = typeof(ImuCalibration).GetProperty("CalibratedTilt");

        // 台車に押される向きと逆にカップを傾け、水をほとんどこぼさず通れるか確かめる。
        yield return Fresh();
        trace = new Trace();
        calibration.enabled = false;
        state.BeginPlaying();
        frameHook = () => tilt.SetValue(calibration, -bridge.ExternalTilt);
        yield return Drive(plan, pastCart, 120f);
        frameHook = null;
        float countered = water.TotalSpilled;
        Check("counter tilt stops the spill", countered < 1f, "lost=" + countered.ToString("0.00"));

        // 同じ経路で台車に押される向きに傾け、逆向きに傾けたときより多くこぼれるか比べる。
        yield return Fresh();
        trace = new Trace();
        calibration.enabled = false;
        state.BeginPlaying();
        frameHook = () => tilt.SetValue(calibration, bridge.ExternalTilt);
        yield return Drive(plan, pastCart, 120f);
        frameHook = null;
        Check("same-direction tilt spills more", water.TotalSpilled > countered + 0.5f, "lost=" + water.TotalSpilled.ToString("0.00"));
    }

    IEnumerator StallThroughDoor()
    {
        yield return Fresh();
        trace = new Trace { stall = true };
        state.BeginPlaying();
        yield return Drive(Default, () => stage.DoorsPassed >= 1, 120f);
        Check("stall still passes the door", stage.DoorsPassed == 1);
        CheckCommon("stall");
        Write("INFO stall max dt=" + trace.maxDt.ToString("0.000"));
    }

    IEnumerator TitleRoundTrip()
    {
        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        yield return Drive(Default, IntroDoorMoving, 120f);
        state.ReturnToTitle();
        yield return WaitForScene("Title");
        for (int i = 0; i < 5; i++) yield return null;

        Check("title scene alone", SceneManager.sceneCount == 1 && SceneManager.GetActiveScene().name == "Title");
        Check("title no stage left", FindObjectsOfType<HospitalStage>(true).Length == 0 && FindObjectsOfType<GameStateManager>(true).Length == 0);
        Check("title audio listener single", FindObjectsOfType<AudioListener>(true).Length == 1);
        Check("title timescale", Mathf.Approximately(Time.timeScale, 1f));
        Check("title msaa restored", QualitySettings.antiAliasing == 0, "aa=" + QualitySettings.antiAliasing);
        Check("title no hospital audio", FindObjectsOfType<AudioSource>().All(a => !a.isPlaying || a.gameObject.scene.name == "Title"));

        var title = FindObjectOfType<TitleScreenController>(true);
        Check("title hospital button wired", title != null && title.hospitalButton != null && title.hospitalSceneName == SceneName);
        title.hospitalButton.onClick.Invoke();
        yield return WaitForScene(SceneName);
        Bind();
        CheckClean("title to hospital");
        state.ReturnToTitle();
        yield return WaitForScene("Title");
    }

    static string ShotDir => Path.Combine(Application.dataPath, "..", "QualityCaptures", "hospital");

    IEnumerator Shots()
    {
        Directory.CreateDirectory(ShotDir);
        Write("INFO game view " + Screen.width + "x" + Screen.height);

        string[] plan = { "right", "left", "left" };
        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        yield return Perf("hospital_entrance", plan);
        yield return Drive(plan, () => stage.RouteDistance >= 5f && Visual("door_intro").Openness < 0.02f, 120f);
        yield return Shot("door_closed_waiting");
        yield return Drive(plan, () => stage.RouteDistance >= 5f && Visual("door_intro").Openness > 0.98f, 60f);
        yield return Shot("door_open_go");
        yield return Drive(plan, () => stage.CurrentRoute.id == "choice1_right" && stage.RouteDistance >= 10f, 120f);
        yield return Shot("waiting_hall");
        yield return Perf("hospital_waiting_hall", plan);
        yield return Drive(plan, () => stage.CurrentRoute.id == "choice2_left" && stage.RouteDistance >= 12f, 200f);
        yield return Shot("quiet_waiting");
        yield return Drive(plan, () => stage.RefillRemaining > 0f, 200f);
        yield return Shot("family_lounge_refill");
        yield return Perf("hospital_lounge", plan);

        plan = new[] { "left", "right", "right" };
        yield return Fresh();
        trace = new Trace();
        state.BeginPlaying();
        yield return Drive(plan, () => stage.CurrentRoute.id == "choice1_left" && stage.RouteDistance >= 7.6f, 120f);
        yield return Shot("cart_crossing");
        yield return Drive(plan, () => stage.CurrentRoute.id == "choice2_right" && stage.RouteDistance >= 6f && Visual("door_choice").Openness > 0.98f, 200f);
        yield return Shot("door_choice_open");

        // 同じカメラ設定で家ステージも計測する。
        Time.timeScale = 1f;
        SceneManager.LoadScene("CorridorHomeChoices_Gameplay_Quality");
        yield return WaitForScene("CorridorHomeChoices_Gameplay_Quality");
        FindObjectOfType<GameStateManager>().BeginPlaying();
        float t = 0f;
        while (t < 2.2f) { t += Time.deltaTime; yield return null; }
        yield return Shot("stage1_corridor");
        yield return Perf("stage1_corridor", null);
        Time.timeScale = 1f;
    }

    IEnumerator Shot(string name)
    {
        float previous = Time.timeScale;
        Time.timeScale = 0f;
        yield return null;
        ScreenCapture.CaptureScreenshot(Path.Combine(ShotDir, name + ".png"));
        yield return null;
        yield return null;
        yield return null;
        Time.timeScale = previous;
        Write("SHOT " + name);
    }

    IEnumerator Perf(string name, string[] plan)
    {
        float previous = Time.timeScale;
        Time.timeScale = 1f;
        var times = new List<float>();
        long batches = 0, setPass = 0, tris = 0;
        float elapsed = 0f;
        while (elapsed < 5f)
        {
            if (plan != null && state != null && state.State == GamePlayState.Playing)
            {
                if (autoTurn) AutoTurn(plan);
            }
            times.Add(Time.unscaledDeltaTime);
            batches += UnityEditor.UnityStats.batches;
            setPass += UnityEditor.UnityStats.setPassCalls;
            tris += UnityEditor.UnityStats.triangles;
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
        Time.timeScale = previous;
        times.Sort();
        float mean = times.Sum() / times.Count;
        float p95 = times[Mathf.Clamp(Mathf.FloorToInt(times.Count * 0.95f), 0, times.Count - 1)];
        Write("PERF " + name + " fps=" + (1f / mean).ToString("0.0") + " p95ms=" + (p95 * 1000f).ToString("0.0") +
              " batches=" + (batches / times.Count) + " setPass=" + (setPass / times.Count) + " tris=" + (tris / times.Count));
    }

    static readonly string[] Default = { "right", "left", "right" };

    static string Side(int mask, int bit) => (mask & (1 << bit)) != 0 ? "left" : "right";

    IEnumerator Fresh()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneName);
        yield return WaitForScene(SceneName);
        Bind();
        path = null;
        yield return null;
        Time.timeScale = speed;
    }

    IEnumerator WaitForScene(string name)
    {
        yield return null;
        while (SceneManager.GetActiveScene().name != name || !SceneManager.GetActiveScene().isLoaded) yield return null;
        yield return null;
        yield return null;
    }

    void Bind()
    {
        state = FindObjectOfType<GameStateManager>();
        stage = FindObjectOfType<HospitalStage>();
        bridge = FindObjectOfType<HospitalGameBridge>();
        water = FindObjectOfType<WaterSystem>();
        disturbance = FindObjectOfType<CupDisturbanceSystem>();
        calibration = FindObjectOfType<ImuCalibration>();
        player = bridge.player;
        runner = FindObjectOfType<AutoRunner90TurnController>();
        if (startOpenness == null) startOpenness = stage.doorVisuals.ToDictionary(v => v.doorId, v => v.Openness);

        water.OnWaterLost += (amount, continuous) =>
        {
            if (trace == null) return;
            if (continuous) trace.flowLoss += amount; else trace.burstLoss += amount;
        };
        water.OnWaterAdded += amount =>
        {
            if (trace == null) return;
            trace.added += amount;
            trace.addedEvents++;
            trace.refills++;
        };
        disturbance.OnDisturbanceStart += () => { if (trace != null) trace.challengeStarts++; };
    }

    bool autoTurn = true;
    float turnLead = 0.42f;

    // A/D 入力と同じ90度旋回で検証用の経路をたどる。
    void AutoTurn(string[] plan)
    {
        if (path == null) path = BuildPath(plan);
        if (runner.IsTurning || runner.IsHeld || waypoint >= path.Count - 1) return;

        Vector3 local = stage.transform.InverseTransformPoint(player.position);
        local.y = 0f;
        Vector3 forward = stage.transform.InverseTransformDirection(player.forward);
        forward.y = 0f;
        Vector3 corner = path[waypoint], next = (path[waypoint + 1] - corner).normalized;
        float along = Vector3.Dot(corner - local, forward.normalized);
        if (along > turnLead) return;

        float angle = Vector3.SignedAngle(forward, next, Vector3.up);
        // クールダウン中に入力が消えないよう、曲がれるまで経由点を保持する。
        if (Mathf.Abs(angle) >= 10f && runner.TurnCooldownRemaining > 0f) return;
        waypoint++;
        if (Mathf.Abs(angle) < 10f) return;
        runner.RequestTurn(Mathf.Sign(angle) * 90f);
        trace.turns++;
    }

    // 斜めの区間も90度ずつ旋回してたどれるよう、直角の経由点に展開する。
    List<Vector3> BuildPath(string[] plan)
    {
        HospitalDefinition definition = stage.Definition;
        var points = new List<Vector3>();
        foreach (HospitalSequenceStep step in definition.sequence)
        {
            string id = step.id;
            if (step.kind == "choice")
            {
                HospitalChoice choice = definition.Choice(step.id);
                int index = System.Array.FindIndex(definition.choices, c => c.id == choice.id);
                id = plan[index] == "left" ? choice.leftRoute : choice.rightRoute;
            }
            foreach (HospitalPoint p in definition.Route(id).points)
                if (points.Count == 0 || (points[points.Count - 1] - p.Value).sqrMagnitude > 0.0004f) points.Add(p.Value);
        }

        var square = new List<Vector3> { points[0] };
        for (int i = 1; i < points.Count; i++)
        {
            Vector3 a = square[square.Count - 1], b = points[i];
            if (Mathf.Abs(a.x - b.x) > 0.02f && Mathf.Abs(a.z - b.z) > 0.02f)
            {
                Vector3 first = new Vector3(b.x, a.y, a.z), second = new Vector3(a.x, a.y, b.z);
                if (Clear(a, first) && Clear(first, b)) square.Add(first);
                else if (Clear(a, second) && Clear(second, b)) square.Add(second);
                else
                {
                    float middle = (a.x + b.x) * 0.5f;
                    square.Add(new Vector3(middle, a.y, a.z));
                    square.Add(new Vector3(middle, a.y, b.z));
                }
            }
            square.Add(b);
        }

        var corners = new List<Vector3>();
        for (int i = 1; i < square.Count - 1; i++)
            if (Vector3.Angle(square[i] - square[i - 1], square[i + 1] - square[i]) > 5f) corners.Add(square[i]);
        corners.Add(square[square.Count - 1]);
        waypoint = 0;
        return corners;
    }

    bool Clear(Vector3 a, Vector3 b)
    {
        float length = Vector3.Distance(a, b);
        for (float s = 0f; s <= length; s += 0.25f)
        {
            Vector3 p = stage.transform.TransformPoint(Vector3.Lerp(a, b, s / Mathf.Max(length, 0.001f)));
            if (Physics.CheckCapsule(p + Vector3.up * 0.32f, p + Vector3.up * 1.7f, 0.27f, ~0, QueryTriggerInteraction.Ignore)) return false;
        }
        return true;
    }

    IEnumerator Drive(string[] plan, System.Func<bool> stop, float limitSeconds)
    {
        float elapsed = 0f;
        while (!stop() && elapsed < limitSeconds)
        {
            if (state.State == GamePlayState.Playing)
            {
                if (!Mathf.Approximately(Time.timeScale, speed)) Time.timeScale = speed;
                if (autoTurn) AutoTurn(plan);
                frameHook?.Invoke();
                KeepClean();
                Sample();
                if (trace.stall && stage.CurrentRoute.id == "welcome" && stage.RouteDistance >= 5f && Time.frameCount % 20 == 0)
                    Thread.Sleep(220);
            }
            elapsed += Time.unscaledDeltaTime * Mathf.Max(1f, Time.timeScale);
            yield return null;
        }
        Sample();
    }

    bool keepClean = true;
    public static string[] playtestProfiles = { "average" };
    public static int playtestRunsPerProfile = 3;
    /// <summary>自動歩行では台車や扉を避けないため、操作による水量差を測る際は衝突時の減水を無効にする。</summary>
    public static bool playtestNoHazards = true;

    // 仮想の手の設定と経路を変え、各試行の残量・こぼした量・補給量を記録する。
    IEnumerator Playtest()
    {
        int run = 0;
        foreach (string profile in playtestProfiles)
            for (int r = 0; r < playtestRunsPerProfile; r++, run++)
            {
                int seed = 2000 + run * 7;
                int mask = (run * 3) % 8;
                string[] plan = { Side(mask, 0), Side(mask, 1), Side(mask, 2) };
                VirtualHandImuProvider.ArmForNextScene(VirtualHandImuProvider.ByName(profile), seed);
                yield return Fresh();
                if (playtestNoHazards) bridge.hitSpillPercent = bridge.doorHitSpillPercent = bridge.bumpSpillPercent = 0f;
                Random.InitState(seed);
                var recorder = new PlaytestRecorder(water, FindObjectOfType<CupCorrectionJudge>());
                trace = new Trace();
                autoTurn = true;
                keepClean = false;
                state.BeginPlaying();
                yield return Drive(plan, () => state.State != GamePlayState.Playing, 400f);
                keepClean = true;
                Time.timeScale = 1f;
                for (int i = 0; i < 5; i++) yield return null;
                Write(recorder.Report("hospital:" + string.Join("", plan.Select(x => x.Substring(0, 1).ToUpper())), profile, seed, state));
            }
    }

    void KeepClean()
    {
        if (!keepClean) return;
        if (disturbance == null || !disturbance.IsActive) return;
        if (!string.IsNullOrEmpty(stage.ActiveDoorId) || stage.RefillRemaining > 0f || stage.ActiveEncounter != null)
            trace.challengesDuringEvents++;
        disturbance.EndCurrent();
    }

    void Sample()
    {
        if (trace == null || !stage.IsReady) return;
        trace.maxDt = Mathf.Max(trace.maxDt, Time.deltaTime);
        trace.peakExternal = Mathf.Max(trace.peakExternal, bridge.ExternalTilt.magnitude);

        foreach (HospitalDoor door in stage.Definition.doors)
        {
            if (door.routeId != stage.CurrentRoute.id) continue;
            if (Mathf.Abs(stage.RouteDistance - door.planeDistanceAlongRoute) >= BodyRadius) continue;
            if (Visual(door.id).Openness < 0.2f) trace.closedPanelFrames++;
        }

        Physics.SyncTransforms();
        float feetY = player.position.y - bridge.playerRootHeight;
        Vector3 bottom = new Vector3(player.position.x, feetY + BodyRadius + 0.05f, player.position.z);
        Vector3 top = new Vector3(player.position.x, feetY + 1.7f, player.position.z);
        foreach (Collider hit in Physics.OverlapCapsule(bottom, top, BodyRadius - 0.04f, ~0, QueryTriggerInteraction.Ignore))
            if (!hit.transform.IsChildOf(player)) trace.overlaps.Add(hit.name);

        Transform carts = stage.transform.Find("Hospital runtime carts");
        if (carts != null && stage.ActiveEncounter != null)
            foreach (Transform cart in carts)
            {
                Vector3 delta = cart.position - player.position;
                delta.y = 0f;
                trace.minCartDistance = Mathf.Min(trace.minCartDistance, delta.magnitude);
            }
    }

    HospitalDoorVisual Visual(string id) => stage.doorVisuals.First(v => v.doorId == id);

    void CheckCommon(string name)
    {
        Check(name + " no panel contact", trace.closedPanelFrames == 0, "frames=" + trace.closedPanelFrames);
        Check(name + " no wall or furniture overlap", trace.overlaps.Count == 0, string.Join(",", trace.overlaps.Take(8)));
        Check(name + " no challenge during door/cart/refill", trace.challengesDuringEvents == 0, "starts=" + trace.challengeStarts);
        Write("INFO " + name + " maxDt=" + trace.maxDt.ToString("0.000") + " peakTilt=" + trace.peakExternal.ToString("0.0") +
              " flowLoss=" + trace.flowLoss.ToString("0.0") + " minCart=" + trace.minCartDistance.ToString("0.00"));
    }

    void CheckClean(string name)
    {
        Check(name + " state waiting", state.State == GamePlayState.WaitingToStart, state.State.ToString());
        Check(name + " stage reset", !stage.HasStarted && stage.RouteDistance == 0f && stage.DoorsPassed == 0 && stage.CompletedChoices == 0 && stage.RefillsPerformed == 0 && stage.RouteHistory.Split('/').Length == 1 && string.IsNullOrEmpty(stage.ActiveDoorId));
        Check(name + " doors back at start of cycle", stage.doorVisuals.All(v => Mathf.Abs(v.Openness - startOpenness[v.doorId]) < 0.001f),
            string.Join(" ", stage.doorVisuals.Select(v => v.doorId + "=" + v.Openness.ToString("0.000"))));
        Check(name + " water full", Mathf.Approximately(water.CurrentWater, water.MaxWater) && water.TotalSpilled == 0f, water.CurrentWater + "/" + water.MaxWater);
        Check(name + " refill count zero", bridge.RefillCount == 0);
        Check(name + " tilt zero", bridge.ExternalTilt.sqrMagnitude < 0.0001f);
        Check(name + " timescale", Mathf.Approximately(Time.timeScale, 1f));
        Check(name + " hospital speed 2.5", Mathf.Approximately(bridge.walkSpeed, 2.5f) && stage.MaximumFairSpeed >= 2.49f, "max=" + stage.MaximumFairSpeed.ToString("0.00"));
        Check(name + " single rig", FindObjectsOfType<Camera>(true).Length == 1 && FindObjectsOfType<AudioListener>(true).Length == 1 &&
              FindObjectsOfType<EventSystem>(true).Length == 1 && FindObjectsOfType<GameStateManager>(true).Length == 1 && FindObjectsOfType<HospitalStage>(true).Length == 1);
    }
}

#endif
