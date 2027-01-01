using System;

/// <summary>
/// 直近の録画画像を固定枚数だけ保持するリングバッファ。
/// 成功の瞬間は予測できないため、常に直前の数秒を残しておき、成功後に過去へさかのぼって取り出す。
/// </summary>
internal class ReplayRingBuffer
{
    private readonly ReplayFrame[] frames;
    private int writeIndex; // 次に書き込む位置。満杯のときは最も古い画像を指す。

    public int Capacity => frames.Length;
    public int Count { get; private set; }

    public ReplayRingBuffer(int capacity) => frames = new ReplayFrame[Math.Max(1, capacity)];

    /// <summary>0 が最も古く、Count - 1 が最新の画像。</summary>
    public ReplayFrame this[int index]
    {
        get
        {
            if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
            // 最も古い画像は、次の書き込み位置から Count 枚だけ戻った所にある。
            // writeIndex - Count は負になり得るため、Capacity を足してから剰余を取る。
            return frames[(writeIndex - Count + index + Capacity) % Capacity];
        }
    }

    /// <summary>
    /// 満杯なら最も古い画像を手放す。新しい画像を借りる前に呼び、空いた画像をすぐ使い回せるようにする。
    /// </summary>
    public void MakeRoom()
    {
        if (Count < Capacity) return;
        frames[writeIndex].Release();
        frames[writeIndex] = null;
        Count--;
    }

    /// <summary>画像の参照を引き取り、最新の画像として加える。</summary>
    public void Add(ReplayFrame frame)
    {
        MakeRoom();
        frames[writeIndex] = frame;
        writeIndex = (writeIndex + 1) % Capacity;
        Count++;
    }

    public void Clear()
    {
        for (int i = 0; i < frames.Length; i++)
        {
            if (frames[i] == null) continue;
            frames[i].Release();
            frames[i] = null;
        }
        writeIndex = 0;
        Count = 0;
    }
}
