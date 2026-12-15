#if UNITY_EDITOR
using System.IO;
using System.Reflection;
using System.Text;
using CupMenuControls;
using UnityEngine;
using UnityEngine.EventSystems;

// エディターで実機のジェスチャーを記録し、再生終了時に Temp/cup_gesture_log.csv へ保存する。
public sealed class CupGestureDebugRecorder : MonoBehaviour
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    readonly StringBuilder sb = new StringBuilder("t,scene,ax,ay,az,gyro,appFocus,mode,armed,capturing,tracking,lobes,gesture,selected\n");
    CupGestureInput hooked;
    string gesture = "";
    long lastCount = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Begin()
    {
        var go = new GameObject("CupGestureDebugRecorder");
        go.hideFlags = HideFlags.HideInHierarchy;
        DontDestroyOnLoad(go);
        go.AddComponent<CupGestureDebugRecorder>();
    }

    void OnGesture(CupGesture g) { gesture = g.ToString(); }

    void LateUpdate()
    {
        var input = FindObjectOfType<CupGestureInput>();
        if (input != hooked)
        {
            if (hooked) hooked.Gesture -= OnGesture;
            hooked = input;
            if (hooked) hooked.Gesture += OnGesture;
        }
        var bridge = FindObjectOfType<AtomUdpBridge>();
        if (!bridge || !input) return;
        if (bridge.ReceivedPackets == lastCount && gesture == "") return;
        lastCount = bridge.ReceivedPackets;
        var det = typeof(CupGestureInput).GetField("detector", Any).GetValue(input);
        var dt = det.GetType();
        var a = bridge.Accel;
        var sel = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        sb.Append(string.Format(inv, "{0:F3},{1},{2:F3},{3:F3},{4:F3},{5:F1},{6},{7},{8},{9},{10},{11},{12},{13}\n",
            Time.realtimeSinceStartupAsDouble, gameObject.scene.name == "DontDestroyOnLoad" ? UnityEngine.SceneManagement.SceneManager.GetActiveScene().name : "",
            a.x, a.y, a.z, bridge.Gyro.magnitude, Application.isFocused,
            typeof(CupGestureInput).GetField("mode", Any).GetValue(input),
            dt.GetField("armed", Any).GetValue(det), dt.GetField("capturingRest", Any).GetValue(det),
            dt.GetField("tracking", Any).GetValue(det), dt.GetField("lobes", Any).GetValue(det),
            gesture, sel ? sel.name : "none"));
        gesture = "";
    }

    void OnDestroy() { Flush(); }
    void OnApplicationQuit() { Flush(); }
    void Flush()
    {
        if (sb.Length == 0) return;
        File.WriteAllText(Path.GetFullPath("Temp/cup_gesture_log.csv"), sb.ToString());
    }
}
#endif
