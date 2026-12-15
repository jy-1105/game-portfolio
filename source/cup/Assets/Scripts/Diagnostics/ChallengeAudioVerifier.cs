using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CupCaper.GameOverUI;
using UnityEngine;
using UnityEngine.SceneManagement;

// 家と病院で、傾きイベントの効果音とゲームオーバー時の音楽を再生モードで検証する。
public class ChallengeAudioVerifier : MonoBehaviour
{
    public static string LogPath => Path.Combine(Application.dataPath, "..", "Temp", "challenge_audio_verify.log");

    static readonly string[] Stages = { "CorridorHomeChoices_Gameplay_Quality", "CorridorHospital_Gameplay" };

    static string onlyStage;

    public static void Run() => Run(null);

    public static void Run(string stage)
    {
        onlyStage = stage;
        var go = new GameObject("ChallengeAudioVerifier");
        DontDestroyOnLoad(go);
        go.AddComponent<ChallengeAudioVerifier>();
    }

    StreamWriter log;
    readonly List<string> consoleErrors = new List<string>();
    int passed, failed;

    GameStateManager state;
    CupDisturbanceSystem disturbance;
    CupCorrectionJudge judge;
    ImuCalibration calibration;
    WaterSystem water;
    CupChallengeSfx sfx;
    BackgroundMusicController bgm;
    GameOverPresenter presenter;
    PropertyInfo tiltProperty;
    System.Func<Vector2> injectTilt;
    string scene;

    void Start()
    {
        Application.logMessageReceived += Capture;
        File.WriteAllText(LogPath, "");
        log = new StreamWriter(LogPath, true) { AutoFlush = true };
        tiltProperty = typeof(ImuCalibration).GetProperty("CalibratedTilt");
        SceneManager.sceneLoaded += DropDevice;
        StartCoroutine(RunAll());
    }

    static int loadCount;

    // 模擬入力だけで検証できるよう、シーンを読み込むたびに実機の入力元を外す。
    static void DropDevice(Scene loaded, LoadSceneMode mode)
    {
        loadCount++;
        foreach (GameObject root in loaded.GetRootGameObjects())
            foreach (ImuCalibration c in root.GetComponentsInChildren<ImuCalibration>(true))
                c.SetProviderSource(null);
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= DropDevice;
        Application.logMessageReceived -= Capture;
        log?.Dispose();
    }

    void Capture(string message, string stack, LogType type)
    {
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) consoleErrors.Add(message);
    }

    void Write(string line) => log.WriteLine(line);

    void Check(string name, bool ok, string detail = "")
    {
        if (ok) passed++; else failed++;
        Write((ok ? "PASS " : "FAIL ") + "[" + scene + "] " + name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
    }

    void Update()
    {
        if (injectTilt != null && calibration != null) tiltProperty.SetValue(calibration, injectTilt());
    }

    IEnumerator RunAll()
    {
        Write("START " + System.DateTime.Now.ToString("HH:mm:ss"));
        foreach (string stage in Stages)
        {
            if (!string.IsNullOrEmpty(onlyStage) && stage != onlyStage) continue;
            scene = stage;
            yield return QuickSuccess();
            yield return WarningThenSuccess();
            yield return WarningThenFail();
            yield return GameOverMusic();
        }
        Time.timeScale = 1f;
        scene = "all";
        Check("console errors", consoleErrors.Count == 0, string.Join(" || ", consoleErrors.Take(5)));
        Write("SUMMARY passed=" + passed + " failed=" + failed);
        Write("DONE");
        Destroy(gameObject);
    }

    IEnumerator QuickSuccess()
    {
        yield return Fresh();
        string seq = null;
        yield return Challenge(remaining => true, s => seq = s);
        Check("quick success: start -> success", seq == "S>OK", seq);
    }

    IEnumerator WarningThenSuccess()
    {
        yield return Fresh();
        string seq = null;
        float hold = Balance("successHoldTime");
        // 残り2秒の警告音と成功音を同じ試行で確認できるように、途中で傾きを戻す。
        yield return Challenge(remaining => remaining <= sfx.warningRemainingSeconds + hold - 0.4f, s => seq = s);
        Check("late success: start -> warning -> success", seq == "S>W>OK", seq);
    }

    IEnumerator WarningThenFail()
    {
        yield return Fresh();
        string seq = null;
        yield return Challenge(remaining => false, s => seq = s);
        Check("fail: start -> warning, no success", seq == "S>W>FAIL", seq);
        int w = sfx.WarningCount, ok = sfx.SuccessCount;
        injectTilt = () => Vector2.zero;
        for (float t = 0f; t < 1f; t += Time.deltaTime) yield return null;
        Check("fail: no late warning/success", sfx.WarningCount == w && sfx.SuccessCount == ok);
        injectTilt = null;
    }

    // 残り時間に応じて、入力で課題の傾きを打ち消す。
    IEnumerator Challenge(System.Func<float, bool> correctNow, System.Action<string> result)
    {
        var events = new List<string>();
        int s0 = sfx.StartCount, w0 = sfx.WarningCount, ok0 = sfx.SuccessCount;
        bool failedEvent = false, succeeded = false;
        System.Action onFail = () => failedEvent = true;
        System.Action onOk = () => succeeded = true;
        judge.OnCorrectionFailed += onFail;
        judge.OnCorrectionSuccess += onOk;

        // 開始地点のドアによる課題の抑制を解除する。
        var hospital = FindObjectOfType<HospitalGameBridge>();
        if (hospital != null) hospital.enabled = false;

        injectTilt = () => disturbance.IsActive && correctNow(judge.TimeRemaining) ? -judge.GameTilt : Vector2.zero;
        disturbance.ForceTrigger();

        float waited = 0f;
        int s = s0, w = w0, ok = ok0;
        bool sfxPlayingAfterStart = false;
        while (waited < 10f && !(succeeded || failedEvent))
        {
            yield return null;
            waited += Time.deltaTime;
            if (sfx.StartCount > s) { s = sfx.StartCount; events.Add("S"); sfxPlayingAfterStart = SfxSource().isPlaying; }
            if (sfx.WarningCount > w) { w = sfx.WarningCount; events.Add("W"); Write("INFO [" + scene + "] warning at remaining=" + judge.TimeRemaining.ToString("0.00")); }
            if (sfx.SuccessCount > ok) { ok = sfx.SuccessCount; events.Add("OK"); }
            if (state == null || state.State != GamePlayState.Playing) break;
        }
        yield return null;
        if (sfx.WarningCount > w) events.Add("W");
        if (sfx.SuccessCount > ok) events.Add("OK");
        if (failedEvent) events.Add("FAIL");

        judge.OnCorrectionFailed -= onFail;
        judge.OnCorrectionSuccess -= onOk;
        injectTilt = null;
        Check("start cue audible (2D source playing)", sfxPlayingAfterStart);
        result(string.Join(">", events));
    }

    IEnumerator GameOverMusic()
    {
        yield return Fresh();
        yield return WaitReal(1.5f);
        Check("gameplay music playing", bgm.Source.isPlaying && bgm.Source.clip == bgm.music, ClipName(bgm.Source));
        Check("bgm on BGM mixer group", bgm.Source.outputAudioMixerGroup != null && bgm.Source.outputAudioMixerGroup.name == "BGM");
        Check("challenge sfx on SFX mixer group", SfxSource().outputAudioMixerGroup != null && SfxSource().outputAudioMixerGroup.name == "SFX");

        yield return GameOverRound("1st");

        presenter.gameOverUI.Retry();
        yield return WaitForScene(scene, true);
        Bind();
        Check("retry: no game-over music anywhere", !AnyPlaying(IsGameOverClip), PlayingList());
        yield return Begin();
        yield return WaitReal(1.5f);
        Check("retry: gameplay music back", bgm.Source.isPlaying && bgm.Source.clip == bgm.music && bgm.GameOverPhase == "None", ClipName(bgm.Source));
        Check("retry: gameplay music once", CountPlaying(c => c == bgm.music) == 1, PlayingList());

        yield return GameOverRound("2nd");

        presenter.gameOverUI.ReturnToTitle();
        yield return WaitForScene("Title", false);
        yield return WaitReal(1.5f);
        Check("title: no game-over music", !AnyPlaying(IsGameOverClip), PlayingList());
        Check("title: title music playing once", CountPlaying(c => c != null && c.length > 10f) == 1, PlayingList());
    }

    IEnumerator GameOverRound(string label)
    {
        water.Decrease(water.CurrentWater + 1f, 0f);
        yield return null;
        AudioClip intro = bgm.gameOverIntroMusic;
        Check(label + " game over", state.State == GamePlayState.GameOver, state.State.ToString());
        Check(label + " jingle starts at GAME OVER", bgm.Source.isPlaying && bgm.Source.clip == intro && !bgm.Source.loop && bgm.Source.time < 0.3f,
            ClipName(bgm.Source) + " t=" + bgm.Source.time.ToString("0.00") + " loop=" + bgm.Source.loop);
        Check(label + " jingle is the new 2.22 s LastDrop", intro != null && Mathf.Abs(intro.length - 2.22f) < 0.05f, intro != null ? intro.length.ToString("0.000") + " s" : "-");
        Check(label + " gameplay music stopped", !AnyPlaying(c => c == bgm.music), PlayingList());
        Check(label + " one music source", CountPlaying(c => IsGameOverClip(c) || c == bgm.music) == 1, PlayingList());

        // 同じ通知が重なっても曲が先頭に戻らないことを確かめる。
        yield return WaitReal(0.5f);
        float before = bgm.Source.time;
        water.Decrease(water.CurrentWater + 1f, 0f);
        bgm.PlayGameOverIntro();
        yield return null;
        Check(label + " repeat game over ignored", bgm.Source.isPlaying && bgm.Source.time >= before && CountPlaying(c => IsGameOverClip(c) || c == bgm.music) == 1,
            "t " + before.ToString("0.00") + " -> " + bgm.Source.time.ToString("0.00"));

        GameOverSequenceController ui = presenter.gameOverUI;
        float t0 = Time.realtimeSinceStartup - 0.5f;
        float jingleEnd = -1f;
        while (ui != null && !ui.IsComplete && Time.realtimeSinceStartup - t0 < 6f)
        {
            if (jingleEnd < 0f && !(bgm.Source.isPlaying && bgm.Source.clip == intro)) jingleEnd = Time.realtimeSinceStartup;
            yield return null;
        }
        float elapsed = Time.realtimeSinceStartup - t0;
        Check(label + " timeScale frozen during reveal", Time.timeScale == 0f);
        Check(label + " buttons shown at ~3.2 s", ui.IsComplete && elapsed > 3.0f && elapsed < 3.6f, elapsed.ToString("0.00") + " s");
        Check(label + " buttons visible", ui.buttonsGroup == null || ui.buttonsGroup.alpha > 0.99f);

        // ジングルの終了後も音楽が再開しないか待つ。
        float lastTime = 0f;
        bool restarted = false, otherMusic = false, retryLoop = false;
        float watchStart = Time.realtimeSinceStartup;
        while (Time.realtimeSinceStartup - watchStart < 20f)
        {
            if (bgm.Source.isPlaying && bgm.Source.clip == intro)
            {
                if (bgm.Source.time + 0.05f < lastTime) restarted = true;
                lastTime = bgm.Source.time;
            }
            else if (jingleEnd < 0f) jingleEnd = Time.realtimeSinceStartup;
            if (AnyPlaying(c => c != null && c != intro && (c == bgm.music || c == bgm.clearMusic || c.length > 5f))) otherMusic = true;
            if (AnyPlaying(c => c != null && c.name.Contains("RetryLoop"))) retryLoop = true;
            if (jingleEnd > 0f && Time.realtimeSinceStartup - jingleEnd >= 10.5f) break;
            yield return null;
        }
        float jingleLen = jingleEnd > 0f ? jingleEnd - t0 : -1f;
        Check(label + " jingle ended once (~2.22 s)", jingleEnd > 0f && !restarted && jingleLen > 2.0f && jingleLen < 2.7f, jingleLen.ToString("0.00") + " s");
        Check(label + " silent 10 s after jingle", jingleEnd > 0f && Time.realtimeSinceStartup - jingleEnd >= 10f && !otherMusic && !retryLoop && !bgm.Source.isPlaying,
            "silent " + (jingleEnd > 0f ? (Time.realtimeSinceStartup - jingleEnd).ToString("0.0") : "-") + " s, other=" + otherMusic + " retryLoop=" + retryLoop + " now=" + PlayingList());
        Check(label + " still on game-over screen, buttons usable", state.State == GamePlayState.GameOver && ui.IsComplete);
        Check(label + " UI SE source intact", ui.uiAudioSource == null || (ui.uiAudioSource.enabled && !ui.uiAudioSource.mute));
    }

    static bool IsGameOverClip(AudioClip c) => c != null && c.name.StartsWith("GameOver_");

    IEnumerator Fresh()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(scene);
        yield return WaitForScene(scene, true);
        Bind();
        yield return Begin();
    }

    IEnumerator Begin()
    {
        yield return null;
        float t = 0f;
        while (state.State != GamePlayState.Playing && t < 8f)
        {
            state.BeginPlaying();
            if (state.State != GamePlayState.Playing) state.BeginAfterCountdown();
            yield return null;
            t += Time.unscaledDeltaTime;
        }
        Check("run started", state.State == GamePlayState.Playing, state.State.ToString());
        if (state.State != GamePlayState.Playing)
        {
            Write("ABORT run could not start (grip=" + state.UsesGripCalibration + " blocks=" + CupGripCalibrationView.BlocksInput + " loading=" + StageLoadTransition.IsBusy + ")");
            Write("DONE");
            StopAllCoroutines();
            Destroy(gameObject);
            yield break;
        }
        // 接触で検証結果が変わらないようにプレイヤーを固定する。
        var runner = FindObjectOfType<AutoRunner90TurnController>();
        if (runner != null) runner.enabled = false;
        if (calibration != null) calibration.enabled = false;
        injectTilt = () => disturbance.IsActive ? -disturbance.DisturbanceTilt : Vector2.zero;
        for (float w = 0f; disturbance != null && disturbance.IsActive && w < 10f; w += Time.unscaledDeltaTime) yield return null;
        injectTilt = null;
        yield return null;
    }

    void Bind()
    {
        state = FindObjectOfType<GameStateManager>();
        disturbance = FindObjectOfType<CupDisturbanceSystem>();
        judge = FindObjectOfType<CupCorrectionJudge>();
        calibration = FindObjectOfType<ImuCalibration>();
        water = FindObjectOfType<WaterSystem>();
        sfx = FindObjectOfType<CupChallengeSfx>(true);
        bgm = FindObjectOfType<BackgroundMusicController>(true);
        presenter = FindObjectOfType<GameOverPresenter>(true);
        Check("components present", state && disturbance && judge && water && sfx && bgm && presenter);
        Check("clips wired", sfx.startClip && sfx.warningClip && sfx.successClip && bgm.gameOverIntroMusic,
            (sfx.startClip ? sfx.startClip.name : "-") + "," + (sfx.warningClip ? sfx.warningClip.name : "-") + "," + (sfx.successClip ? sfx.successClip.name : "-") + "," +
            (bgm.gameOverIntroMusic ? bgm.gameOverIntroMusic.name : "-"));
    }

    float Balance(string field) => (float)typeof(GameBalance).GetField(field).GetValue(judge.Balance);

    AudioSource SfxSource() => sfx.GetComponent<AudioSource>();

    static IEnumerator WaitReal(float seconds)
    {
        float t0 = Time.realtimeSinceStartup;
        while (Time.realtimeSinceStartup - t0 < seconds) yield return null;
    }

    static IEnumerator WaitForScene(string name, bool needsState)
    {
        int before = loadCount;
        while (loadCount == before) yield return null;
        while (SceneManager.GetActiveScene().name != name || !SceneManager.GetActiveScene().isLoaded ||
               needsState && FindObjectOfType<GameStateManager>() == null) yield return null;
        yield return null;
        yield return null;
    }

    static bool AnyPlaying(System.Func<AudioClip, bool> match) => CountPlaying(match) > 0;

    static int CountPlaying(System.Func<AudioClip, bool> match) =>
        FindObjectsOfType<AudioSource>().Count(a => a.isPlaying && match(a.clip));

    static string PlayingList() => string.Join(", ", FindObjectsOfType<AudioSource>()
        .Where(a => a.isPlaying).Select(a => a.gameObject.name + ":" + (a.clip ? a.clip.name : "oneshot")));

    static string ClipName(AudioSource a) => a == null ? "no source" : (a.clip ? a.clip.name : "none") + (a.isPlaying ? " (playing)" : " (stopped)");
}
