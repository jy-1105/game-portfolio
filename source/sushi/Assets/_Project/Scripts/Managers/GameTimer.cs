using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using TMPro;

/// <summary>
/// 制限時間が切れたら注文の受付を止め、スコアと録画画像をリザルトシーンに引き継ぐ。
/// </summary>
public class GameTimer : MonoBehaviour
{
    public static GameTimer Instance { get; private set; }

    [Header("時間")]
    [SerializeField] private float timeLimit = 90f;
    [SerializeField] private TextMeshProUGUI timerText;

    [Header("終了処理")]
    [SerializeField] private ScoreManager scoreManager;
    [SerializeField] private ReplayRecorder replayRecorder;
    [SerializeField] private AudioClip timeUpSound;
    [Tooltip("時間切れからリザルトへ移るまでの秒数")]
    [SerializeField] private float resultTransitionDelay = 1.5f;
    [SerializeField] private string resultSceneName = "resultScene";

    public bool IsPlaying { get; private set; }
    public float RemainingTime { get; private set; }

    /// <summary>プレイの終了を通知する。この時点では、今回の結果はまだ PlayResult.Latest に反映されていない。</summary>
    public event Action PlayEnded;

    // 全員が同じ時計を使う。終了フレームでも、終了時刻より先へは進めない。
    // 値は Time.timeAsDouble と同じ基準の時刻で、プレイ開始からの経過秒ではない。
    internal double EndTime { get; private set; } = double.PositiveInfinity;
    internal double CurrentTime => Math.Min(Time.timeAsDouble, EndTime);
    // 終了時刻に達したフレームでは IsPlaying がまだ true のため、受付の判定にはこちらを使う。一時停止中かどうかは含まない。
    internal bool CanPlay => IsPlaying && CurrentTime < EndTime;
    internal event Action<double> TimeAdvanced;

    private int shownSeconds = -1;

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError($"[{nameof(GameTimer)}] シーンに2つ以上置かれています。「{name}」は使いません。", this);
            enabled = false;
            return;
        }

        Instance = this;
        RemainingTime = timeLimit;
        IsPlaying = true;
    }

    private void Start()
    {
        EndTime = Time.timeAsDouble + Math.Max(0f, timeLimit);
        UpdateTimerText();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (!IsPlaying) return;

        double now = CurrentTime;
        RemainingTime = (float)(EndTime - now);
        UpdateTimerText();

        // 終了時刻までの減点と注文の期限を確定してから、結果を一度だけ渡す。
        scoreManager.SettleUntil(now);
        TimeAdvanced?.Invoke(now);
        if (now >= EndTime) StartCoroutine(EndPlay());
    }

    private IEnumerator EndPlay()
    {
        IsPlaying = false;
        PlayEnded?.Invoke();

        PlayResult.Publish(scoreManager.FinishPlay(), replayRecorder.StopAndTakeClips(), replayRecorder.RecordInterval);
        GameFx.PlaySound(timeUpSound, transform.position);

        yield return new WaitForSeconds(resultTransitionDelay);
        SceneManager.LoadScene(resultSceneName);
    }

    private void UpdateTimerText()
    {
        int seconds = Mathf.CeilToInt(RemainingTime);
        if (seconds == shownSeconds) return;

        shownSeconds = seconds;
        timerText.text = $"{seconds / 60:00}:{seconds % 60:00}";
    }
}
