using System.Collections.Generic;

/// <summary>
/// 1つの出来事を中心にした、撮影順の録画画像。
/// 通知を受けた時点で撮影済みの画像を「直前」、その後に撮影した画像を「直後」とする。
/// </summary>
public class HighlightClip
{
    public HighlightEvent Event { get; }
    public IReadOnlyList<ReplayFrame> Frames => frames;

    /// <summary>直後の画像が必要な枚数に達していない間は true。</summary>
    public bool IsRecording => remainingAfterFrames > 0;

    private readonly List<ReplayFrame> frames;
    private int remainingAfterFrames;

    /// <summary>リングバッファに残っている画像を「直前」として確保する。</summary>
    internal HighlightClip(HighlightEvent highlightEvent, ReplayRingBuffer recentFrames, int afterFrameCount)
    {
        Event = highlightEvent;
        remainingAfterFrames = afterFrameCount;
        frames = new List<ReplayFrame>(recentFrames.Count + afterFrameCount);
        try
        {
            for (int i = 0; i < recentFrames.Count; i++) AddFrame(recentFrames[i]);
        }
        catch
        {
            // 作成に失敗した場面は誰にも渡らないため、ここまでに確保した画像を手放す。
            Release();
            throw;
        }
    }

    /// <summary>通知を受けた後に撮影した画像を加える。</summary>
    internal void AddAfterFrame(ReplayFrame frame)
    {
        // イベントと同じフレームでも、通知を受けた後に撮影した画像は「直後」に含める。
        if (!IsRecording) return;
        AddFrame(frame);
        remainingAfterFrames--;
    }

    /// <summary>必要な枚数に達していなくても、撮影済みの画像だけで録画を終える。</summary>
    internal void StopRecording() => remainingAfterFrames = 0;

    /// <summary>使用中の画像をすべて手放す。</summary>
    internal void Release()
    {
        foreach (ReplayFrame frame in frames) frame.Release();
        frames.Clear();
        remainingAfterFrames = 0;
    }

    private void AddFrame(ReplayFrame frame)
    {
        // リングバッファが先に手放しても、この場面が終わるまで画像を残す。
        frame.Retain();
        try
        {
            frames.Add(frame);
        }
        catch
        {
            // 追加に失敗した場合は、この場面のために増やした参照だけを戻す。
            frame.Release();
            throw;
        }
    }
}
