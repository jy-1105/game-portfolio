using CupMenuControls;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// 操作できるパネルでカップを振ると、フォーカス中のボタンを決定する。
[DisallowMultipleComponent]
public sealed class CupShakeSubmitPanel : MonoBehaviour
{
    private const float PanelReadyAlpha = 0.99f;
    private const float BlockerVisibleAlpha = 0.001f;

    [Tooltip("カップのジェスチャーを受け取るメニュー。")]
    public CupGestureMenu menu;
    [Tooltip("振って決定する操作を受け付けるパネル。")]
    public CanvasGroup panel;
    [Tooltip("表示中に背面のパネルへの決定入力を止める画面。")]
    public CanvasGroup[] blockers = new CanvasGroup[0];
    [Tooltip("決定操作を受け付けている間に表示する操作ガイド。")]
    public CupMenuHint hint;
    [Tooltip("パネルを開いてから振って決定できるまでの待ち時間（秒）。")]
    [Min(0f)] public float armDelay = 0f;

    private CupGestureInput input;
    private bool open;
    private bool pending;
    private float openedAt;

    public bool IsOpen => open;

    private void OnDisable() => Close();

    private void Update()
    {
        bool eligible = Eligible();
        if (eligible && !open) Open();
        else if (!eligible && open) Close();
    }

    private bool Eligible()
    {
        if (menu == null || !menu.isActiveAndEnabled || panel == null || !panel.isActiveAndEnabled) return false;
        if (panel.alpha < PanelReadyAlpha || !panel.interactable || !panel.blocksRaycasts) return false;
        if (CupGripCalibrationView.BlocksInput) return false;
        foreach (CanvasGroup blocker in blockers)
        {
            if (blocker != null && blocker.isActiveAndEnabled &&
                blocker.alpha > BlockerVisibleAlpha && blocker.blocksRaycasts) return false;
        }
        return menu.IsIdle || open;
    }

    private void Open()
    {
        input = menu.GetComponent<CupGestureInput>();
        if (input == null) return;
        input.Gesture += OnGesture;
        input.SetMode(CupGestureMode.Shake);
        pending = false;
        open = true;
        openedAt = Time.unscaledTime;
        if (hint != null)
        {
            hint.Configure(true);
            hint.gameObject.SetActive(true);
        }
    }

    private void Close()
    {
        if (!open) return;
        open = false;
        pending = false;
        if (input != null)
        {
            input.Gesture -= OnGesture;
            // 同じフレームでメインメニューが入力を引き継いだ場合は、そのモードを保つ。
            if (menu != null && menu.IsIdle) input.SetMode(CupGestureMode.Disabled);
        }
        if (hint != null) hint.gameObject.SetActive(false);
    }

    private void OnGesture(CupGesture gesture)
    {
        if (open && gesture == CupGesture.Shake && Time.unscaledTime - openedAt >= armDelay) pending = true;
    }

    private void LateUpdate()
    {
        if (!pending) return;
        pending = false;
        // 振った直後に別の画面が開いても、背面のボタンに決定が届かないようにする。
        if (!open || !Eligible() || EventSystem.current == null) return;
        GameObject focused = EventSystem.current.currentSelectedGameObject;
        if (focused == null || !focused.transform.IsChildOf(panel.transform)) return;
        var button = focused.GetComponent<Button>();
        if (button == null || !button.isActiveAndEnabled || !button.IsInteractable()) return;
        CupMenuHint.ShowConfirmation(button);
        ExecuteEvents.Execute(button.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
    }
}
