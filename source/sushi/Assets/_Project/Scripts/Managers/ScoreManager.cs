using System;
using UnityEngine;

/// <summary>
/// 配膳とクレーマーによる得点の変化を集計し、表示用に通知する。
/// </summary>
public class ScoreManager : MonoBehaviour
{
    public static ScoreManager Instance { get; private set; }

    private const string HighScoreKey = "HighScore";

    [Header("クレーマー")]
    [Tooltip("クレーマー1人あたりの毎秒の減点")]
    [SerializeField] private float penaltyPerCustomerPerSecond = 10f;
    [Tooltip("溜まった減点をこの単位でまとめて反映する（演出もこの単位で1回）")]
    [Min(1)] [SerializeField] private int penaltyStep = 10;

    /// <summary>得点の変化量と、今回の加点でハイスコアを更新したかどうかを通知する。</summary>
    /// <remarks>誤配膳やクレーマーによる減点でも通知する。配膳の成功回数はこの通知から数えない。</remarks>
    public event Action<int, bool> ScoreChanged;

    public int Score => stats.score;
    public int HighScore => stats.highScore;

    private readonly PlayStats stats = new PlayStats();
    private int angryCustomerCount;
    private double pendingPenalty;
    private double settledUntil;
    private bool isFinished;

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError($"[{nameof(ScoreManager)}] シーンに2つ以上置かれています。「{name}」は使いません。", this);
            enabled = false;
            return;
        }

        Instance = this;
        stats.highScore = PlayerPrefs.GetInt(HighScoreKey, 0);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>
    /// 前回からの減点を確定する。クレーマーの人数が変わる直前、正解の加点前、各フレームの終了判定前に呼ぶ。
    /// 人数を変えた後に呼ぶと、それまでの時間にも新しい人数で減点してしまう。
    /// </summary>
    internal void SettleUntil(double now)
    {
        if (isFinished || now <= settledUntil) return;

        double elapsed = now - settledUntil;
        settledUntil = now;
        if (angryCustomerCount == 0) return;

        stats.totalAngryTime += (float)elapsed;
        pendingPenalty += penaltyPerCustomerPerSecond * angryCustomerCount * elapsed;
        int step = Math.Max(1, penaltyStep);
        // 小数の誤差で、ちょうど一単位に達した減点が次回に回るのを防ぐ。
        int steps = (int)Math.Floor((pendingPenalty + 1e-9) / step);
        if (steps <= 0) return;

        // 表示は一定点数ごとにまとめ、端数は次回に持ち越す。
        int penalty = steps * step;
        pendingPenalty = Math.Max(0d, pendingPenalty - penalty);
        AddScore(-penalty);
    }

    public void RegisterAngryCustomer()
    {
        GameTimer timer = GameTimer.Instance;
        if (isFinished || timer == null || !timer.CanPlay) return;

        SettleUntil(timer.CurrentTime);
        angryCustomerCount++;
    }

    public void UnregisterAngryCustomer()
    {
        if (angryCustomerCount == 0) return;

        GameTimer timer = GameTimer.Instance;
        if (timer != null) SettleUntil(timer.CurrentTime);
        angryCustomerCount--;
    }

    public void RegisterCorrect(int points, float serviceTime)
    {
        GameTimer timer = GameTimer.Instance;
        // タイマーがなければ減点の時計も進まないため、確定済みの時刻のまま加点する。
        RegisterCorrectAt(points, serviceTime, timer != null ? timer.CurrentTime : settledUntil);
    }

    /// <summary>配膳が確定した時刻を指定して加点する。</summary>
    /// <param name="serviceTime">注文の受付から配膳までの秒数</param>
    /// <param name="deliveredAt">配膳が確定したゲーム内時刻（秒）。GameTimer.CurrentTime と同じ基準</param>
    internal void RegisterCorrectAt(int points, float serviceTime, double deliveredAt)
    {
        if (isFinished) return;

        // 加点を先に処理すると、同じ時刻に確定した減点を反映する前の得点がハイスコアに残ってしまう。
        // そのため、配膳が確定した時刻までの減点を先に反映する。
        SettleUntil(deliveredAt);

        stats.servedCount++;
        stats.totalServiceTime += serviceTime;
        AddScore(points);
    }

    public void RegisterWrong(int penalty)
    {
        if (isFinished) return;

        stats.wrongCount++;
        AddScore(-penalty);
    }

    public void RegisterTimeout(int penalty)
    {
        if (isFinished) return;

        stats.missedCount++;
        AddScore(-penalty);
    }

    /// <summary>
    /// 集計を確定し、プレイ中に更新したハイスコアを保存する。
    /// </summary>
    public PlayStats FinishPlay()
    {
        if (isFinished) return stats;
        isFinished = true;

        if (stats.isNewHighScore)
        {
            PlayerPrefs.SetInt(HighScoreKey, stats.highScore);
            PlayerPrefs.Save();
        }
        return stats;
    }

    private void AddScore(int delta)
    {
        stats.score += delta;

        bool brokeRecord = stats.score > stats.highScore;
        if (brokeRecord)
        {
            stats.highScore = stats.score;
            stats.isNewHighScore = true;
        }

        ScoreChanged?.Invoke(delta, brokeRecord);
    }
}
