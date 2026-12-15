using CorridorHospital;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

// 台車と壁にはさまれたとき、壁を通り抜けないかを再生モードで検証する。
public class CartWallVerifier : MonoBehaviour
{
    public static string LogPath => Path.Combine(Application.dataPath, "..", "Temp", "cart_wall_verify.log");
    const string Scene = "CorridorHospital_Gameplay";

    public static void Run()
    {
        var go = new GameObject("CartWallVerifier");
        DontDestroyOnLoad(go);
        go.AddComponent<CartWallVerifier>();
    }

    StreamWriter log;
    int passed, failed, loads;

    void Start()
    {
        File.WriteAllText(LogPath, "");
        log = new StreamWriter(LogPath, true) { AutoFlush = true };
        SceneManager.sceneLoaded += DropDevice;
        StartCoroutine(RunAll());
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= DropDevice;
        log?.Dispose();
    }

    // 実機なしで検証するため、シーンの読み込み直後にカップの入力元を外す。
    void DropDevice(Scene loaded, LoadSceneMode mode)
    {
        loads++;
        foreach (GameObject root in loaded.GetRootGameObjects())
            foreach (ImuCalibration c in root.GetComponentsInChildren<ImuCalibration>(true))
                c.SetProviderSource(null);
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
        int before = loads;
        Time.timeScale = 1f;
        SceneManager.LoadScene(Scene);
        while (loads == before || SceneManager.GetActiveScene().name != Scene) yield return null;
        yield return null;
        yield return null;

        var state = FindObjectOfType<GameStateManager>();
        var bridge = FindObjectOfType<HospitalGameBridge>();
        var disturbance = FindObjectOfType<CupDisturbanceSystem>();
        for (float t = 0f; state.State != GamePlayState.Playing && t < 8f; t += Time.unscaledDeltaTime)
        {
            state.BeginPlaying();
            if (state.State != GamePlayState.Playing) state.BeginAfterCountdown();
            yield return null;
        }
        Check("run started", state.State == GamePlayState.Playing, state.State.ToString());
        if (state.State != GamePlayState.Playing) { Finish(); yield break; }
        if (disturbance != null) disturbance.SetSuppressed(true);
        bridge.bumpPenalty = false;
        bridge.doorContactPenalty = false;
        var water = FindObjectOfType<WaterSystem>();
        var runner = FindObjectOfType<AutoRunner90TurnController>();
        var controller = bridge.player.GetComponent<CharacterController>();
        Transform player = bridge.player;

        FieldInfo listField = typeof(HospitalStage).GetField("actorColliders", BindingFlags.NonPublic | BindingFlags.Instance);
        var carts = (List<Collider>)listField.GetValue(bridge.stage);
        var cartGo = new GameObject("Test cart");
        var box = cartGo.AddComponent<BoxCollider>();
        box.size = new Vector3(0.62f, 1.0f, 0.9f);
        var body = cartGo.AddComponent<Rigidbody>();
        body.isKinematic = true; body.useGravity = false;
        carts.Add(box);

        var spots = FindWallSpots(bridge, controller);
        Write("INFO wall spots found: " + spots.Count);
        Check("found wall spots", spots.Count > 0);

        if (spots.Count > 4) spots.RemoveRange(4, spots.Count - 4);
        float[] angles = { 0f, 30f, 60f };
        // 高速ケースではフレーム落ち相当の移動幅も試す。
        float[] speeds = { 2f, 4f, 20f };
        string[] modes = { "through", "pin" };
        int caseIndex = 0;
        foreach (WallSpot spot in spots)
        foreach (string mode in modes)
        foreach (float angle in angles)
        foreach (float speed in speeds)
        {
            caseIndex++;
            if (water != null) water.Increase(water.MaxWater);
            if (runner != null) runner.forwardSpeed = 0f;
            controller.enabled = false;
            float radius = controller.radius * Mathf.Max(Mathf.Abs(player.lossyScale.x), Mathf.Abs(player.lossyScale.z));
            Vector3 start = spot.wallPoint + spot.normal * (radius + controller.skinWidth + 0.03f);
            start.y = spot.playerY;
            player.position = start;
            player.rotation = Quaternion.LookRotation(Vector3.Cross(Vector3.up, spot.normal), Vector3.up);
            controller.enabled = true;
            bridge.ResetWallGuard();
            Physics.SyncTransforms();
            yield return null;

            Vector3 dir = Quaternion.AngleAxis(angle, Vector3.up) * -spot.normal;
            Vector3 centre = player.TransformPoint(controller.center);
            Vector3 cartStart = new Vector3(centre.x, spot.playerY - 0.3f, centre.z) - dir * (1.2f + 0.45f);
            cartGo.transform.SetPositionAndRotation(cartStart, Quaternion.LookRotation(dir, Vector3.up));
            // 通過する台車と、壁の直前で止まる台車の両方を試す。
            float toWall = Vector3.Dot(centre - spot.wallPoint, spot.normal) / Mathf.Max(0.2f, Vector3.Dot(dir, -spot.normal));
            float travel = mode == "through" ? 1.2f + 0.45f + 0.9f + 0.6f : 1.2f + toWall - 0.05f / Mathf.Max(0.2f, Vector3.Dot(dir, -spot.normal));
            bool crossed = false;
            string where = "";
            Vector3 prev = player.TransformPoint(controller.center);
            float hold = mode == "pin" ? 2f : 0f;
            for (float d = 0f, held = 0f; d < travel || held < hold; )
            {
                if (d < travel) d = Mathf.Min(travel, d + speed * Time.deltaTime);
                else
                {
                    held += Time.deltaTime;
                    if (runner != null) runner.forwardSpeed = bridge.walkSpeed;
                }
                cartGo.transform.position = cartStart + dir * d;
                yield return null;
                Vector3 now = player.TransformPoint(controller.center);
                if (Crosses(spot.collider, prev, now)) { crossed = true; where = "d=" + d.ToString("0.00") + " held=" + held.ToString("0.00"); }
                prev = now;
                if (crossed || state.State != GamePlayState.Playing) break;
            }
            if (runner != null) runner.forwardSpeed = 0f;
            cartGo.transform.position = new Vector3(0f, -100f, 0f);
            yield return null;
            Vector3 after = player.TransformPoint(controller.center);
            if (!crossed && Crosses(spot.collider, prev, after)) { crossed = true; where = "after"; }
            Check("case " + caseIndex + " " + spot.name + " " + mode + " angle " + angle + " speed " + speed + ": player never passes the wall",
                !crossed, where);
            if (state.State != GamePlayState.Playing)
            {
                Write("ABORT run ended: " + state.State);
                Finish();
                yield break;
            }
        }
        // 台車以外で壁を通り抜けた場合も直前の位置に戻るか確認する。
        foreach (WallSpot spot in spots)
        {
            if (water != null) water.Increase(water.MaxWater);
            controller.enabled = false;
            float radius = controller.radius * Mathf.Max(Mathf.Abs(player.lossyScale.x), Mathf.Abs(player.lossyScale.z));
            Vector3 start = spot.wallPoint + spot.normal * (radius + controller.skinWidth + 0.03f);
            start.y = spot.playerY;
            player.position = start;
            controller.enabled = true;
            bridge.ResetWallGuard();
            Physics.SyncTransforms();
            yield return null;
            yield return null;
            int guardBefore = bridge.WallGuardCorrections;
            Vector3 from = player.TransformPoint(controller.center);
            // 壁の向こうへ意図的に移動させ、次の LateUpdate で押し戻されるか調べる。
            controller.enabled = false;
            player.position = spot.wallPoint - spot.normal * 0.6f + Vector3.up * (spot.playerY - spot.wallPoint.y);
            controller.enabled = true;
            yield return null;
            Vector3 to = player.TransformPoint(controller.center);
            Check("forced through " + spot.name + ": guard puts the player back", !Crosses(spot.collider, from, to) && bridge.WallGuardCorrections > guardBefore,
                "corrections " + guardBefore + " -> " + bridge.WallGuardCorrections);
        }

        carts.Remove(box);
        Destroy(cartGo);

        before = loads;
        SceneManager.LoadScene(Scene);
        while (loads == before || SceneManager.GetActiveScene().name != Scene) yield return null;
        yield return null;
        yield return null;
        state = FindObjectOfType<GameStateManager>();
        bridge = FindObjectOfType<HospitalGameBridge>();
        for (float t = 0f; state.State != GamePlayState.Playing && t < 8f; t += Time.unscaledDeltaTime)
        {
            state.BeginPlaying();
            if (state.State != GamePlayState.Playing) state.BeginAfterCountdown();
            yield return null;
        }
        var walkDisturbance = FindObjectOfType<CupDisturbanceSystem>();
        if (walkDisturbance != null) walkDisturbance.SetSuppressed(true);
        var walkWater = FindObjectOfType<WaterSystem>();
        float walked = 0f;
        for (; walked < 25f && state.State == GamePlayState.Playing; walked += Time.deltaTime)
        {
            if (walkWater != null) walkWater.Increase(walkWater.MaxWater);
            yield return null;
        }
        Check("normal walk (" + walked.ToString("0") + " s, real carts and doors): guard never fires", bridge.WallGuardCorrections == 0,
            "corrections " + bridge.WallGuardCorrections + " state " + state.State + " route " + bridge.stage.CurrentRoute.id + " @" + bridge.stage.RouteDistance.ToString("0.0"));
        Finish();
    }

    void Finish()
    {
        Write("SUMMARY passed=" + passed + " failed=" + failed);
        Write("DONE");
        Destroy(gameObject);
    }

    struct WallSpot { public string name; public Vector3 wallPoint, normal; public float playerY; public Collider collider; }

    static bool Crosses(Collider wall, Vector3 from, Vector3 to)
    {
        Vector3 step = to - from;
        float length = step.magnitude;
        if (length < 1e-5f) return false;
        return wall.Raycast(new Ray(from, step / length), out RaycastHit _, length);
    }

    // 壁側にプレイヤー、反対側に台車を置ける地点を選ぶ。
    List<WallSpot> FindWallSpots(HospitalGameBridge bridge, CharacterController controller)
    {
        var result = new List<WallSpot>();
        HospitalStage stage = bridge.stage;
        Transform root = stage.transform;
        Transform player = bridge.player;
        float y = player.position.y;
        Vector3 centreOffset = player.TransformPoint(controller.center) - player.position;
        foreach (HospitalRoute route in stage.Definition.routes)
        {
            if (route == null) continue;
            string e = route.id;
            for (float s = 2f; s < route.Length - 2f && result.Count < 8; s += 3f)
            {
                Vector3 local = route.Sample(s, out Vector3 fwdLocal);
                Vector3 p = root.TransformPoint(local);
                Vector3 fwd = root.TransformDirection(fwdLocal); fwd.y = 0f; fwd.Normalize();
                Vector3 origin = new Vector3(p.x, y + centreOffset.y, p.z);
                foreach (float sideSign in new[] { 1f, -1f })
                {
                    Vector3 side = Vector3.Cross(Vector3.up, fwd) * sideSign;
                    if (!Physics.Raycast(origin, side, out RaycastHit hit, 1.5f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    if (hit.rigidbody != null || hit.collider is CharacterController) continue;
                    if (Mathf.Abs(hit.normal.y) > 0.3f) continue;
                    string n = hit.collider.name.ToLowerInvariant();
                    if (n.Contains("door") || n.Contains("leaf")) continue;
                    if (Physics.Raycast(origin, -side, 2.2f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    Vector3 normal = hit.normal; normal.y = 0f; normal.Normalize();
                    result.Add(new WallSpot { name = e + "@" + s.ToString("0") + "(" + hit.collider.name + ")", wallPoint = hit.point, normal = normal, playerY = y, collider = hit.collider });
                    break;
                }
                if (result.Count > 0 && result[result.Count - 1].name.StartsWith(e + "@")) s += 6f;
            }
            if (result.Count >= 8) break;
        }
        return result;
    }
}
