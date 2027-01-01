/// <summary>
/// ハイライトの種類。値がそのまま優先度になり、大きいほど残りやすい。
/// </summary>
public enum HighlightKind
{
    None = 0,         // ハイライトがないときの代替リプレイ
    Delivery = 1,     // 配膳成功
    WasabiDefeat = 2, // わさびでクレーマーを撃退
    Streak = 3,       // 連続配膳成功
    LongThrow = 4,    // ロングスロー成功
    LastSecond = 5,   // 終了間際の配膳成功
}

/// <summary>
/// ハイライトの候補になる出来事。1回の成功につき1つだけ作る。
/// </summary>
public readonly struct HighlightEvent
{
    public HighlightKind Kind { get; }

    /// <summary>発生したゲーム内時刻（秒）。GameTimer.CurrentTime と同じ基準で、一時停止中は進まない。</summary>
    public double Time { get; }

    public int Priority => (int)Kind;

    public HighlightEvent(HighlightKind kind, double time)
    {
        Kind = kind;
        Time = time;
    }
}
