using CupCaper.GameOverUI;
using UnityEngine;
using UnityEngine.SceneManagement;

// ゲームオーバーを受けて演出を開始する。非表示のキャンバスで購読が切れないよう、GameManager に配置する。
public class GameOverPresenter : MonoBehaviour
{
    [Header("ゲーム進行")]
    public GameStateManager gameStateManager;
    [Tooltip("ゲームオーバー画面を開くときに隠すHUD。")]
    public HudController hud;
    [Tooltip("ゲームオーバー画面を開くときに隠すその他のオブジェクト。")]
    public GameObject[] hideOnGameOver = new GameObject[0];

    [Header("ゲームオーバー画面")]
    public GameOverSequenceController gameOverUI;
    [Tooltip("ゲームオーバー演出の開始時にイラストへ表示する水位。")]
    [Range(0.1f, 1f)] public float visualStartingFill = 0.72f;
    [Tooltip("ゲームオーバー画面の表示中はゲーム内の時間を止める。")]
    public bool pauseGameTime = true;
    [Tooltip("ゲームオーバー画面の背景に使う、プレイ画面のぼかし画像。")]
    public ResultBackgroundBlur backgroundBlur;
    [Tooltip("ゲームオーバー時の曲を再生するコンポーネント。未設定ならシーン内で探す。")]
    public BackgroundMusicController music;

    GameStateManager boundState;
    GameOverSequenceController boundUI;
    bool shown;
    bool leaving;
    CursorLockMode savedLockState;
    bool savedCursorVisible;

    void Awake()
    {
        if (gameOverUI == null) return;
        if (transform.IsChildOf(gameOverUI.transform))
            Debug.LogWarning("GameOverPresenter: put this on GameManager, not under the game-over canvas - hiding the canvas would disable it.", this);
        // 水しぶきのカスタム描画に必要な CanvasRenderer を補う。
        if (gameOverUI.spillGraphic != null && gameOverUI.spillGraphic.GetComponent<CanvasRenderer>() == null)
            gameOverUI.spillGraphic.gameObject.AddComponent<CanvasRenderer>();
        gameOverUI.Hide();
    }

    void OnEnable() => Rebind();
    void OnDisable() => Unbind();

    public void Rebind()
    {
        Unbind();
        boundState = gameStateManager;
        boundUI = gameOverUI;
        if (boundState != null) boundState.OnGameOver += HandleGameOver;
        // ボタン側で決定音を鳴らしてから通知するため、画面遷移はこの通知だけで受ける。
        if (boundUI != null)
        {
            boundUI.onRetry.AddListener(HandleRetry);
            boundUI.onTitle.AddListener(HandleTitle);
        }
    }

    void Unbind()
    {
        if (boundState != null) boundState.OnGameOver -= HandleGameOver;
        if (boundUI != null)
        {
            boundUI.onRetry.RemoveListener(HandleRetry);
            boundUI.onTitle.RemoveListener(HandleTitle);
        }
        boundState = null;
        boundUI = null;
    }

    void HandleGameOver(GameOverReason reason)
    {
        if (shown) return;
        shown = true;

        if (hud != null) hud.gameObject.SetActive(false);
        foreach (GameObject go in hideOnGameOver)
            if (go != null) go.SetActive(false);

        savedLockState = Cursor.lockState;
        savedCursorVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (pauseGameTime && gameStateManager != null) gameStateManager.FreezeTime();

        BackgroundMusicController bgm = Music;
        if (bgm != null) bgm.PlayGameOverIntro();

        if (gameOverUI == null)
        {
            Debug.LogWarning("GameOverPresenter: no GameOverSequenceController assigned; game-over screen not shown.", this);
            return;
        }
        // 停止中でもカメラだけを描画し、HUDを含まない背景を作る。
        if (backgroundBlur != null) backgroundBlur.Capture();
        ActivateParents(gameOverUI.transform);
        gameOverUI.Show(Mathf.Max(0.1f, visualStartingFill));
    }

    void HandleRetry()
    {
        if (!BeginLeaving()) return;
        if (gameStateManager != null)
        {
            gameStateManager.RestartScene();
        }
        else
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
    }

    void HandleTitle()
    {
        if (!BeginLeaving()) return;
        if (gameStateManager != null)
        {
            gameStateManager.ReturnToTitle();
        }
        else
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
    }

    BackgroundMusicController Music
    {
        get
        {
            if (music != null) return music;
            foreach (BackgroundMusicController candidate in FindObjectsOfType<BackgroundMusicController>(true))
                if (candidate.gameObject.scene == gameObject.scene) return music = candidate;
            return null;
        }
    }

    bool BeginLeaving()
    {
        if (leaving) return false;
        leaving = true;
        BackgroundMusicController bgm = Music;
        if (bgm != null) bgm.StopGameOverMusic();
        Cursor.lockState = savedLockState;
        Cursor.visible = savedCursorVisible;
        return true;
    }

    static void ActivateParents(Transform t)
    {
        for (Transform p = t.parent; p != null; p = p.parent)
            if (!p.gameObject.activeSelf) p.gameObject.SetActive(true);
    }
}
