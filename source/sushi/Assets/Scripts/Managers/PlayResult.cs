using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 1回のプレイで集計した得点と配膳成績。プレイ終了時の値をリザルト画面に渡す。
/// </summary>
[System.Serializable]
public class PlayStats
{
    public int score;
    public int highScore;
    public bool isNewHighScore;
    public int servedCount;      // 正解の寿司を出した回数
    public int wrongCount;       // 違う寿司を出した回数
    public int missedCount;      // 注文の制限時間を過ぎた回数
    public float totalServiceTime;
    public float totalAngryTime; // クレーマーが1人以上いた時間。複数人いても時間は重ねて数えない。

    public float AverageServiceTime => servedCount > 0 ? totalServiceTime / servedCount : 0f;
}

/// <summary>
/// 得点・配膳成績と録画画像を、プレイシーンからリザルトシーンへ引き継ぐ。
/// </summary>
public class PlayResult
{
    /// <summary>最後に確定したプレイ結果。初回のプレイ終了前と、録画画像の解放後は null。</summary>
    public static PlayResult Latest { get; private set; }

    public PlayStats Stats { get; }
    public IReadOnlyList<RenderTexture> ReplayFrames { get; }

    private PlayResult(PlayStats stats, List<RenderTexture> replayFrames)
    {
        Stats = stats;
        ReplayFrames = replayFrames;
    }

    public static void Publish(PlayStats stats, List<RenderTexture> replayFrames)
    {
        Clear();
        Latest = new PlayResult(stats, replayFrames);
    }

    /// <summary>保持中の録画画像を解放し、前回のプレイ結果を破棄する。</summary>
    public static void Clear()
    {
        if (Latest == null) return;

        foreach (RenderTexture frame in Latest.ReplayFrames) Object.Destroy(frame);
        Latest = null;
    }
}
