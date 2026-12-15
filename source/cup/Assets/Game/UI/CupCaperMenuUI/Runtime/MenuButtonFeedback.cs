using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CupCaper.MenuUI
{
    /// <summary>
    /// メニューのボックスのフォーカス表示（キー・マウス・カップ）。ゲームの時間が止まっていても動く。
    /// フォーカスしたボックスは大きくなり、角丸の外側に太い輪と明るい塗りが付く。スライダーはつまみだけが大きくなる。
    /// 輪と塗りは文字の下に描く実行時の子で、ボックス自体の Image の色は変えない（タブやボタンの色付けがそのまま使える）。
    /// </summary>
    public sealed class MenuButtonFeedback : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
    {
        [Tooltip("フォーカス中のボタンの拡大率。")]
        [Min(1f)] public float focusScale = 1.05f;
        [Tooltip("スライダーのフォーカス中のつまみの拡大率。")]
        [Min(1f)] public float handleScale = 1.45f;
        [Tooltip("フォーカス中の枠の色。")]
        public Color ringColor = Color.white;
        [Tooltip("ボタンの外側に描く枠の太さ（デザイン上のピクセル）。")]
        [Min(0f)] public float ringThickness = 2.5f;
        [Tooltip("ボタンの縁と枠の間隔（デザイン上のピクセル）。")]
        [Min(0f)] public float ringGap = 5f;
        [Tooltip("フォーカス中にボタンへ重ねる白の不透明度。")]
        [Range(0f, 1f)] public float fillBoost = 0.18f;

        bool hovered, selected;
        float amount;
        Vector3 restScale = Vector3.one;
        RectTransform scaleTarget;
        Selectable selectable;
        Image ring, fill;
        Outline ringOutline;

        void Awake()
        {
            selectable = GetComponent<Selectable>();
            var slider = selectable as Slider;
            scaleTarget = slider != null && slider.handleRect != null ? slider.handleRect : (RectTransform)transform;
            restScale = scaleTarget.localScale;
            if (slider == null) BuildHighlight();
        }

        void BuildHighlight()
        {
            var body = GetComponent<Image>();
            Transform outline = transform.Find("White outline");
            var edge = outline != null ? outline.GetComponent<Image>() : null;
            int index = outline != null ? outline.GetSiblingIndex() + 1 : 0;
            if (body != null && body.sprite != null)
                fill = Overlay("Focus fill", body, 0f, index++);
            if (edge != null && edge.sprite != null)
            {
                ring = Overlay("Focus ring", edge, ringGap, index);
                // 輪郭のスプライトの線は細いので、4方向にずらした複製で均等に太くする。
                var thicken = ring.gameObject.AddComponent<Outline>();
                thicken.effectDistance = new Vector2(ringThickness * 0.5f, ringThickness * 0.5f);
                thicken.useGraphicAlpha = true;
                thicken.effectColor = Color.white;
                ringOutline = thicken;
            }
        }

        Image Overlay(string name, Image source, float grow, int siblingIndex)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.layer = gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(transform, false);
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(-grow, -grow);
            rect.offsetMax = new Vector2(grow, grow);
            rect.SetSiblingIndex(Mathf.Min(siblingIndex, transform.childCount - 1));
            var image = go.GetComponent<Image>();
            image.sprite = source.sprite;
            image.type = source.type;
            image.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
            image.raycastTarget = false;
            image.color = Color.clear;
            image.enabled = false;
            return image;
        }

        // EventSystem の選択も直接読む。パネルが隠れている間に選ばれたボックスには、再表示時に OnSelect が来ない。
        bool Focused
        {
            get
            {
                bool current = EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject;
                return (hovered || selected || current) && (selectable == null || selectable.IsInteractable());
            }
        }

        void Update()
        {
            float target = Focused ? 1f : 0f;
            amount = Mathf.Lerp(amount, target, 1f - Mathf.Exp(-20f * Time.unscaledDeltaTime));
            if (Mathf.Abs(amount - target) < 0.002f) amount = target;

            float grow = scaleTarget == transform ? focusScale : handleScale;
            scaleTarget.localScale = restScale * Mathf.Lerp(1f, grow, amount);
            if (ring != null)
            {
                ring.enabled = amount > 0f;
                ring.color = new Color(ringColor.r, ringColor.g, ringColor.b, ringColor.a * amount);
                if (ringOutline != null) ringOutline.effectColor = new Color(ringColor.r, ringColor.g, ringColor.b, 1f);
            }
            if (fill != null)
            {
                fill.enabled = amount > 0f;
                fill.color = new Color(1f, 1f, 1f, fillBoost * amount);
            }
        }

        public void OnPointerEnter(PointerEventData data) { hovered = true; }
        public void OnPointerExit(PointerEventData data) { hovered = false; }
        public void OnSelect(BaseEventData data) { selected = true; }
        public void OnDeselect(BaseEventData data) { selected = false; }

        void OnDisable()
        {
            hovered = selected = false;
            amount = 0f;
            if (scaleTarget != null) scaleTarget.localScale = restScale;
            if (ring != null) ring.enabled = false;
            if (fill != null) fill.enabled = false;
        }
    }
}
