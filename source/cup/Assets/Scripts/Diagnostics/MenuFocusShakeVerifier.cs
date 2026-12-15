using System.Collections;
using System.IO;
using CupCaper.MenuUI;
using CupCaper.PauseUI;
using CupMenuControls;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// タイトルのフォーカス表示と、ポーズ中のカップ操作による決定をプレイモードで検証する。
public class MenuFocusShakeVerifier : MonoBehaviour
{
    public static string LogPath => Path.Combine(Application.dataPath, "..", "Temp", "menu_focus_shake_verify.log");
    const string Hospital = "CorridorHospital_Gameplay";

    public static void Run()
    {
        var go = new GameObject("MenuFocusShakeVerifier");
        DontDestroyOnLoad(go);
        go.AddComponent<MenuFocusShakeVerifier>();
    }

    StreamWriter log;
    int passed, failed, loads;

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

    // 実機入力がテスト用のパケットに混ざらないよう、受信元を切り離す。
    void OnLoaded(Scene loaded, LoadSceneMode mode)
    {
        loads++;
        foreach (GameObject root in loaded.GetRootGameObjects())
        {
            foreach (ImuCalibration c in root.GetComponentsInChildren<ImuCalibration>(true)) c.providerSource = null;
            foreach (AtomUdpBridge b in root.GetComponentsInChildren<AtomUdpBridge>(true)) b.enabled = false;
        }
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
        yield return Load("Title");
        yield return Highlight();
        yield return Load(Hospital);
        yield return PauseShake();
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
        yield return Real(0.5f);
    }

    IEnumerator Highlight()
    {
        var menu = FindObjectOfType<CupMenuController>();
        Check("title menu present", menu != null);
        if (menu == null) yield break;

        menu.startButton.onClick.Invoke();
        yield return Real(1.0f);
        yield return Focus(menu.homeStageButton);
        yield return Shot("stage_home_focused");
        CheckFocused("stage 家 focused", menu.homeStageButton, true);
        CheckFocused("stage 病院 not focused", menu.hospitalStageButton, false);
        yield return Focus(menu.hospitalStageButton);
        CheckFocused("stage 病院 focused after moving", menu.hospitalStageButton, true);
        CheckFocused("stage 家 back to rest", menu.homeStageButton, false);
        yield return Shot("stage_hospital_focused");

        menu.stageBackButton.onClick.Invoke();
        yield return Real(1.0f);
        menu.settingsButton.onClick.Invoke();
        yield return Real(1.2f);
        yield return Focus(menu.tabButtons[1]);
        CheckFocused("settings tab 画面 focused", menu.tabButtons[1], true);
        yield return Shot("settings_tab_focused");
        menu.tabButtons[0].onClick.Invoke();
        yield return Focus(menu.bgmSlider);
        float handle = menu.bgmSlider.handleRect.localScale.x;
        Check("settings BGM slider handle grows", handle > 1.35f, "handle scale " + handle.ToString("0.00"));
        Check("settings slider box itself not scaled", Mathf.Abs(menu.bgmSlider.transform.localScale.x - 1f) < 0.01f);
        yield return Shot("settings_slider_focused");
        yield return Focus(menu.backButton);
        handle = menu.bgmSlider.handleRect.localScale.x;
        Check("slider handle back to rest", Mathf.Abs(handle - 1f) < 0.02f, handle.ToString("0.00"));
        CheckFocused("settings 戻る focused", menu.backButton, true);
    }

    IEnumerator Focus(Selectable target)
    {
        EventSystem.current.SetSelectedGameObject(target.gameObject);
        yield return Real(0.5f);
    }

    void CheckFocused(string name, Selectable target, bool focused)
    {
        float scale = target.transform.localScale.x;
        Image ring = FindChildImage(target.transform, "Focus ring");
        Image fill = FindChildImage(target.transform, "Focus fill");
        float ringAlpha = ring != null && ring.enabled ? ring.color.a : 0f;
        float fillAlpha = fill != null && fill.enabled ? fill.color.a : 0f;
        bool ok = focused ? scale > 1.04f && ringAlpha > 0.95f && fillAlpha > 0.15f
                          : Mathf.Abs(scale - 1f) < 0.01f && ringAlpha < 0.02f && fillAlpha < 0.02f;
        Check(name, ok, "scale " + scale.ToString("0.000") + " ring " + ringAlpha.ToString("0.00") + " fill " + fillAlpha.ToString("0.00"));
    }

    static Image FindChildImage(Transform t, string name)
    {
        Transform child = t.Find(name);
        return child != null ? child.GetComponent<Image>() : null;
    }

    IEnumerator Shot(string name)
    {
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(Application.dataPath, "..", "Temp", "menu_" + name + ".png"));
        yield return null;
    }

    IEnumerator PauseShake()
    {
        var state = FindObjectOfType<GameStateManager>();
        var pause = FindObjectOfType<PauseMenuController>();
        var panel = pause != null && pause.menuRoot != null ? pause.menuRoot.GetComponent<CupShakeSubmitPanel>() : null;
        Check("pause menu has the shake panel", panel != null && panel.menu != null);
        if (state == null || panel == null) yield break;
        yield return Begin(state);

        yield return Shake();
        yield return Real(0.3f);
        Check("shake during play does nothing", state.State == GamePlayState.Playing && !pause.menuRoot.activeInHierarchy, state.State.ToString());

        state.TogglePause();
        yield return Real(0.05f);
        Check("pause menu open", state.State == GamePlayState.Paused && pause.menuRoot.activeInHierarchy);
        Check("shake legend shown", panel.hint != null && panel.hint.gameObject.activeInHierarchy);
        int before = loads;
        float openedAt = Time.realtimeSinceStartup;
        yield return Shake(8); // メニューを開いた直後の揺れが誤決定につながらないかを調べる。
        float doneAt = Time.realtimeSinceStartup - openedAt;
        yield return Real(0.4f);
        Check("shake right after opening is ignored", loads == before && state.State == GamePlayState.Paused, "loads " + (loads - before) + ", shake ended " + doneAt.ToString("0.00") + " s after opening");

        yield return Real(0.6f);
        EventSystem.current.SetSelectedGameObject(pause.retryButton.gameObject);
        yield return Real(0.2f);
        before = loads;
        yield return Shake();
        for (float t = 0f; loads == before && t < 3f; t += Time.unscaledDeltaTime) yield return null;
        Check("shake presses リトライ (stage reloads)", loads > before && SceneManager.GetActiveScene().name == Hospital, SceneManager.GetActiveScene().name);
        yield return Real(0.5f);

        state = FindObjectOfType<GameStateManager>();
        pause = FindObjectOfType<PauseMenuController>();
        panel = pause.menuRoot.GetComponent<CupShakeSubmitPanel>();
        yield return Begin(state);
        state.TogglePause();
        yield return Real(1.0f);
        Check("second pause open", state.State == GamePlayState.Paused && panel.IsOpen);
        EventSystem.current.SetSelectedGameObject(pause.titleButton.gameObject);
        yield return Real(0.2f);
        before = loads;
        yield return Shake();
        for (float t = 0f; loads == before && t < 4f; t += Time.unscaledDeltaTime) yield return null;
        yield return Real(0.3f);
        Check("shake presses タイトルへ (title loads)", SceneManager.GetActiveScene().name == "Title", SceneManager.GetActiveScene().name);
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
        yield return Real(0.5f);
    }

    // 静止・往復の揺れ・静止の順に、実機の送信周期（20 ms）を目安に入力する。
    IEnumerator Shake(int restPackets = 20)
    {
        yield return Packets(restPackets, 0f);
        float[] jolts = { -0.45f, 0.45f, -0.45f, 0.45f };
        foreach (float j in jolts) yield return Packets(3, j);
        yield return Packets(20, 0f);
    }

    IEnumerator Packets(int count, float jolt)
    {
        for (int i = 0; i < count; i++)
        {
            float next = Time.realtimeSinceStartup + 0.02f;
            CupGestureInput.PublishRawPacket(new Vector3(0f, 1f, jolt), jolt == 0f ? Vector3.zero : new Vector3(0f, 0f, 30f));
            while (Time.realtimeSinceStartup < next) yield return null;
        }
    }

    static IEnumerator Real(float seconds)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < end) yield return null;
    }
}
