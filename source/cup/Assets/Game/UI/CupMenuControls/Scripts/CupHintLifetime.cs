using UnityEngine;

namespace CupMenuControls
{
    // 一時的な決定の表示だけが使う。ゲームがポーズ中でも動く。
    [AddComponentMenu("")]
    public sealed class CupHintLifetime : MonoBehaviour
    {
        internal float ExpiresAt { get; set; }

        private void Update()
        {
            if (Time.unscaledTime >= ExpiresAt) Destroy(gameObject);
        }

        // 同じメニューを再び開いたときに、表示とボタンを再利用できる。
        private void OnDisable()
        {
            if (Application.isPlaying) Destroy(gameObject);
        }
    }
}
