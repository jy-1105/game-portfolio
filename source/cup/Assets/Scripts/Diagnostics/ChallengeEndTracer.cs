#if UNITY_EDITOR
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 課題（CupDisturbanceSystem）が終わるたびに、終わり方（成功・失敗・判定なしの終了）と、その時の状況を1行で記録する。
/// 「課題が勝手に消える」不具合の調査用。Temp/challenge_trace.log に追記する。
/// </summary>
public sealed class ChallengeEndTracer : MonoBehaviour
{
    public static string LogPath => Path.Combine(Application.dataPath, "..", "Temp", "challenge_trace.log");
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    static bool installed;

    public static void Install()
    {
        if (installed) return;
        installed = true;
        SceneManager.sceneLoaded += (scene, mode) =>
        {
            var disturbance = FindObjectOfType<CupDisturbanceSystem>();
            if (disturbance == null || disturbance.GetComponent<ChallengeEndTracer>() != null) return;
            disturbance.gameObject.AddComponent<ChallengeEndTracer>();
        };
    }

    CupDisturbanceSystem disturbance;
    CupCorrectionJudge judge;
    WaterSystem water;
    GameStateManager state;
    AutoRunner90TurnController runner;
    HospitalGameBridge hospital;
    int verdictFrame = -1;
    string verdict = "";
    float startTime, lastTurnTime = -99f;
    string scene;

    void Start()
    {
        disturbance = GetComponent<CupDisturbanceSystem>();
        judge = FindObjectOfType<CupCorrectionJudge>();
        water = FindObjectOfType<WaterSystem>();
        state = FindObjectOfType<GameStateManager>();
        runner = FindObjectOfType<AutoRunner90TurnController>();
        hospital = FindObjectOfType<HospitalGameBridge>();
        scene = gameObject.scene.name;
        disturbance.OnDisturbanceStart += () => { startTime = Time.time; Write("START", ""); };
        disturbance.OnDisturbanceEnd += HandleEnd;
        judge.OnCorrectionSuccess += () => { verdictFrame = Time.frameCount; verdict = "SUCCESS"; };
        judge.OnCorrectionFailed += () => { verdictFrame = Time.frameCount; verdict = "FAIL"; };
        water.OnPlayerTurn += () => lastTurnTime = Time.time;
    }

    void HandleEnd()
    {
        string how = verdictFrame == Time.frameCount ? verdict : "NO-VERDICT";
        Write(how, how == "NO-VERDICT" ? Context() : "");
    }

    string Context()
    {
        string s = "state=" + state.State +
                   " suppressed=" + (bool)typeof(CupDisturbanceSystem).GetField("suppressed", Private).GetValue(disturbance) +
                   " turning=" + (runner != null && runner.IsTurning) +
                   " sinceTurn=" + (Time.time - lastTurnTime).ToString("0.00", CultureInfo.InvariantCulture);
        if (hospital != null && hospital.stage != null)
        {
            var stage = hospital.stage;
            s += " route=" + stage.CurrentRoute.id + " d=" + stage.RouteDistance.ToString("0.0", CultureInfo.InvariantCulture) +
                 " encounter=" + (stage.ActiveEncounter != null ? stage.ActiveEncounter.id : "-") +
                 " refill=" + stage.RefillRemaining.ToString("0.0", CultureInfo.InvariantCulture) +
                 " door=" + (string.IsNullOrEmpty(stage.ActiveDoorId) ? "-" : stage.ActiveDoorId);
        }
        return s;
    }

    void Write(string what, string extra)
    {
        string line = scene + " t=" + Time.time.ToString("0.00", CultureInfo.InvariantCulture) + " " + what +
                      (what == "START" ? "" : " after " + (Time.time - startTime).ToString("0.00", CultureInfo.InvariantCulture) + "s") +
                      (string.IsNullOrEmpty(extra) ? "" : " | " + extra);
        File.AppendAllText(LogPath, line + "\n");
    }
}
#endif
