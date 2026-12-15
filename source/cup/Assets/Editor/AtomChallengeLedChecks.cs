using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// エディター専用の検証。受信と送信はどちらも IPv4 ループバックの空きポートを使い、
// ゲーム用の受信機・実機の ATOM・振動命令には触れない。
public static class AtomChallengeLedChecks
{
    const string Menu = "Tools/Cup Game/Checks/Verify ATOM Challenge LEDs (Loopback)";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [MenuItem(Menu, true)]
    static bool Available() => !EditorApplication.isPlayingOrWillChangePlaymode;

    [MenuItem(Menu)]
    public static void Run()
    {
        var scene = EditorSceneManager.NewPreviewScene();
        var randomBefore = UnityEngine.Random.state;
        try
        {
            using (var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            using (var fakeAtom = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            using (var sender = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            {
                try
                {
                    var root = EditorUtility.CreateGameObjectWithHideFlags("LED verification", HideFlags.HideAndDontSave);
                    SceneManager.MoveGameObjectToScene(root, scene);
                    var bridge = root.AddComponent<AtomUdpBridge>();
                    SetField(bridge, "imuReceiver", receiver);
                    SetField(bridge, "hapticSender", sender);
                    SetField(bridge, "hapticSendPort", ((IPEndPoint)fakeAtom.Client.LocalEndPoint).Port);
                    void Feed(string imu)
                    {
                        byte[] bytes = Encoding.ASCII.GetBytes(imu);
                        fakeAtom.Send(bytes, bytes.Length, (IPEndPoint)receiver.Client.LocalEndPoint);
                        Require(receiver.Client.Poll(300000, SelectMode.SelectRead), "Lost test IMU packet on loopback.");
                        Call(bridge, "Update");
                    }

                    var state = root.AddComponent<GameStateManager>();
                    var disturbance = root.AddComponent<CupDisturbanceSystem>();
                    var water = root.AddComponent<WaterSystem>();
                    var judge = root.AddComponent<CupCorrectionJudge>();
                    judge.Configure(disturbance, water, calibration: null, gameStateManager: null, balance: null);
                    var haptic = root.AddComponent<HapticFeedbackController>();
                    haptic.AtomBridge = bridge;
                    var spill = root.AddComponent<SpillEffectController>();
                    spill.gameStateManager = state;
                    spill.disturbance = disturbance;
                    spill.judge = judge;
                    spill.spillStartAngle = 20f;
                    spill.rimAnchor = root.transform;
                    spill.uiManager = root.AddComponent<UIManager>();
                    var notice = EditorUtility.CreateGameObjectWithHideFlags("Notice", HideFlags.HideAndDontSave,
                        typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
                    SceneManager.MoveGameObjectToScene(notice, scene);
                    notice.transform.SetParent(root.transform, false);
                    spill.spillNoticeText = notice.GetComponent<Text>();
                    notice.SetActive(false);
                    var emitter = EditorUtility.CreateGameObjectWithHideFlags("Spill emitter", HideFlags.HideAndDontSave);
                    SceneManager.MoveGameObjectToScene(emitter, scene);
                    emitter.transform.SetParent(root.transform, false);
                    var particles = emitter.AddComponent<ParticleSystem>();
                    SetField(spill, "spillParticles", particles);
                    SetField(spill, "emission", particles.emission);
                    spill.Rebind();
                    SetProperty(state, "State", GamePlayState.Playing);
                    void Frame(float tilt)
                    {
                        SetProperty(judge, "CurrentCupTilt", new Vector2(tilt, 0f));
                        Call(spill, "LateUpdate");
                    }

                    Feed("0,0,1,0,0,0");
                    Require(!bridge.SupportsChallengeLeds && bridge.Accel.z == 1f, "Legacy IMU compatibility.");
                    SetProperty(disturbance, "IsActive", true);
                    Frame(30f);
                    Expect(fakeAtom, null, "old firmware is silent");
                    Feed("0,0,1,0,0,0,LED1");
                    Require(bridge.SupportsChallengeLeds && bridge.AtomIp == "127.0.0.1", "LED1 discovery.");
                    SetProperty(disturbance, "IsActive", false);
                    Frame(30f);
                    Expect(fakeAtom, null, "ordinary spill");
                    SetProperty(disturbance, "IsActive", true);
                    Frame(0f);
                    Expect(fakeAtom, null, "challenge without Warning");
                    Frame(30f);
                    Expect(fakeAtom, "LED,WARN", "on-screen challenge Warning");
                    Require(notice.activeSelf && spill.spillNoticeText.text == "Warning", "Missing Warning text.");
                    Frame(30f);
                    Expect(fakeAtom, null, "no per-frame traffic");
                    SetField(spill, "nextLedWarningAt", Time.unscaledTime - 1f);
                    SetField(spill, "noticeShownTime", Time.time - spill.noticeBlinkInterval * 1.5f);
                    Frame(30f);
                    Expect(fakeAtom, "LED,WARN", "heartbeat during the dark half of the text blink");
                    Require(!spill.spillNoticeText.enabled, "Heartbeat fixture should be in the dark half-cycle.");
                    Frame(0f);
                    Expect(fakeAtom, "LED,OFF", "spill stopped");
                    Frame(30f);
                    Expect(fakeAtom, "LED,WARN", "new spill in same challenge");

                    Call(judge, "Succeed");  // 本物のイベント。直後に EndCurrent が続く
                    Frame(0f);
                    Expect(fakeAtom, "LED,OK", "successful verdict survives challenge end");
                    SetProperty(state, "State", GamePlayState.Paused);
                    Frame(0f);
                    Expect(fakeAtom, "LED,OFF", "pause clears verdict");

                    SetProperty(state, "State", GamePlayState.Playing);
                    SetProperty(disturbance, "IsActive", true);
                    Frame(30f);
                    Expect(fakeAtom, "LED,WARN", "resumed challenge");
                    // CupCorrectionJudge.Fail() と同じ順序。失敗イベントの前に、水切れで GameOver になっている場合がある。
                    SetProperty(state, "State", GamePlayState.GameOver);
                    var listeners = (Action)GetField(judge, "OnCorrectionFailed").GetValue(judge);
                    Require(listeners != null, "Missing failed-verdict subscription.");
                    listeners();
                    disturbance.EndCurrent();
                    Frame(0f);
                    Expect(fakeAtom, "LED,FAIL", "terminal failure survives EndCurrent");
                    Call(spill, "OnDisable");
                    Expect(fakeAtom, "LED,OFF", "scene cleanup");
                    Feed("0,0,1,0,0,0");
                    Require(!bridge.SupportsChallengeLeds, "Capability did not reset on a legacy IMU packet.");
                }
                finally { EditorSceneManager.ClosePreviewScene(scene); }
            }
            Debug.Log("ATOM challenge LED checks passed (isolated Editor scene and IPv4 loopback).");
        }
        finally
        {
            if (scene.IsValid() && scene.isLoaded) EditorSceneManager.ClosePreviewScene(scene);
            UnityEngine.Random.state = randomBefore;
        }
    }

    static void Expect(UdpClient udp, string expected, string step)
    {
        bool received = udp.Client.Poll(expected == null ? 12000 : 300000, SelectMode.SelectRead);
        if (expected == null) { Require(!received, "Unexpected datagram during " + step); return; }
        Require(received, "Missing " + expected + " during " + step);
        var from = new IPEndPoint(IPAddress.Loopback, 0);
        string actual = Encoding.ASCII.GetString(udp.Receive(ref from));
        Require(actual == expected && IPAddress.IsLoopback(from.Address), $"{step}: expected {expected}, got {actual}.");
        Require(!udp.Client.Poll(12000, SelectMode.SelectRead), "Duplicate datagram during " + step);
    }

    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
    static FieldInfo GetField(object target, string name) =>
        target.GetType().GetField(name, Private) ?? throw new MissingFieldException(target.GetType().Name, name);
    static void SetField(object target, string name, object value) => GetField(target, name).SetValue(target, value);
    static void SetProperty(object target, string name, object value) =>
        target.GetType().GetProperty(name).GetSetMethod(true).Invoke(target, new[] { value });
    static void Call(object target, string name) =>
        (target.GetType().GetMethod(name, Private) ?? throw new MissingMethodException(target.GetType().Name, name))
            .Invoke(target, null);
}
