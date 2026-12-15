#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// エディターでの再生開始時に、シーン・カメラ・入力の状態を記録する。
/// </summary>
public static class EditorPlayDiagnostics
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        var go = new GameObject("~EditorPlayDiagnostics");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<EditorPlayDiagnosticsRunner>();
    }
}

public class EditorPlayDiagnosticsRunner : MonoBehaviour
{
    private float timer;
    private int frameCount;
    private bool loggedAt5s;
    private bool legacyKeyLogged;
    private bool legacyMouseLogged;
    private bool newInputLogged;
    private float lastPeriodicLog = -10f;

    void Start()
    {
        LogState("再生開始時");
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnSceneLoaded(Scene s, LoadSceneMode m)
    {
        Debug.Log($"[診断] シーン「{s.name}」を読み込みました（開始から{timer:F1}秒）。");
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        timer += dt;
        frameCount++;

        // ゲーム内時間の倍率に影響されない実際のフレーム間隔を調べる。
        if (dt > 0.5f)
        {
            Debug.LogWarning($"[診断] 第{frameCount}フレームの処理に{dt:F1}秒かかりました（開始から{timer:F1}秒）。");
        }

        if (!loggedAt5s && timer > 5f)
        {
            loggedAt5s = true;
            LogState("開始から5秒後");
        }

        // 入力が届かない原因を切り分けるため、フォーカスとロゴの状態を定期的に記録する。
        if (timer - lastPeriodicLog >= 2f)
        {
            lastPeriodicLog = timer;
            LogPeriodic();
        }

        // 従来の入力方式では、キーとマウスの初回入力を個別に記録する。
        if (!legacyKeyLogged && Input.anyKeyDown && !Input.GetMouseButtonDown(0) && !Input.GetMouseButtonDown(1))
        {
            legacyKeyLogged = true;
            Debug.Log($"[診断] Input Managerでキー入力を検出しました（開始から{timer:F1}秒）。");
        }
        if (!legacyMouseLogged && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)))
        {
            legacyMouseLogged = true;
            Debug.Log($"[診断] Input Managerでマウスのクリックを検出しました（開始から{timer:F1}秒）。");
        }

#if ENABLE_INPUT_SYSTEM
        // 新しい入力方式でも同じ操作を検出できたかを照合する。
        var kb = UnityEngine.InputSystem.Keyboard.current;
        var ms = UnityEngine.InputSystem.Mouse.current;
        bool newPressed = (kb != null && kb.anyKey.wasPressedThisFrame) ||
                          (ms != null && (ms.leftButton.wasPressedThisFrame || ms.rightButton.wasPressedThisFrame));
        if (!newInputLogged && newPressed)
        {
            newInputLogged = true;
            Debug.Log($"[診断] Input Systemで入力を検出しました（開始から{timer:F1}秒）。");
        }
#endif
    }

    void LogPeriodic()
    {
        string win = UnityEditor.EditorWindow.focusedWindow != null
            ? UnityEditor.EditorWindow.focusedWindow.titleContent.text
            : "（なし）";
        string line = $"[診断] 経過={timer:F0}秒、フレーム数={frameCount}、アプリのフォーカス={Application.isFocused}、選択中のウィンドウ={win}";

        var splash = FindObjectOfType<SplashScreenManager>();
        if (splash != null && splash.logoImage != null)
        {
            var img = splash.logoImage;
            string sprite = img.sprite != null ? img.sprite.name : "（なし）";
            line += $" ／ ロゴの有効状態={img.gameObject.activeSelf}、スプライト={sprite}、不透明度={img.color.a:F2}";
            if (splash.canvas != null)
            {
                line += $"、キャンバスの位置={splash.canvas.transform.position}、Xスケール={splash.canvas.transform.localScale.x:F4}";
            }
        }

        Debug.Log(line);
    }

    void LogState(string tag)
    {
        Debug.Log($"[診断・{tag}] 現在のシーン={SceneManager.GetActiveScene().name}");
        Debug.Log($"[診断・{tag}] Time.timeScale={Time.timeScale}");

        Camera[] cams = Camera.allCameras;
        if (cams.Length == 0)
        {
            Debug.LogWarning($"[診断・{tag}] 有効なカメラがありません。");
        }
        else
        {
            foreach (Camera c in cams)
            {
                Debug.Log($"[診断・{tag}] カメラ={c.name}、出力先={c.targetDisplay}、描画順={c.depth}、位置={c.transform.position}");
            }
        }

        Debug.Log($"[診断・{tag}] SteamVRの初期化状態={Valve.VR.SteamVR.initializedState}");
        var player = Valve.VR.InteractionSystem.Player.instance;
        if (player != null)
        {
            bool vrRig = player.rigSteamVR != null && player.rigSteamVR.activeSelf;
            bool fallbackRig = player.rig2DFallback != null && player.rig2DFallback.activeSelf;
            Debug.Log($"[診断・{tag}] Playerを検出しました。VRリグの有効状態={vrRig}、2Dフォールバックリグの有効状態={fallbackRig}");
        }
        else
        {
            Debug.Log($"[診断・{tag}] このシーンにPlayer（VRリグ）はありません。");
        }

        var listeners = FindObjectsOfType<AudioListener>();
        Debug.Log($"[診断・{tag}] AudioListener数={listeners.Length}、音量={AudioListener.volume}、一時停止={AudioListener.pause}" +
                  (UnityEditor.EditorUtility.audioMasterMute ? "（エディターの「Mute Audio」が有効です）" : ""));
    }
}
#endif
