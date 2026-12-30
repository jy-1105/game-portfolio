using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// リザルト用に、プレイ画面を一定間隔で縮小して記録する。
/// 縮小画像は GPU 上の RenderTexture に保持し、保存枚数の上限に達したら最も古い画像から上書きする。
/// </summary>
public class ReplayRecorder : MonoBehaviour
{
    [Tooltip("保存する間隔（秒）")]
    [SerializeField] private float recordInterval = 0.5f;
    [Tooltip("保存する最大枚数。超えたら古いものから上書きする")]
    [Min(1)] [SerializeField] private int maxFrames = 50;
    [Tooltip("保存する画像の幅。高さは画面の縦横比から決める")]
    [Min(16)] [SerializeField] private int frameWidth = 480;
    [Tooltip("環境によって画像が上下逆になる場合にオンにする")]
    [SerializeField] private bool flipVertically;

    private readonly List<RenderTexture> frames = new List<RenderTexture>();
    private int oldestIndex; // 上限に達したときは、次の書き込み先が最も古いフレームを指す。
    private RenderTexture captureBuffer;
    private Coroutine recordRoutine;

    private void Start()
    {
        recordRoutine = StartCoroutine(RecordLoop());
    }

    private IEnumerator RecordLoop()
    {
        var interval = new WaitForSeconds(recordInterval);
        var endOfFrame = new WaitForEndOfFrame();

        while (true)
        {
            yield return interval;
            yield return endOfFrame;
            // 撮影の待機中に一時停止した場合、メニューを録画に残さない。
            if (Time.timeScale > 0f) CaptureFrame();
        }
    }

    private void CaptureFrame()
    {
        if (Screen.width <= 0 || Screen.height <= 0) return;

        EnsureCaptureBufferMatchesScreen();
        ScreenCapture.CaptureScreenshotIntoRenderTexture(captureBuffer);

        RenderTexture frame = GetFrameToWrite();
        if (flipVertically)
        {
            Graphics.Blit(captureBuffer, frame, new Vector2(1f, -1f), new Vector2(0f, 1f));
        }
        else
        {
            Graphics.Blit(captureBuffer, frame);
        }
    }

    private void EnsureCaptureBufferMatchesScreen()
    {
        if (captureBuffer != null && captureBuffer.width == Screen.width && captureBuffer.height == Screen.height) return;

        ReleaseCaptureBuffer();
        captureBuffer = new RenderTexture(Screen.width, Screen.height, 0);
    }

    private RenderTexture GetFrameToWrite()
    {
        int height = Mathf.Max(1, Mathf.RoundToInt(frameWidth * (float)captureBuffer.height / captureBuffer.width));
        if (frames.Count < Mathf.Max(1, maxFrames))
        {
            var frame = new RenderTexture(frameWidth, height, 0);
            frames.Add(frame);
            return frame;
        }

        RenderTexture oldest = frames[oldestIndex];
        // 画面比率が変わった場合も、まだ再生に必要な画像は残し、上書きする枠だけを作り直す。
        if (oldest.width != frameWidth || oldest.height != height)
        {
            Destroy(oldest);
            oldest = new RenderTexture(frameWidth, height, 0);
            frames[oldestIndex] = oldest;
        }
        oldestIndex = (oldestIndex + 1) % frames.Count;
        return oldest;
    }

    /// <summary>
    /// 録画を止め、撮影順に並べた画像を渡す。以降の解放は PlayResult が引き受ける。
    /// </summary>
    public List<RenderTexture> StopAndTakeFrames()
    {
        if (recordRoutine != null)
        {
            StopCoroutine(recordRoutine);
            recordRoutine = null;
        }

        var ordered = new List<RenderTexture>(frames.Count);
        for (int i = 0; i < frames.Count; i++)
        {
            ordered.Add(frames[(oldestIndex + i) % frames.Count]);
        }

        // シーン切り替えで録画元が破棄されても、リザルトに渡した画像は残す。
        frames.Clear();
        oldestIndex = 0;
        ReleaseCaptureBuffer();
        return ordered;
    }

    private void OnDestroy()
    {
        foreach (RenderTexture frame in frames) Destroy(frame);
        ReleaseCaptureBuffer();
    }

    private void ReleaseCaptureBuffer()
    {
        if (captureBuffer == null) return;
        Destroy(captureBuffer);
        captureBuffer = null;
    }
}
