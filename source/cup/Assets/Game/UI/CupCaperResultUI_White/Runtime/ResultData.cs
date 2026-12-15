using System;

namespace CupCaper.Results
{
    /// <summary>ゲームが渡す最終的な値。ランクやスコアはこのパッケージでは計算しない。</summary>
    [Serializable]
    public sealed class ResultData
    {
        /// <summary>最終ランク（ボーナス適用後）。</summary>
        public string rank = "—";
        /// <summary>ボーナス適用前のランク。rank と違えば、先にこちらを見せてからランクアップ演出で rank に変える。空なら rank と同じ。</summary>
        public string baseRank = "";
        public float remainingFraction;
        public float clearTimeSeconds;
        /// <summary>1回のプレイでこぼした合計（カップ1杯に対する%）。給水を使うと100を超えることがある。</summary>
        public float spilledPercent;
        public int challengeSuccessCount;
        /// <summary>3列目（チャレンジ成功数）を表示するか。</summary>
        public bool showChallengeCount = true;

        public bool RankUpgraded =>
            !string.IsNullOrWhiteSpace(baseRank) && !string.Equals(baseRank.Trim(), rank?.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
