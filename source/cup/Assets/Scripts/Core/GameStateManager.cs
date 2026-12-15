using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

public enum GamePlayState
{
    WaitingToStart,
    Playing,
    Paused,
    GameOver,
    Clear,
}

public enum GameOverReason
{
    WallCollision,
    WaterEmpty,
    NotEnoughWater,
}

/// <summary>プレイ状態の切り替えと、それに伴う入力・画面・経過時間を管理する。</summary>
public class GameStateManager : MonoBehaviour
{
    [Header("参照")]
    public AutoRunner90TurnController runner;
    public UIManager uiManager;
    public GameObject startPanel;
    public GameObject gameOverPanel;
    public Text gameOverText;
    public GameObject clearPanel;
    public Text clearText;

    [Header("シーン")]
    [Tooltip("「タイトルへ」で読み込むシーン。空欄なら今のシーンを読み込み直してスタート画面に戻る")]
    [SerializeField] private string titleSceneName = "";

    public string TitleSceneName => titleSceneName;

    public GamePlayState State { get; private set; } = GamePlayState.WaitingToStart;

    /// <summary>Start() を終えたか。ステージ読み込み画面が、準備完了の確認に使う。</summary>
    public bool IsInitialized { get; private set; }

    /// <summary>開始カウントダウン中に一時停止した。再開するとカウントダウンに戻る。</summary>
    public bool IsPausedBeforeStart { get; private set; }

    /// <summary>プレイ中だけ数えた経過時間（秒）。</summary>
    public float PlayTimeSeconds { get; private set; }

    public event Action OnCleared;
    public event Action<GameOverReason> OnGameOver;

    ImuCalibration gripInput;
    bool hasStageCountdown;
    bool showGripAfterPause;
    double waitingForPacketSince = -1;

    public bool UsesGripCalibration => gripInput != null && gripInput.UsesRealGrip;
    /// <summary>ポーズ画面から持ち方の調整（カップ操作とキーボード操作の切り替え）を開けるか。</summary>
    public bool OffersGripCalibration => UsesGripCalibration || (gripInput != null && CupInputMode.Keyboard);
    public bool CanBeginWithGrip => !CupGripCalibrationView.BlocksInput &&
        (!UsesGripCalibration || gripInput.CanUseGrip);

    T FindInThisScene<T>() where T : Component
    {
        foreach (T candidate in FindObjectsOfType<T>())
            if (candidate.gameObject.scene == gameObject.scene) return candidate;
        return null;
    }

    // 読み込み画面が閉じた時点で、持ち方の調整が必要か確認する。
    public void EnsureGripBeforeCountdown()
    {
        if (!IsInitialized || State != GamePlayState.WaitingToStart || StageLoadTransition.IsBusy ||
            !UsesGripCalibration || CanBeginWithGrip || CupGripCalibrationView.BlocksInput) return;
        // シーン再読込後は、同じデバイスからの初回受信を待って再接続を判定する。
        if (gripInput.GripReady && !gripInput.HasFreshGripSample)
        {
            if (waitingForPacketSince < 0) waitingForPacketSince = Time.realtimeSinceStartupAsDouble;
            if (Time.realtimeSinceStartupAsDouble - waitingForPacketSince < .75) return;
        }
        waitingForPacketSince = -1;
        CupGripCalibrationView.Show(gripInput, null, ReturnToTitle, "タイトルへ", true);
    }

    public void RecalibrateGripFromPause()
    {
        if (State != GamePlayState.Paused || !OffersGripCalibration || CupGripCalibrationView.BlocksInput) return;
        CupGripCalibrationView.Show(gripInput, null, null, "ポーズに戻る");
    }

    private void Start()
    {
        gripInput = FindInThisScene<ImuCalibration>();
        hasStageCountdown = FindInThisScene<StartCountdown>() != null;
        if (gripInput != null) gripInput.OnGripCalibrationRequested += RequestGrip;
        // 古いシーンに残る開始パネルは表示しない。
        if (startPanel != null) startPanel.SetActive(false);
        gameOverPanel.SetActive(false);
        clearPanel.SetActive(false);
        runner.SetActive(false);
        IsInitialized = true;
    }

    void OnDestroy()
    {
        if (gripInput != null) gripInput.OnGripCalibrationRequested -= RequestGrip;
    }

    private void Update()
    {
        if (State == GamePlayState.Playing) PlayTimeSeconds += Time.deltaTime;
        if (CupGripCalibrationView.BlocksInput) return;
        // 調整画面を重ねる前に、一時停止メニューへカーソル・音量・フォーカスを記録させる。
        if (showGripAfterPause)
        {
            showGripAfterPause = false;
            RecalibrateGripFromPause();
            return;
        }
        if (UsesGripCalibration && Input.GetKeyDown(KeyCode.C))
        {
            RequestGrip();
            return;
        }
        if (CanBeginWithGrip) waitingForPacketSince = -1;
        HandleShortcutKeys();
    }

    void RequestGrip()
    {
        if (!isActiveAndEnabled || !UsesGripCalibration || CupGripCalibrationView.BlocksInput) return;
        if (State == GamePlayState.Playing)
        {
            TogglePause();
            showGripAfterPause = true;
        }
        else if (State == GamePlayState.Paused) RecalibrateGripFromPause();
        else if (State == GamePlayState.WaitingToStart && !StageLoadTransition.IsBusy)
            CupGripCalibrationView.Show(gripInput, null, ReturnToTitle, "タイトルへ");
    }

    private void HandleShortcutKeys()
    {
        switch (State)
        {
            case GamePlayState.WaitingToStart:
                if (Input.GetKeyDown(KeyCode.W)) BeginPlaying();
                break;
            case GamePlayState.Playing:
            case GamePlayState.Paused:
                if (Input.GetKeyDown(KeyCode.P)) TogglePause();
                break;
            case GamePlayState.GameOver:
            case GamePlayState.Clear:
                if (Input.GetKeyDown(KeyCode.R)) RestartScene();
                break;
        }
    }

    public void BeginPlaying() => StartRun(false);

    public void BeginAfterCountdown() => StartRun(true);

    void StartRun(bool countdownFinished)
    {
        if (!IsInitialized || State != GamePlayState.WaitingToStart || !CanBeginWithGrip) return;
        if (UsesGripCalibration && hasStageCountdown && !countdownFinished) return;
        if (StageLoadTransition.IsBusy) return;

        State = GamePlayState.Playing;
        if (startPanel != null) startPanel.SetActive(false);
        runner.SetActive(true);
    }

    public void TogglePause()
    {
        if (CupGripCalibrationView.BlocksInput) return;
        if (State == GamePlayState.Playing)
        {
            State = GamePlayState.Paused;
            FreezeTime();
        }
        else if (State == GamePlayState.WaitingToStart)
        {
            if (!IsInitialized || StageLoadTransition.IsBusy) return;
            IsPausedBeforeStart = true;
            State = GamePlayState.Paused;
            FreezeTime();
        }
        else if (State == GamePlayState.Paused)
        {
            State = IsPausedBeforeStart ? GamePlayState.WaitingToStart : GamePlayState.Playing;
            IsPausedBeforeStart = false;
            Time.timeScale = 1f;
        }
    }

    public void TriggerGameOver(GameOverReason reason)
    {
        if (State != GamePlayState.Playing) return;

        State = GamePlayState.GameOver;
        runner.SetActive(false);
        uiManager.ShowGameOver(gameOverText, reason);
        gameOverPanel.SetActive(true);
        OnGameOver?.Invoke(reason);
    }

    /// <summary>スコアを出さずにクリアにする。</summary>
    public void TriggerClear() => Clear(null);

    /// <summary>残った水の割合（0〜1）をスコアとして表示し、クリアにする。</summary>
    public void TriggerClear(float remainingWaterRatio) => Clear(remainingWaterRatio);

    public void RestartScene()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    public void ReturnToTitle()
    {
        if (string.IsNullOrEmpty(titleSceneName))
        {
            RestartScene();
            return;
        }

        Time.timeScale = 1f;
        SceneManager.LoadScene(titleSceneName);
    }

    public void FreezeTime()
    {
        Time.timeScale = 0f;
    }

    private void Clear(float? remainingWaterRatio)
    {
        if (State != GamePlayState.Playing) return;

        State = GamePlayState.Clear;
        runner.SetActive(false);

        if (remainingWaterRatio.HasValue) uiManager.ShowClear(clearText, remainingWaterRatio.Value);
        else uiManager.ShowClear(clearText);

        clearPanel.SetActive(true);
        OnCleared?.Invoke();
    }
}
