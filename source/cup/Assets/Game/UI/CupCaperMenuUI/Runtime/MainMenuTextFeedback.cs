using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CupCaper.MenuUI
{
    /// <summary>メインメニューのフォーカスを文字だけで示す。透明なボタンの範囲は拡大も塗りもしない。</summary>
    public sealed class MainMenuTextFeedback : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
    {
        public TMP_Text label;
        public GameObject leftMarker, rightMarker;
        Button button;
        bool hovered, selected;

        void Awake() { button = GetComponent<Button>(); }
        void Update()
        {
            // ポインターが入ると EventSystem のフォーカスが移る。その後はポインターが止まっていてもキーボードの移動を優先する。
            bool focused = button && button.IsInteractable() &&
                (EventSystem.current ? EventSystem.current.currentSelectedGameObject == gameObject : hovered || selected);
            if (label)
            {
                float t = 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime);
                label.fontSize = Mathf.Lerp(label.fontSize, focused ? 40f : 32f, t);
                Color color = Color.white; color.a = Mathf.Lerp(label.color.a, focused ? 1f : .8f, t); label.color = color;
            }
            SetMarkers(focused);
        }
        public void OnPointerEnter(PointerEventData data)
        {
            if (!button || !button.IsInteractable()) return;
            hovered = true;
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(gameObject);
        }
        public void OnPointerExit(PointerEventData data) { hovered = false; }
        public void OnSelect(BaseEventData data) { selected = true; }
        public void OnDeselect(BaseEventData data) { selected = false; }
        void OnDisable()
        {
            hovered = selected = false;
            if (label) { label.fontSize = 32f; label.color = new Color(1f, 1f, 1f, .8f); }
            SetMarkers(false);
        }
        void SetMarkers(bool visible)
        {
            if (leftMarker && leftMarker.activeSelf != visible) leftMarker.SetActive(visible);
            if (rightMarker && rightMarker.activeSelf != visible) rightMarker.SetActive(visible);
        }
    }
}
