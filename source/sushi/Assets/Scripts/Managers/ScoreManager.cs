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

    /// <summary>得点の変化量と、この加点でハイスコアを超えたかどうかを通知する。</summary>
    public event Action<int, bool> ScoreChanged;

    public int Score => stats.score;
    public int HighScore => stats.highScore;

    private readonly PlayStats stats = new PlayStats();
    private int angryCustomerCount;
    private float pendingPenalty;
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

    private void Update()
    {
        if (isFinished || angryCustomerCount == 0) return;

        stats.totalAngryTime += Time.deltaTime;
        pendingPenalty += penaltyPerCustomerPerSecond * angryCustomerCount * Time.deltaTime;

        // 毎フレーム減点演出が走らないよう、端数を残して一定点数ごとに通知する。
        int steps = Mathf.FloorToInt(pendingPenalty / penaltyStep);
        if (steps > 0)
        {
            pendingPenalty -= steps * penaltyStep;
            AddScore(-steps * penaltyStep);
        }
    }

    public void RegisterAngryCustomer()
    {
        angryCustomerCount++;
    }

    public void UnregisterAngryCustomer()
    {
        angryCustomerCount = Mathf.Max(angryCustomerCount - 1, 0);
    }

    public void RegisterCorrect(int points, float serviceTime)
    {
        if (isFinished) return;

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
