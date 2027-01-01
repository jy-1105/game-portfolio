using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 録画画像1枚。直近の録画と複数のハイライトが同じ画像を参照するため、参照数で寿命を管理する。
/// 参照が残っている間は上書きも破棄もされない。
/// </summary>
public class ReplayFrame
{
    public RenderTexture Texture { get; internal set; }

    /// <summary>撮影したゲーム内時刻（秒）。処理落ちがあると、撮影の予定時刻より遅くなる。</summary>
    internal double CapturedAt { get; set; }

    private readonly ReplayFramePool pool;
    private int referenceCount;

    internal ReplayFrame(ReplayFramePool pool) => this.pool = pool;

    /// <summary>参照を1つ増やす。増やした側が必ず1回 Release を呼ぶ。</summary>
    internal void Retain()
    {
        // 返却済みの画像は別の場面で上書きされるため、使い続けると再生内容が壊れる。
        if (referenceCount <= 0) throw new System.InvalidOperationException("返却済みの録画画像は使用できません。");
        referenceCount++;
    }

    /// <summary>参照を1つ減らし、誰も使わなくなった画像をプールに戻す。</summary>
    internal void Release()
    {
        if (referenceCount <= 0)
        {
            Debug.LogError($"[{nameof(ReplayFrame)}] 録画画像が二重に解放されました。");
            return;
        }
        if (--referenceCount == 0) pool.Return(this);
    }

    internal void BeginUse() => referenceCount = 1;
}

/// <summary>
/// 録画画像を使い回し、プレイ中の RenderTexture の生成と破棄を避ける。
/// 空きがあれば再利用し、画像サイズが合わない場合はテクスチャを作り直す。
/// </summary>
internal class ReplayFramePool
{
    private readonly Stack<ReplayFrame> freeFrames = new Stack<ReplayFrame>();
    private bool isClosed;

    /// <summary>作成済みで、まだ破棄していない画像の枚数。</summary>
    public int TextureCount { get; private set; }

    /// <summary>空いている画像を参照数1で貸し出す。受け取った側は使い終わったら Release を呼ぶ。</summary>
    public ReplayFrame Rent(int width, int height)
    {
        // 終了後に貸し出すと、破棄する機会のない画像が残る。
        if (isClosed) throw new System.InvalidOperationException("録画の終了後に新しい画像は使用できません。");

        ReplayFrame frame = freeFrames.Count > 0 ? freeFrames.Pop() : new ReplayFrame(this);

        // 画面比率が変わった場合は、再生に使っていない画像だけを作り直す。
        if (frame.Texture != null && (frame.Texture.width != width || frame.Texture.height != height)) DestroyTexture(frame);
        if (frame.Texture == null)
        {
            frame.Texture = new RenderTexture(width, height, 0) { name = "ReplayFrame" };
            TextureCount++;
        }

        frame.BeginUse();
        return frame;
    }

    internal void Return(ReplayFrame frame)
    {
        if (isClosed) DestroyTexture(frame);
        else freeFrames.Push(frame);
    }

    /// <summary>
    /// 録画の終了後に呼ぶ。空いている画像を破棄する。
    /// リザルトで使う画像は、最後の参照がなくなるまで破棄しない。
    /// </summary>
    public void Close()
    {
        isClosed = true;
        while (freeFrames.Count > 0) DestroyTexture(freeFrames.Pop());
    }

    private void DestroyTexture(ReplayFrame frame)
    {
        Object.Destroy(frame.Texture);
        frame.Texture = null;
        TextureCount--;
    }
}
