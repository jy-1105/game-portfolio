#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using CupCaper.MenuUI;
using TMPro;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// タイトル画面を操作し、模擬の UDP パケットで接続表示と水平補正を検証する。
public sealed class MenuUiVerifier : MonoBehaviour
{
    public static string LogPath => Path.Combine(Application.dataPath, "..", "Temp", "menu_verify.log");
    static string ShotDir => Path.Combine(Application.dataPath, "..", "QualityCaptures", "menu");
    const string Prefix = "CupCaper.MenuUI.v1.";

    public static void Run()
    {
        var go = new GameObject("MenuVerifier");
        DontDestroyOnLoad(go);
        go.AddComponent<MenuUiVerifier>();
    }

    StreamWriter log;
    readonly List<string> errors = new List<string>();
    int passed, failed;
    CupMenuController menu;
    MenuSettingsService settings;
    UdpClient sender;
    bool sending;
    Vector3 packetAccel = new Vector3(0f, 0f, 1f);

    void Start()
    {
        Application.logMessageReceived += OnLog;
        File.WriteAllText(LogPath, "");
        log = new StreamWriter(LogPath, true) { AutoFlush = true };
        sender = new UdpClient();
        StartCoroutine(Sender());
        StartCoroutine(RunAll());
    }

    void OnDestroy()
    {
        Application.logMessageReceived -= OnLog;
        sender?.Close();
        log?.Dispose();
    }

    void OnLog(string message, string stack, LogType type)
    {
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors.Add(message);
    }

    void Check(string name, bool ok, string detail = "")
    {
        if (ok) passed++; else failed++;
        log.WriteLine((ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
    }

    IEnumerator Sender()
    {
        while (true)
        {
            if (sending)
            {
                string text = packetAccel.x.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "," +
                              packetAccel.y.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "," +
                              packetAccel.z.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + ",0,0,0";
                byte[] data = Encoding.UTF8.GetBytes(text);
                sender.Send(data, data.Length, "127.0.0.1", 5005);
            }
            yield return null;
        }
    }

    static Vector3 PitchPose(float degrees) => new Vector3(-Mathf.Sin(degrees * Mathf.Deg2Rad), 0f, Mathf.Cos(degrees * Mathf.Deg2Rad));

    void Bind()
    {
        menu = FindObjectOfType<CupMenuController>(true);
        settings = menu != null ? menu.settings : null;
    }

    IEnumerator Frames(int count) { for (int i = 0; i < count; i++) yield return null; }

    IEnumerator Real(float seconds)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < end) yield return null;
    }

    IEnumerator WaitScene(string name)
    {
        yield return null;
        float limit = Time.realtimeSinceStartup + 20f;
        while ((SceneManager.GetActiveScene().name != name || !SceneManager.GetActiveScene().isLoaded) && Time.realtimeSinceStartup < limit) yield return null;
        yield return Frames(5);
    }

    IEnumerator Shot(string name)
    {
        yield return Frames(3);
        Directory.CreateDirectory(ShotDir);
        ScreenCapture.CaptureScreenshot(Path.Combine(ShotDir, name + ".png"));
        yield return Frames(3);
    }

    static void SetGameView(int width, int height)
    {
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var gvType = System.Type.GetType("UnityEditor.GameView,UnityEditor");
        var gv = Resources.FindObjectsOfTypeAll(gvType)[0];
        var sizesType = System.Type.GetType("UnityEditor.GameViewSizes,UnityEditor");
        var sizes = typeof(UnityEditor.ScriptableSingleton<>).MakeGenericType(sizesType).GetProperty("instance").GetValue(null, null);
        var group = sizesType.GetProperty("currentGroup").GetValue(sizes, null);
        var g = group.GetType();
        int count = (int)g.GetMethod("GetTotalCount").Invoke(group, null), index = -1;
        for (int i = 0; i < count && index < 0; i++)
        {
            var s = g.GetMethod("GetGameViewSize").Invoke(group, new object[] { i });
            if ((int)s.GetType().GetProperty("width").GetValue(s, null) == width && (int)s.GetType().GetProperty("height").GetValue(s, null) == height &&
                s.GetType().GetProperty("sizeType").GetValue(s, null).ToString() == "FixedResolution") index = i;
        }
        if (index < 0)
        {
            var sizeType = System.Type.GetType("UnityEditor.GameViewSize,UnityEditor");
            var typeType = System.Type.GetType("UnityEditor.GameViewSizeType,UnityEditor");
            var size = sizeType.GetConstructor(new[] { typeType, typeof(int), typeof(int), typeof(string) })
                .Invoke(new object[] { System.Enum.Parse(typeType, "FixedResolution"), width, height, width + "x" + height });
            g.GetMethod("AddCustomSize").Invoke(group, new[] { size });
            index = (int)g.GetMethod("GetTotalCount").Invoke(group, null) - 1;
        }
        gvType.GetMethod("SizeSelectionCallback", flags).Invoke(gv, new object[] { index, null });
    }

    IEnumerator RunAll()
    {
        yield return Frames(10);
        Bind();
        var savedPrefs = new[] { "master", "bgm", "sfx" }.ToDictionary(k => k, k => PlayerPrefs.HasKey(Prefix + k) ? PlayerPrefs.GetFloat(Prefix + k) : -1f);
        PlayerPrefs.SetFloat("MenuVerifier.Keep", 7f);

        yield return Structure();
        yield return Views();
        yield return Audio();
        yield return Device();
        yield return Reset();
        yield return Stages();
        yield return Layouts();

        foreach (var pair in savedPrefs)
            if (pair.Value < 0f) PlayerPrefs.DeleteKey(Prefix + pair.Key); else PlayerPrefs.SetFloat(Prefix + pair.Key, pair.Value);
        PlayerPrefs.DeleteKey("MenuVerifier.Keep");
        PlayerPrefs.Save();

        Check("console errors", errors.Count == 0, string.Join(" || ", errors.Take(4)));
        log.WriteLine("SUMMARY passed=" + passed + " failed=" + failed);
        log.WriteLine("DONE");
        Destroy(gameObject);
    }

    IEnumerator Structure()
    {
        Check("menu present once", FindObjectsOfType<CupMenuController>(true).Length == 1);
        Check("single event system", FindObjectsOfType<UnityEngine.EventSystems.EventSystem>(true).Length == 1);
        Check("single audio listener", FindObjectsOfType<AudioListener>(true).Length == 1);
        var old = GameObject.Find("Title Content (1920 x 1080)");
        Check("old title menu hidden", old == null);

        var japanese = AssetPath(FindText("スタート"));
        Check("japanese font is the result font", japanese.Contains("RoundedMPlusMedium"), japanese);
        Check("number font is the result font", AssetPath(menu.masterValue).Contains("RubikBold"), AssetPath(menu.masterValue));

        string all = string.Join(" ", menu.GetComponentsInChildren<TMP_Text>(true).Select(t => t.text));
        Check("no Space door guide", !all.Contains("Space") && !all.Contains("ドアを通る"));
        Check("three guide rows", menu.guideLabels.Length == 3 && menu.guideKeyLabels.Length == 3);
        string keys = string.Join("/", menu.guideKeyLabels.Select(t => t.text)), text = string.Join("/", menu.guideLabels.Select(t => t.text));
        Check("guide text", keys == "カップ/A / D/Esc" && text == "バランスを保つ/ルート選択/ポーズ", keys + " = " + text);

        menu.tabPages[3].SetActive(true);
        var rows = Enumerable.Range(0, 3).Select(i => menu.tabPages[3].transform.Find("Guide row " + i) as RectTransform).ToArray();
        Check(
            "guide rows at 420/550/680",
            rows.All(r => r != null) &&
                Mathf.Approximately(rows[0].anchoredPosition.y, -420f) &&
                Mathf.Approximately(rows[1].anchoredPosition.y, -550f) &&
                Mathf.Approximately(rows[2].anchoredPosition.y, -680f));
        Check("no fourth guide row", menu.tabPages[3].transform.Find("Guide row 3") == null);
        menu.tabPages[3].SetActive(false);

        var hit = menu.startButton.transform as RectTransform;
        Check(
            "main button hit area",
            Mathf.Approximately(hit.anchoredPosition.x, 145f) &&
                Mathf.Approximately(hit.sizeDelta.x, 520f) &&
                Mathf.Approximately(hit.sizeDelta.y, 88f));
        var titleShade = menu.mainGroup.transform.Find("Title readability shade");
        var shadeImage = titleShade != null ? titleShade.GetComponent<RawImage>() : null;
        var shadeRect = titleShade as RectTransform;
        Check(
            "title shade is one layer under the main menu, behind its content",
            shadeImage != null &&
                titleShade.GetSiblingIndex() == 0 &&
                menu.GetComponentsInChildren<RawImage>(true).Count(r => r.texture != null &&
                r.texture.name == "UI_TitleReadabilityShade") == 1);
        Check(
            "title shade is white, opaque tint and ignores the mouse",
            shadeImage != null && shadeImage.color == Color.white && !shadeImage.raycastTarget);
        Check(
            "title shade fills the screen",
            shadeRect != null &&
                shadeRect.anchorMin == Vector2.zero &&
                shadeRect.anchorMax == Vector2.one &&
                shadeRect.offsetMin == Vector2.zero &&
                shadeRect.offsetMax == Vector2.zero);
        Check(
            "no title shade in settings",
            menu.settingsGroup.GetComponentsInChildren<RawImage>(true).All(r => r.texture == null || r.texture.name != "UI_TitleReadabilityShade"));
        foreach (var button in new[] { menu.startButton, menu.settingsButton, menu.quitButton })
        {
            var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current);
            pointer.position = RectTransformUtility.WorldToScreenPoint(null, button.transform.position);
            var hits = new List<UnityEngine.EventSystems.RaycastResult>();
            UnityEngine.EventSystems.EventSystem.current.RaycastAll(pointer, hits);
            Check(
                "mouse reaches " + button.name,
                hits.Count > 0 && hits[0].gameObject.GetComponentInParent<Button>() == button,
                hits.Count > 0 ? hits[0].gameObject.name : "none");
        }
        Check("focus starts on start", UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject == menu.startButton.gameObject);
        yield return Shot("1920_main");
    }

    TMP_Text FindText(string text) => menu.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => t.text == text);
    static string AssetPath(TMP_Text text) => text != null && text.font != null ? UnityEditor.AssetDatabase.GetAssetPath(text.font) : "null";

    IEnumerator Views()
    {
        settings.effectsPreviewSource.Stop();
        menu.settingsButton.onClick.Invoke();
        yield return null;
        Check(
            "click sound is the game-over confirm",
            UnityEditor.AssetDatabase.GetAssetPath(settings.uiClickClip) == "Assets/Game/UI/CupCaperGameOver/Audio/Confirm.wav" &&
                settings.effectsPreviewSource.isPlaying,
            UnityEditor.AssetDatabase.GetAssetPath(settings.uiClickClip));
        yield return Real(0.4f);
        Check("settings opens", menu.settingsGroup.gameObject.activeSelf && !menu.mainGroup.gameObject.activeSelf);
        Check("title shade hides with the main menu", !menu.mainGroup.transform.Find("Title readability shade").gameObject.activeInHierarchy);
        var blurImage = menu.settingsGroup.GetComponentInChildren<ResultBackgroundBlur>(true).GetComponent<RawImage>();
        Check(
            "settings backdrop is blurred",
            blurImage.enabled && blurImage.texture is RenderTexture,
            blurImage.texture != null ? blurImage.texture.width + "x" + blurImage.texture.height : "none");
        for (int i = 0; i < 4; i++)
        {
            menu.tabButtons[i].onClick.Invoke();
            yield return Frames(4);
            Check("tab " + i + " shows only its page", Enumerable.Range(0, 4).All(n => menu.tabPages[n].activeSelf == (n == i)));
            yield return Shot("1920_settings_tab" + i);
        }
        menu.tabButtons[0].onClick.Invoke();
        menu.quitButton.interactable = menu.quitButton.interactable;
        for (int i = 0; i < 6; i++)
        {
            menu.CloseSettings();
            yield return null;
            menu.OpenSettings();
            yield return null;
        }
        yield return Real(0.4f);
        Check("rapid open and close settles", menu.settingsGroup.gameObject.activeSelf && !menu.mainGroup.gameObject.activeSelf);
        menu.backButton.onClick.Invoke();
        yield return Real(0.4f);
        Check("back returns to main", menu.mainGroup.gameObject.activeSelf && !menu.settingsGroup.gameObject.activeSelf);
        Check(
            "title shade returns with the main menu",
            menu.mainGroup.transform.Find("Title readability shade").gameObject.activeInHierarchy &&
                menu.mainGroup.alpha == 1f);

        menu.quitButton.onClick.Invoke();
        yield return Frames(3);
        Check("quit asks first", menu.modalGroup.gameObject.activeSelf);
        Check("modal blocks the main menu", !menu.mainGroup.interactable);
        yield return Real(0.3f);
        CheckMainBackdrop("quit");
        yield return Shot("1920_modal_quit");
        menu.modalCancelButton.onClick.Invoke();
        yield return Frames(3);
        yield return Real(0.3f);
        Check("backdrop leaves with the modal", !menu.mainBackdropGroup.gameObject.activeSelf && menu.mainContentGroup.alpha == 1f);
        Check("quit cancelled keeps running", !menu.modalGroup.gameObject.activeSelf && menu.mainGroup.interactable);
    }

    void CheckMainBackdrop(string label)
    {
        var blur = menu.mainBackdropGroup.GetComponentInChildren<ResultBackgroundBlur>(true).GetComponent<RawImage>();
        Check(
            label + " modal has the blurred backdrop",
            menu.mainBackdropGroup.gameObject.activeSelf &&
                menu.mainBackdropGroup.alpha == 1f &&
                blur.enabled &&
                blur.texture is RenderTexture,
            blur.texture != null ? blur.texture.width + "x" + blur.texture.height : "none");
        Check(
            label + " modal dims only the content",
            menu.mainGroup.alpha == 1f && Mathf.Approximately(menu.mainContentGroup.alpha, 0.18f),
            menu.mainContentGroup.alpha.ToString("0.00"));
    }

    bool Db(AudioMixer m, string p, float expected) { m.GetFloat(p, out float v); return Mathf.Abs(v - expected) < 0.2f; }

    IEnumerator Audio()
    {
        AudioMixer m = settings.mixer;
        Check("mixer connected", settings.AudioReady, "audioReady=" + settings.AudioReady);
        menu.masterSlider.value = 0.5f; menu.bgmSlider.value = 1f; menu.sfxSlider.value = 0.25f;
        yield return Frames(2);
        Check("master applies alone", Db(m, "MasterVolume", MenuSettingsService.LinearVolumeToDecibels(0.5f)));
        Check("bgm applies alone", Db(m, "BGMVolume", 0f));
        Check("sfx applies alone", Db(m, "SFXVolume", MenuSettingsService.LinearVolumeToDecibels(0.25f)));
        Check(
            "slider shows percent",
            menu.masterValue.text == "50%" && menu.sfxValue.text == "25%",
            menu.masterValue.text + " " + menu.sfxValue.text);
        menu.masterSlider.value = 0f;
        yield return Frames(2);
        Check("zero mutes", Db(m, "MasterVolume", -80f));
        menu.masterSlider.value = 0.8f; menu.bgmSlider.value = 0.6f; menu.sfxSlider.value = 0.8f;
        yield return Frames(2);

        var preview = settings.effectsPreviewSource;
        Check(
            "preview goes to sfx",
            preview.outputAudioMixerGroup != null && preview.outputAudioMixerGroup.name == "SFX",
            preview.outputAudioMixerGroup ? preview.outputAudioMixerGroup.name : "none");
        menu.tabButtons[0].onClick.Invoke();
        for (int i = 0; i < 8; i++)
        {
            settings.PreviewEffect();
            yield return null;
        }
        Check("preview plays", preview.isPlaying && preview.clip == null);

        var music = GameObject.Find("Title BGM")?.GetComponent<AudioSource>();
        Check(
            "title music routed to bgm",
            music != null &&
                music.outputAudioMixerGroup != null &&
                music.outputAudioMixerGroup.name == "BGM",
            music && music.outputAudioMixerGroup ? music.outputAudioMixerGroup.name : "none");
        double before = music != null ? music.time : 0d;
        menu.OpenSettings();
        yield return Real(0.4f);
        menu.CloseSettings();
        yield return Real(0.4f);
        Check("music keeps playing across views", music != null && music.isPlaying && music.time != before, before + " -> " + music?.time);
    }

    IEnumerator Device()
    {
        var source = menu.deviceSource;
        Check("adapter connected to controller", source is AtomCupDeviceSource);
        sending = false;
        yield return Real(1.2f);
        Check("no device shows 未接続", menu.mainDeviceStatus.text.Contains("未接続"), menu.mainDeviceStatus.text);
        menu.OpenSettings(); yield return Real(0.4f);
        menu.tabButtons[2].onClick.Invoke(); yield return Frames(3);
        Check("no device shows dashes", menu.tiltText.text.Contains("—"), menu.tiltText.text);
        Check("calibrate disabled without device", !menu.calibrateButton.interactable);
        yield return Shot("1920_device_none");

        packetAccel = PitchPose(5f); sending = true;
        yield return Real(0.5f);
        Check("receiving shows 接続済み", menu.deviceStatus.text == "接続済み", menu.deviceStatus.text);
        Check("calibrate enabled", menu.calibrateButton.interactable);

        menu.calibrateButton.onClick.Invoke();
        yield return Real(0.8f);
        float progress = menu.calibrationProgress.fillAmount;
        packetAccel = PitchPose(14f);
        yield return Real(0.15f);
        packetAccel = PitchPose(5f);
        yield return Real(0.15f);
        Check(
            "movement restarts collection",
            menu.calibrationProgress.fillAmount < progress,
            progress + " -> " + menu.calibrationProgress.fillAmount);
        menu.calibrateButton.onClick.Invoke();
        yield return Frames(3);
        Check(
            "calibration can be cancelled",
            menu.calibrateButton.interactable && menu.calibrationButtonLabel.text != "中止",
            menu.calibrationButtonLabel.text);

        menu.calibrateButton.onClick.Invoke();
        menu.tabButtons[0].onClick.Invoke();
        yield return Frames(3);
        menu.tabButtons[2].onClick.Invoke();
        yield return Frames(3);
        Check("leaving the tab cancels", menu.calibrationProgress.fillAmount == 0f);

        menu.calibrateButton.onClick.Invoke();
        float limit = Time.realtimeSinceStartup + 5f;
        while (Time.realtimeSinceStartup < limit && !menu.calibrationMessage.text.Contains("完了")) yield return null;
        Check("calibration completes", menu.calibrationMessage.text.Contains("完了"), menu.calibrationMessage.text);
        yield return Frames(20);
        source.TryGetDisplayTilt(out float pitch, out float roll);
        Check("calibrated tilt is level", Mathf.Abs(pitch) < 2f && Mathf.Abs(roll) < 2f, pitch + "," + roll);

        sending = false;
        yield return Real(1.2f);
        Check("stopping shows 未接続 and dashes", menu.deviceStatus.text == "未接続" && menu.tiltText.text.Contains("—"), menu.deviceStatus.text);
        sending = true;
        yield return Real(0.5f);
        Check("reconnect shows 接続済み", menu.deviceStatus.text == "接続済み", menu.deviceStatus.text);
        menu.tabButtons[0].onClick.Invoke();
        menu.CloseSettings();
        yield return Real(0.4f);
    }

    IEnumerator Reset()
    {
        menu.masterSlider.value = 0.3f;
        menu.OpenSettings(); yield return Real(0.4f);
        menu.resetButton.onClick.Invoke();
        yield return Frames(3);
        Check("reset asks first", menu.modalGroup.gameObject.activeSelf);
        Check(
            "modal keeps the blurred backdrop",
            menu.settingsGroup.alpha == 1f && menu.settingsContentGroup.alpha < 0.5f,
            menu.settingsContentGroup.alpha.ToString("0.00"));
        yield return Shot("1920_modal_reset");
        menu.modalConfirmButton.onClick.Invoke();
        yield return Frames(3);
        Check("reset restores volume", Mathf.Approximately(settings.MasterVolume, MenuSettingsService.DefaultMasterVolume));
        Check("reset keeps other save data", PlayerPrefs.GetFloat("MenuVerifier.Keep", 0f) == 7f);
        if (settings.DisplayChangePending)
        {
            menu.modalCancelButton.onClick.Invoke();
            yield return Frames(3);
        }
        Check("panel returns after the modal", menu.settingsContentGroup.alpha == 1f);
        menu.CloseSettings();
        yield return Real(0.4f);
    }

    IEnumerator Stages()
    {
        menu.startButton.onClick.Invoke();
        yield return Frames(3);
        Check("start opens stage select", menu.stageGroup.gameObject.activeSelf && !menu.mainGroup.interactable);
        yield return Real(0.3f);
        CheckMainBackdrop("stage");
        yield return Shot("1920_stage_select");
        menu.stageBackButton.onClick.Invoke();
        yield return Frames(3);
        Check("stage select can go back", !menu.stageGroup.gameObject.activeSelf && menu.mainGroup.interactable);

        packetAccel = PitchPose(15f);
        yield return Real(0.2f);
        menu.startButton.onClick.Invoke();
        yield return Frames(3);
        menu.hospitalStageButton.onClick.Invoke();
        yield return WaitScene("CorridorHospital_Gameplay");
        yield return Real(1.2f);
        Check("hospital loads alone", SceneManager.sceneCount == 1 && FindObjectOfType<CupMenuController>(true) == null);
        var bridge = FindObjectOfType<AtomUdpBridge>();
        Check("stage reopens the receiver", bridge != null && bridge.IsConnected);
        var calibration = FindObjectOfType<ImuCalibration>();
        Check(
            "menu calibration carries into the stage",
            calibration != null && calibration.CalibratedTilt.magnitude > 4f,
            calibration != null ? calibration.CalibratedTilt.ToString() : "null");
        var sources = FindObjectsOfType<AudioSource>(true);
        var missing = sources.Where(s => s.outputAudioMixerGroup == null).Select(s => s.name).ToArray();
        Check("every stage source is routed", missing.Length == 0, string.Join(",", missing));
        log.WriteLine("INFO routes " + string.Join(", ", sources.Select(s => s.name + "=" + s.outputAudioMixerGroup?.name)));
        var music = FindObjectOfType<BackgroundMusicController>(true);
        Check("stage music on bgm", music != null && music.GetComponent<AudioSource>().outputAudioMixerGroup.name == "BGM");
        settings = null;
        AudioMixer mixer = Resources.Load<AudioMixer>("CupCaperAudioMixer");
        Check(
            "levels persist in stage",
            Db(mixer, "BGMVolume", MenuSettingsService.LinearVolumeToDecibels(MenuSettingsService.DefaultBgmVolume)));

        sending = false;
        FindObjectOfType<GameStateManager>().ReturnToTitle();
        yield return WaitScene("Title");
        yield return Real(0.5f);
        Bind();
        Check(
            "back on title with one menu",
            SceneManager.sceneCount == 1 &&
                FindObjectsOfType<CupMenuController>(true).Length == 1 &&
                menu.mainGroup.gameObject.activeSelf);
    }

    IEnumerator Layouts()
    {
        foreach (var size in new[] { new[] { 1280, 720 }, new[] { 1920, 1200 }, new[] { 2560, 1080 }, new[] { 1920, 1080 } })
        {
            SetGameView(size[0], size[1]);
            yield return Real(0.5f);
            string tag = size[0] + "x" + size[1];
            yield return Shot(tag + "_main");
            menu.OpenSettings();
            yield return Real(0.4f);
            menu.tabButtons[3].onClick.Invoke();
            yield return Shot(tag + "_controls");
            Check(
                tag + " panel fits the screen",
                InsideScreen(menu.settingsGroup.transform.Find("Design Frame/Settings panel") as RectTransform),
                Screen.width + "x" + Screen.height);
            menu.tabButtons[0].onClick.Invoke();
            menu.CloseSettings();
            yield return Real(0.4f);
        }
    }

    static bool InsideScreen(RectTransform rect)
    {
        var corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        return corners.All(c => c.x >= -1f && c.y >= -1f && c.x <= Screen.width + 1f && c.y <= Screen.height + 1f);
    }
}
#endif
