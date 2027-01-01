using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using Unity.Profiling;
using UnityEngine;

/// <summary>
/// 優先度と時間の重なりから、残すハイライトを選ぶ。
/// 新しい候補は、直後の画像を1枚保存できるまで保留する。それまでは確定済みの場面を手放さない。
/// 保持数は数個なので、並べ替えや優先度付きキューを使わず毎回すべて調べる。
/// </summary>
internal class HighlightSelector
{
    private static readonly ProfilerMarker ConfirmMarker = new ProfilerMarker("HighlightSelector.Confirm");

    // 確定済みの場面。
    private readonly List<HighlightClip> clips;
    // 保留中の候補がすべて直後の画像を保存できたときに残す場面。確定済みの場面と、保留中の候補が混ざる。
    private readonly List<HighlightClip> planned;
    private readonly int maxClips;
    private readonly double clipDuration;
    private bool hasPending;

    /// <summary>確定済みのハイライト。直後の画像をまだ録画している場面も含む。</summary>
    public IReadOnlyList<HighlightClip> Clips => clips;

    /// <param name="clipDuration">1場面の長さ（直前と直後の合計秒数）</param>
    public HighlightSelector(int maxClips, double clipDuration)
    {
        this.maxClips = Math.Max(1, maxClips);
        this.clipDuration = clipDuration;
        clips = new List<HighlightClip>(this.maxClips);
        planned = new List<HighlightClip>(this.maxClips);
    }

    /// <summary>
    /// 候補を受け付け、残す価値があれば直前の画像を確保して true を返す。
    /// 置き換えられる場面は、候補が直後の画像を1枚保存するまで手放さない。
    /// </summary>
    /// <param name="afterFrameCount">直後に撮影する枚数。0 なら撮影を待たずに確定する。</param>
    public bool TryAdd(HighlightEvent candidate, ReplayRingBuffer recentFrames, int afterFrameCount)
    {
        bool waitsForCapture = afterFrameCount > 0;
        // 直前だけを残す設定で画像が1枚もなければ、再生できない場面と既存の場面を入れ替えてしまう。
        if (!waitsForCapture && recentFrames.Count == 0) return false;
        if (!CanAdd(candidate, out int weakest)) return false;

        // 作成に失敗しても planned を元のまま残せるよう、直前の画像を確保してから場所を空ける。
        var clip = new HighlightClip(candidate, recentFrames, afterFrameCount);
        MakeRoom(candidate, weakest);
        planned.Add(clip);
        hasPending = true;
        if (!waitsForCapture) ConfirmPending();
        return true;
    }

    /// <summary>
    /// 撮影に成功した画像を録画中の全場面に加え、保留中の候補を確定する。
    /// 1つの場面が失敗しても残りの場面の録画を続け、最後に元の例外を投げる。
    /// </summary>
    public void AddCapturedFrame(ReplayFrame frame)
    {
        ExceptionDispatchInfo failure = null;
        for (int i = 0; i < clips.Count; i++) TryAddAfterFrame(clips[i], frame, ref failure);

        if (hasPending)
        {
            // 候補に直後の画像を1枚保存できるまで、元の場面を残す。失敗した候補は次の撮影でやり直す。
            bool isReady = true;
            for (int i = 0; i < planned.Count; i++)
            {
                if (!clips.Contains(planned[i])) isReady &= TryAddAfterFrame(planned[i], frame, ref failure);
            }
            if (isReady) ConfirmPending();
        }
        failure?.Throw();
    }

    private static bool TryAddAfterFrame(HighlightClip clip, ReplayFrame frame, ref ExceptionDispatchInfo failure)
    {
        try
        {
            clip.AddAfterFrame(frame);
            return true;
        }
        catch (Exception e)
        {
            // 呼び出し元に投げられる例外は1つだけなので、2件目以降はここで記録する。
            if (failure == null) failure = ExceptionDispatchInfo.Capture(e);
            else Debug.LogException(e);
            return false;
        }
    }

    /// <summary>確定済みのハイライトを所有権ごと渡す。確定できなかった候補は、ここで破棄する。</summary>
    public List<HighlightClip> TakeAll()
    {
        foreach (HighlightClip clip in planned)
        {
            if (!clips.Contains(clip)) clip.Release();
        }
        planned.Clear();
        hasPending = false;

        var taken = new List<HighlightClip>(clips);
        clips.Clear();
        foreach (HighlightClip clip in taken) clip.StopRecording();
        return taken;
    }

    // 候補は1件ずつ planned に反映してあるため、clips との差だけを入れ替える。
    private void ConfirmPending()
    {
        using (ConfirmMarker.Auto())
        {
            for (int i = 0; i < clips.Count; i++)
            {
                if (!planned.Contains(clips[i])) clips[i].Release();
            }
            clips.Clear();
            clips.AddRange(planned);
            hasPending = false;
        }
    }

    // 候補を残す価値があるかを、planned を変えずに調べる。優先度が同じなら、後から起きた出来事を優先する。
    // weakest は、重なる場面がなく満杯のときに譲る場面の番号。それ以外は -1。
    private bool CanAdd(HighlightEvent candidate, out int weakest)
    {
        weakest = -1;
        // 重なる場面が1つでも上回っていれば、何も消さずに見送る。
        bool overlaps = false;
        foreach (HighlightClip clip in planned)
        {
            if (!Overlaps(clip.Event, candidate)) continue;
            if (clip.Event.Priority > candidate.Priority) return false;
            overlaps = true;
        }

        if (overlaps || planned.Count < maxClips) return true;

        weakest = FindWeakest();
        return planned[weakest].Event.Priority <= candidate.Priority;
    }

    private void MakeRoom(HighlightEvent candidate, int weakest)
    {
        if (weakest >= 0)
        {
            RemovePlannedAt(weakest);
            return;
        }

        // 同じ場面を繰り返し再生しないよう、重なる場面をまとめて新しい場面に置き換える。
        for (int i = planned.Count - 1; i >= 0; i--)
        {
            if (Overlaps(planned[i].Event, candidate)) RemovePlannedAt(i);
        }
    }

    // 実際に撮影できた枚数にかかわらず、発生時刻の差が設定した録画時間より短ければ、区間が重なるとみなす。
    // 差が録画時間と等しければ、前の終わりと次の始まりが接するだけなので両方を残す。
    private bool Overlaps(HighlightEvent a, HighlightEvent b) => Math.Abs(a.Time - b.Time) < clipDuration;

    // 優先度が最も低い場面を選ぶ。同じ優先度なら古い場面を選ぶ。
    private int FindWeakest()
    {
        int weakest = 0;
        for (int i = 1; i < planned.Count; i++)
        {
            HighlightEvent current = planned[i].Event;
            HighlightEvent weakestEvent = planned[weakest].Event;
            if (current.Priority < weakestEvent.Priority || (current.Priority == weakestEvent.Priority && current.Time < weakestEvent.Time)) weakest = i;
        }
        return weakest;
    }

    private void RemovePlannedAt(int index)
    {
        // 確定済みの場面は、保留中の候補が無効になったときに戻せるよう、画像を手放さない。
        if (!clips.Contains(planned[index])) planned[index].Release();
        planned.RemoveAt(index);
    }
}
