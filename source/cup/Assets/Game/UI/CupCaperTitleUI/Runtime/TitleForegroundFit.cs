using UnityEngine;

namespace CupCaper.TitleUI
{
    /// <summary>
    /// 固定サイズのタイトル UI を、親の領域に収まる比率で拡大縮小します。
    /// 親の RectTransform に付け、content にその子の UI ルートを設定します。
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(RectTransform))]
    public sealed class TitleForegroundFit : MonoBehaviour
    {
        public RectTransform content;
        public Vector2 referenceSize = new Vector2(1920f, 1080f);

        private void OnEnable()
        {
            Refresh();
        }

        private void OnRectTransformDimensionsChange()
        {
            Refresh();
        }

        public void Refresh()
        {
            if (content == null || content == transform || referenceSize.x <= 0f || referenceSize.y <= 0f)
                return;

            Vector2 area = ((RectTransform)transform).rect.size;
            if (area.x <= 0f || area.y <= 0f)
                return;

            float scale = Mathf.Min(area.x / referenceSize.x, area.y / referenceSize.y);
            content.anchorMin = new Vector2(0.5f, 0.5f);
            content.anchorMax = new Vector2(0.5f, 0.5f);
            content.pivot = new Vector2(0.5f, 0.5f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = referenceSize;
            content.localScale = new Vector3(scale, scale, 1f);
        }
    }
}
