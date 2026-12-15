using UnityEngine;
using UnityEngine.Video;

/// <summary>
/// ランク1つ分の基準点と演出素材。ランクの追加や基準点の調整はアセットの編集だけで行える。
/// </summary>
[CreateAssetMenu(menuName = "VR寿司弾丸/ランク", fileName = "Rank")]
public class RankData : ScriptableObject
{
    [Tooltip("このスコア以上でこのランクになる")]
    public int minScore;
    public Sprite textSprite;
    [Tooltip("集計中に出す背景")]
    public Sprite backgroundSprite;
    public VideoClip video;
    public AudioClip sound;

    /// <summary>
    /// 基準点がスコア以下のランクから、最も高いものを選ぶ。配列の順序は問わない。
    /// 全ランクの基準点を下回るときは、最下位ランクを返す。
    /// </summary>
    public static RankData Evaluate(RankData[] ranks, int score)
    {
        RankData best = null;
        RankData lowest = null;

        foreach (RankData rank in ranks)
        {
            if (lowest == null || rank.minScore < lowest.minScore) lowest = rank;

            if (score >= rank.minScore && (best == null || rank.minScore > best.minScore)) best = rank;
        }

        return best != null ? best : lowest;
    }
}
