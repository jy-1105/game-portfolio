using UnityEngine;
using UnityEngine.Serialization;

namespace CupCaper.Results
{
    /// <summary>見た目と音のプレビュー専用。自己ベストの記録は読み書きしない。</summary>
    [DisallowMultipleComponent]
    public sealed class ResultDemo : MonoBehaviour
    {
        public ResultSequenceController controller;
        [Tooltip("実際のゲーム結果を表示するときは、このデモ用コンポーネントを無効にする。")]
        public bool playOnStart = true;
        [FormerlySerializedAs("showRefillCount")] public bool showChallengeCount = true;
        [Tooltip("プレビュー用。記録を変更せずに自己ベストの演出を表示する。")]
        public bool previewPersonalBest;
        [Tooltip("プレビュー用のランク。実際のランクはゲーム側から渡す。")]
        public string previewRank = "A";
        [Tooltip("プレビュー用。ランクアップ前に表示するランク。空欄ならランクアップしない。")]
        public string previewBaseRank = "B";

        private void Start()
        {
            if (playOnStart)
                PlayPreview();
        }

        [ContextMenu("Play Preview (Play Mode Only)")]
        public void PlayPreview()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("Cup Caper: enter Play mode to preview the result sequence.", this);
                return;
            }
            if (controller == null)
                controller = GetComponent<ResultSequenceController>();
            if (controller == null)
            {
                Debug.LogWarning("Cup Caper: assign a ResultSequenceController to this preview.", this);
                return;
            }
            controller.Show(new ResultData
            {
                rank = previewRank,
                baseRank = previewBaseRank,
                remainingFraction = 0.78f,
                clearTimeSeconds = 138f,
                spilledPercent = 22f,
                challengeSuccessCount = 4,
                showChallengeCount = showChallengeCount
            }, previewPersonalBest);
        }
    }
}
