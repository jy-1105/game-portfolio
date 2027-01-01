using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

/// <summary>
/// プレイ画面を一定間隔で縮小して記録し、成功の直前と直後をハイライトとして残す。
/// 画像は GPU 上の RenderTexture のまま扱い、CPU へは読み戻さない。
/// </summary>
public class ReplayRecorder : MonoBehaviour
{
    private static readonly ProfilerMarker CaptureMarker = new ProfilerMarker("ReplayRecorder.Capture");
    private static readonly ProfilerMarker HighlightMarker = new ProfilerMarker("ReplayRecorder.RecordHighlight");

    [Header("録画")]
    [Tooltip("保存する間隔（秒）")]
    [Min(0.02f)] [SerializeField] private float recordInterval = 0.2f;
    [Tooltip("保存する画像の幅。高さは画面の縦横比から決める")]
    [Min(16)] [SerializeField] private int frameWidth = 480;
    [Tooltip("環境によって画像が上下逆になる場合にオンにする")]
    [SerializeField] private bool flipVertically;

    [Header("ハイライト")]
    [Tooltip("成功の直前を残す秒数")]
    [Min(0.1f)] [SerializeField] private float secondsBeforeEvent = 3f;
    [Tooltip("成功の直後を残す秒数")]
    [Min(0f)] [SerializeField] private float secondsAfterEvent = 2f;
    [Tooltip("残すハイライトの最大数")]
    [Min(1)] [SerializeField] private int maxHighlights = 3;

    private readonly ReplayFramePool pool = new ReplayFramePool();
    private ReplayRingBuffer recentFrames;
    private HighlightSelector selector;
    private RenderTexture captureBuffer;
    private Coroutine recordRoutine;

    public float RecordInterval => recordInterval;

    /// <summary>処理落ちで撮影できなかった回数。</summary>
    public int MissedCaptureCount { get; private set; }

    /// <summary>画像を作れなかったなどの理由で、撮影に失敗した回数。</summary>
    public int FailedCaptureCount { get; private set; }

    /// <summary>録画に使っている縮小画像の枚数。</summary>
    public int TextureCount => pool.TextureCount;

    private bool IsRecording => recordRoutine != null;

    private void Start()
    {
        recentFrames = new ReplayRingBuffer(ToFrameCount(secondsBeforeEvent));
        selector = new HighlightSelector(maxHighlights, secondsBeforeEvent + secondsAfterEvent);
        recordRoutine = StartCoroutine(RecordLoop());
    }

    private int ToFrameCount(float seconds) => Mathf.RoundToInt(seconds / recordInterval);

    private IEnumerator RecordLoop()
    {
        var endOfFrame = new WaitForEndOfFrame();
        // ゲーム内時刻を基準にするため、一時停止中は撮影の予定も進まない。
        double nextCaptureTime = Time.timeAsDouble + recordInterval;

        while (true)
        {
            yield return endOfFrame;
            // 撮影の予定と一時停止が重なった場合、メニューを録画に残さない。
            if (Time.timeScale <= 0f || Time.timeAsDouble < nextCaptureTime) continue;

            using (CaptureMarker.Auto()) TryCaptureFrame();

            // 前回の撮影時刻ではなく予定時刻に足し、フレームの端数で録画が遅れていくのを防ぐ。
            nextCaptureTime += recordInterval;
            while (nextCaptureTime <= Time.timeAsDouble)
            {
                nextCaptureTime += recordInterval;
                MissedCaptureCount++;
            }
        }
    }

    // 例外でコルーチンが止まると以降の録画がすべて失われるため、記録を残して次の予定から撮影を続ける。
    private void TryCaptureFrame()
    {
        try
        {
            CaptureFrame();
        }
        catch (Exception e)
        {
            FailedCaptureCount++;
            Debug.LogException(e, this);
        }
    }

    private void CaptureFrame()
    {
        if (Screen.width <= 0 || Screen.height <= 0) return;

        EnsureCaptureBufferMatchesScreen();
        ScreenCapture.CaptureScreenshotIntoRenderTexture(captureBuffer);

        int height = Mathf.Max(1, Mathf.RoundToInt(frameWidth * (float)captureBuffer.height / captureBuffer.width));
        recentFrames.MakeRoom();
        ReplayFrame frame = pool.Rent(frameWidth, height);
        bool isStored = false;
        try
        {
            if (flipVertically)
            {
                Graphics.Blit(captureBuffer, frame.Texture, new Vector2(1f, -1f), new Vector2(0f, 1f));
            }
            else
            {
                Graphics.Blit(captureBuffer, frame.Texture);
            }
            // GPU 上に作れなかった場合、Blit は例外を出さない。空の画像でハイライトを確定しないよう、ここで確かめる。
            if (!frame.Texture.IsCreated()) throw new InvalidOperationException("録画画像を作成できませんでした。");

            frame.CapturedAt = Time.timeAsDouble;
            recentFrames.Add(frame);
            isStored = true;
        }
        finally
        {
            // リングバッファに渡した後の参照は、リングバッファが手放す。
            if (!isStored) frame.Release();
        }
        selector.AddCapturedFrame(frame);
    }

    private void EnsureCaptureBufferMatchesScreen()
    {
        if (captureBuffer != null && captureBuffer.width == Screen.width && captureBuffer.height == Screen.height) return;

        ReleaseCaptureBuffer();
        captureBuffer = new RenderTexture(Screen.width, Screen.height, 0) { name = "ReplayCaptureBuffer" };
    }

    /// <summary>
    /// 残す価値がある出来事なら、直前の画像を確保して候補として受け付ける。
    /// 次の撮影を待たずにゲームが終わることがあるため、直後の画像を1枚撮影するまで元の場面を残す。
    /// </summary>
    public void RecordHighlight(HighlightEvent highlightEvent)
    {
        // 時間切れの後、リザルトへ移るまでの出来事は対象にしない。
        if (!IsRecording) return;

        using (HighlightMarker.Auto())
        {
            // 直前の画像には、リングバッファに残っているものだけを使う。
            selector.TryAdd(highlightEvent, recentFrames, ToFrameCount(secondsAfterEvent));
        }
    }

    /// <summary>
    /// 録画を止め、発生順に並べたハイライトを渡す。直後を1枚以上撮影した場面は、撮影済みの画像だけで完成とする。
    /// ハイライトがなければ最後の数秒を代わりに渡す。以降の解放は PlayResult が引き受ける。
    /// </summary>
    public List<HighlightClip> StopAndTakeClips()
    {
        if (!IsRecording) return new List<HighlightClip>();
        StopCoroutine(recordRoutine);
        recordRoutine = null;

        List<HighlightClip> clips = selector.TakeAll();
        if (clips.Count == 0)
        {
            clips.Add(new HighlightClip(new HighlightEvent(HighlightKind.None, Time.timeAsDouble), recentFrames, 0));
        }
        // 最初の撮影より前に終わった場合など、再生できる画像がない場面は渡さない。
        clips.RemoveAll(clip => clip.Frames.Count == 0);
        clips.Sort((a, b) => a.Event.Time.CompareTo(b.Event.Time));

        // 渡した場面が参照する画像だけを残し、それ以外はシーンを移る前に破棄する。
        ReleaseWorkingTextures();
        return clips;
    }

    private void OnDestroy()
    {
        // 途中でタイトルに戻った場合は、録画した場面もここで破棄する。
        if (selector != null)
        {
            foreach (HighlightClip clip in selector.TakeAll()) clip.Release();
        }
        ReleaseWorkingTextures();
    }

    private void ReleaseWorkingTextures()
    {
        recentFrames?.Clear();
        pool.Close();
        ReleaseCaptureBuffer();
    }

    private void ReleaseCaptureBuffer()
    {
        if (captureBuffer == null) return;
        Destroy(captureBuffer);
        captureBuffer = null;
    }
}
