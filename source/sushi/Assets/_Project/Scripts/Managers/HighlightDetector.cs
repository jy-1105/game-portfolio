using UnityEngine;

/// <summary>
/// 配膳や撃退の結果からハイライトの種類を決め、録画側に渡す。
/// リプレイ専用の判定で、得点や注文の処理には影響しない。
/// </summary>
public class HighlightDetector : MonoBehaviour
{
    public static HighlightDetector Instance { get; private set; }

    [SerializeField] private GameTimer gameTimer;
    [SerializeField] private ReplayRecorder replayRecorder;

    [Header("判定")]
    [Tooltip("残り時間がこの秒数以下の配膳を「終了間際」とする")]
    [Min(0f)] [SerializeField] private float lastSecondsThreshold = 5f;
    [Tooltip("投げた位置から配膳時の位置までの直線距離（m）がこの値以上なら「ロングスロー」とする")]
    [Min(0f)] [SerializeField] private float longThrowDistance = 1.5f;
    [Tooltip("この回数以上続けて成功した配膳を「連続配膳」とする")]
    [Min(2)] [SerializeField] private int streakThreshold = 3;

    private int streak;

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError($"[{nameof(HighlightDetector)}] シーンに2つ以上置かれています。「{name}」は使いません。", this);
            enabled = false;
            return;
        }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public void RegisterDelivery(float throwDistance)
    {
        // 終了時刻に達した後の成功は、連続回数にもハイライトにも含めない。
        if (!gameTimer.CanPlay) return;

        // 種類の判定と発生時刻に同じ時刻を使う。表示用の RemainingTime は、物理演算の時点では前のフレームの値になる。
        double now = gameTimer.CurrentTime;
        streak++;
        Record(ClassifyDelivery(throwDistance, (float)(gameTimer.EndTime - now)), now);
    }

    /// <summary>誤配膳と注文の時間切れで、連続成功を途切れさせる。</summary>
    public void RegisterMiss() => streak = 0;

    public void RegisterWasabiDefeat()
    {
        if (gameTimer.CanPlay) Record(HighlightKind.WasabiDefeat, gameTimer.CurrentTime);
    }

    // 複数の条件を満たしても1つの配膳からは1場面だけ作るため、優先度の高い順に調べる。
    private HighlightKind ClassifyDelivery(float throwDistance, float remainingSeconds)
    {
        if (remainingSeconds <= lastSecondsThreshold) return HighlightKind.LastSecond;
        if (throwDistance >= longThrowDistance) return HighlightKind.LongThrow;
        if (streak >= streakThreshold) return HighlightKind.Streak;
        return HighlightKind.Delivery;
    }

    private void Record(HighlightKind kind, double time) => replayRecorder.RecordHighlight(new HighlightEvent(kind, time));
}
