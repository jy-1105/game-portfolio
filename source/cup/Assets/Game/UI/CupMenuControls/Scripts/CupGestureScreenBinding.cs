using UnityEngine;
using UnityEngine.UI;

namespace CupMenuControls
{
    // メニュー画面ごとに1つ。操作モードを書き込むのは共有の CupGestureMenu だけ。
    [DisallowMultipleComponent]
    public sealed class CupGestureScreenBinding : MonoBehaviour
    {
        public CupGestureMenu menu;
        public CupMenuHint hint;
        public bool titleScreen;
        [Tooltip("タイトル画面用。上から順に、開始・設定・終了。")]
        public Button[] titleButtons;
        [Tooltip("リザルト・ゲームオーバー画面用。スキップを除く操作ボタン。")]
        public Button leftRetry;
        public Button rightTitle;
        [Tooltip("自動生成する操作ガイドを配置する全画面の枠（任意）。")]
        public RectTransform endHintFrame;
        [Tooltip("ゲームオーバー画面の区切り画像（任意）。未設定なら自動で探す。")]
        public Image actionDivider;
        [Tooltip("終了画面でフォーカスを示す三角形の画像（任意）。ボタンの文字や Target Graphic は指定しない。")]
        public Graphic[] actionFocusMarkers;
        private CupMenuHint preparedHint;
        private Button preparedLeft, preparedRight;
        private Image preparedDividerOverride;
        private Image dividerToHide;
        private RectTransform preparedFrame, markerFrame;
        [Tooltip("表示中にこの画面の操作を止める重ね表示（任意）。")]
        public CanvasGroup[] blockingOverlays;

        private bool suspended;
        private bool registered;

        // 外部のコンポーネントが管理するオーバーレイ用。開くときに true、閉じるときに false で呼ぶ。
        public void SetSuspended(bool value)
        {
            suspended = value;
            Refresh();
        }

        private void OnEnable()
        {
            PrepareEndLayout();
            Canvas.preWillRenderCanvases += HideEndFocusMarkers;
            HideHint();
        }

        private void Update() { Refresh(); }

        private void OnDisable()
        {
            Canvas.preWillRenderCanvases -= HideEndFocusMarkers;
            Unregister();
            suspended = false;
        }

        private void Refresh()
        {
            PrepareEndLayout();
            if (!IsEligibleNow())
            {
                Unregister();
                HideHint();
                return;
            }
            if (registered && !menu.IsIdle) return;
            registered = true;
            if (titleScreen) menu.ShowTitle(gameObject, titleButtons, hint);
            else menu.ShowEnd(gameObject, leftRetry, rightTitle, hint);
        }

        private void PrepareEndLayout()
        {
            if (titleScreen || !leftRetry || !rightTitle || leftRetry == rightTitle) return;
            bool sameLayout = preparedHint && preparedHint == hint && preparedLeft == leftRetry &&
                preparedRight == rightTitle && preparedDividerOverride == actionDivider && preparedFrame == endHintFrame;
            if (!sameLayout)
            {
                Unregister();
                // 実行時のビルダーは、OnEnable の後にこのフィールドを設定することがある。
                RectTransform frame = endHintFrame ? endHintFrame : DefaultEndFrame();
                if (!frame) return;
                if (!hint || transform.IsChildOf(hint.transform))
                {
                    hint = CupMenuHint.Create(frame, false, new Vector2(.5f, .05f), Vector2.zero, 1f, false);
                    if (frame.GetComponent<LayoutGroup>())
                    {
                        LayoutElement element = hint.GetComponent<LayoutElement>();
                        if (!element) element = hint.gameObject.AddComponent<LayoutElement>();
                        element.ignoreLayout = true;
                    }
                }
                hint.BindEndButtons(leftRetry, rightTitle);
                preparedLeft = leftRetry;
                preparedRight = rightTitle;
                preparedHint = hint;
                preparedDividerOverride = actionDivider;
                preparedFrame = endHintFrame;
                markerFrame = frame;
                dividerToHide = FindActionDivider();
            }
            // キャンバスのレイアウトは作成の1フレーム後に決まることがあるので、そのときに確認し直す。
            if (dividerToHide && dividerToHide.enabled && IsActionDivider(dividerToHide))
                dividerToHide.enabled = false;
            HideEndFocusMarkers();
        }

        private void HideEndFocusMarkers()
        {
            if (titleScreen || !markerFrame || !leftRetry || !rightTitle || actionFocusMarkers == null)
                return;
            foreach (var marker in actionFocusMarkers)
            {
                if (!marker || !marker.enabled || marker == leftRetry.targetGraphic || marker == rightTitle.targetGraphic)
                    continue;
                if (!marker.GetComponent<Selectable>() && marker.transform.IsChildOf(markerFrame) &&
                    (!hint || !marker.transform.IsChildOf(hint.transform)))
                    marker.enabled = false;
            }
        }

        private RectTransform DefaultEndFrame()
        {
            // 結果画面の押せる範囲は DesignFrame の直接の子、ゲームオーバーでは Actions の下にある。
            Transform common = leftRetry.transform.parent;
            while (common && !rightTitle.transform.IsChildOf(common)) common = common.parent;
            for (Transform parent = common; parent; parent = parent.parent)
                if (parent.name == "DesignFrame 1920 x 1080") return parent as RectTransform;
            var view = transform as RectTransform;
            if (common && view && common.IsChildOf(view)) return view;
            return common as RectTransform;
        }

        private Image FindActionDivider()
        {
            Image candidate = actionDivider;
            if (!candidate)
            {
                Transform actions = leftRetry.transform.parent;
                if (!actions || actions != rightTitle.transform.parent || actions.name != "Actions") return null;
                Transform divider = actions.Find("Action divider");
                candidate = divider ? divider.GetComponent<Image>() : null;
            }
            return candidate;
        }

        private bool IsActionDivider(Image candidate)
        {
            RectTransform frame = endHintFrame ? endHintFrame : DefaultEndFrame();
            if (!frame || !candidate.transform.IsChildOf(frame) || candidate.transform.childCount != 0 ||
                candidate.GetComponentInParent<Selectable>()) return false;
            // 2つのボタンの中央にある細い縦の画像だけを受け付ける。
            // 幅の広い結果の板・ボタンの文字・数値の列の区切り線は、この条件で外れる。
            RectTransform rect = candidate.rectTransform;
            if (rect.rect.width <= 0f || rect.rect.height <= 0f || rect.rect.width > rect.rect.height * .25f) return false;
            RectTransform left = (RectTransform)leftRetry.transform;
            RectTransform right = (RectTransform)rightTitle.transform;
            Vector3 l = frame.InverseTransformPoint(left.TransformPoint(left.rect.center));
            Vector3 r = frame.InverseTransformPoint(right.TransformPoint(right.rect.center));
            Vector3 c = frame.InverseTransformPoint(rect.TransformPoint(rect.rect.center));
            float gap = Mathf.Abs(r.x - l.x);
            float rowHeight = Mathf.Abs(frame.InverseTransformVector(left.TransformVector(Vector3.up * left.rect.height)).y);
            if (gap <= 1f || rowHeight <= 1f || Mathf.Abs(c.x - (l.x + r.x) * .5f) > gap * .15f ||
                Mathf.Abs(c.y - (l.y + r.y) * .5f) > rowHeight * .35f) return false;
            return true;
        }

        internal bool IsEligibleNow()
        {
            if (!isActiveAndEnabled || suspended || !menu || !menu.isActiveAndEnabled) return false;
            if (blockingOverlays != null)
                foreach (CanvasGroup group in blockingOverlays)
                    if (group && group.isActiveAndEnabled && group.alpha > .001f && group.blocksRaycasts)
                        return false;
            if (!titleScreen)
                return leftRetry != rightTitle && ((CupGestureMenu.CanUse(leftRetry) && CupGestureMenu.CanUse(rightTitle)) ||
                    menu.IsPreviewingEnd(gameObject, leftRetry, rightTitle));
            if (titleButtons != null)
                foreach (Button button in titleButtons)
                    if (CupGestureMenu.CanUse(button)) return true;
            return false;
        }

        private void HideHint()
        {
            if (hint && hint.gameObject.activeSelf && !transform.IsChildOf(hint.transform))
                hint.gameObject.SetActive(false);
        }

        private void Unregister()
        {
            if (!registered) return;
            if (menu) menu.HideMenu(gameObject);
            registered = false;
        }
    }
}
