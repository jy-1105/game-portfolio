using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CupMenuControls
{
    // uGUI が EventSystem.Update（-1000）で移動を処理する前に、移動の起点を記録する。
    // -100 だと先に移動済みで、WASD の補助がもう1歩進めていた（3項目の循環リストで2歩＝逆方向）。
    [DefaultExecutionOrder(-1100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CupGestureInput))]
    public sealed class CupGestureMenu : MonoBehaviour
    {
        private CupGestureInput input;
        private GameObject owner;
        private CupGestureMode mode;
        private Button[] buttons;
        private Navigation[] originalNavigation;
        private CupMenuHint hint;
        private CupGestureScreenBinding binding;
        internal bool IsIdle => mode == CupGestureMode.Disabled;
        private Button moveOrigin;
        private int moveStep;
        private int lastFocus;
        private bool gesturePending;
        private CupGesture pendingGesture;
        // 元のクリックを呼ぶ前に、受け付けた終了の操作を確保する。最初の処理で画面を隠したり破棄したりするボタンがある。
        private const float EndFeedbackSeconds = .20f;
        private readonly List<CanvasGroup> parentGroups = new List<CanvasGroup>(2);
        private Button acceptedTarget;
        private Button lockedLeft, lockedRight;
        private float dispatchAt;
        private bool endSubmitted;
        private int clickFrame = -1;
        // キーボード操作中の終了画面：矢印キーで選び、Enter で決定する。
        private int endKeyStep;

        private void Awake() { input = GetComponent<CupGestureInput>(); }
        private void OnEnable() { input.Gesture += QueueGesture; }
        private void OnDisable()
        {
            input.Gesture -= QueueGesture;
            CloseView();
        }

        public void ShowTitle(GameObject screenOwner, Button[] orderedButtons, CupMenuHint screenHint)
        {
            if (!screenOwner || orderedButtons == null || orderedButtons.Length == 0) return;
            OpenView(screenOwner, (Button[])orderedButtons.Clone(), screenHint, CupGestureMode.Shake);
            originalNavigation = new Navigation[buttons.Length];
            for (int i = 0; i < buttons.Length; i++)
                if (buttons[i]) originalNavigation[i] = buttons[i].navigation;
            RefreshTitleNavigation();
            int selected = FocusIndex();
            if (selected >= 0) lastFocus = selected;
            else Select(buttons[NextAvailable(-1, 1)]);
        }

        public void ShowEnd(GameObject screenOwner, Button leftRetry, Button rightTitle, CupMenuHint screenHint)
        {
            if (!screenOwner || !leftRetry || !rightTitle || leftRetry == rightTitle) return;
            if (screenHint) screenHint.BindEndButtons(leftRetry, rightTitle);
            OpenView(screenOwner, new[] { leftRetry, rightTitle }, screenHint, CupGestureMode.Directional);
        }

        // 古いパネルからの遅れた閉じる処理が、新しいパネルを無効にしてはいけない。
        public void HideMenu(GameObject screenOwner)
        {
            if (owner == screenOwner) CloseView();
        }

        private void OpenView(GameObject screenOwner, Button[] choices, CupMenuHint screenHint,
            CupGestureMode gestureMode)
        {
            CloseView();
            owner = screenOwner;
            binding = screenOwner.GetComponent<CupGestureScreenBinding>();
            buttons = choices;
            hint = screenHint && !screenOwner.transform.IsChildOf(screenHint.transform) ? screenHint : null;
            mode = gestureMode;
            lastFocus = 0;
            endSubmitted = false;
            for (int i = 0; i < buttons.Length; i++)
                if (buttons[i]) buttons[i].onClick.AddListener(RecordClick);
            if (hint)
            {
                hint.Configure(mode == CupGestureMode.Shake);
                hint.gameObject.SetActive(true);
            }
            input.SetMode(mode);
        }

        private void CloseView()
        {
            ReleaseEndButtons();
            if (buttons != null)
                for (int i = 0; i < buttons.Length; i++)
                {
                    if (!buttons[i]) continue;
                    buttons[i].onClick.RemoveListener(RecordClick);
                    if (originalNavigation != null) buttons[i].navigation = originalNavigation[i];
                }
            if (hint) hint.gameObject.SetActive(false);
            hint = null;
            binding = null;
            owner = null;
            buttons = null;
            originalNavigation = null;
            mode = CupGestureMode.Disabled;
            gesturePending = false;
            moveOrigin = null;
            if (input) input.SetMode(CupGestureMode.Disabled);
        }

        private void QueueGesture(CupGesture gesture)
        {
            if (endSubmitted || gesturePending || clickFrame == Time.frameCount || !owner || !owner.activeInHierarchy) return;
            pendingGesture = gesture;
            gesturePending = true;
        }

        private void Update()
        {
            if (mode == CupGestureMode.Disabled) return;
            if (!owner || !owner.activeInHierarchy) { CloseView(); return; }
            if (mode == CupGestureMode.Directional && CupInputMode.Keyboard) ReadEndKeys();
            if (mode != CupGestureMode.Shake) return;
            RefreshTitleNavigation();
            moveOrigin = null;
            if (!EventSystem.current) return;
            int selected = FocusIndex();
            if (selected < 0 && !EventSystem.current.currentSelectedGameObject)
            {
                // 背景のクリックで選択が外れることがある。他のパネルのフォーカスは奪わない。
                if (CanUse(buttons[lastFocus])) Select(buttons[lastFocus]);
                else Select(buttons[NextAvailable(-1, 1)]);
                selected = FocusIndex();
            }
            if (selected < 0) return;
            lastFocus = selected;
            moveStep = WasdStepThisFrame();
            if (moveStep != 0) moveOrigin = buttons[selected];
        }

        private void LateUpdate()
        {
            if (!owner || !owner.activeInHierarchy) return;
            if (lockedLeft || lockedRight)
            {
                FinishEndConfirmation();
                return;
            }
            // StandaloneInputModule や InputSystemUIInputModule が、このフレームですでに選択を動かしている場合がある。足りない WASD だけを補う。
            if (moveOrigin && CanUse(moveOrigin) && EventSystem.current &&
                EventSystem.current.currentSelectedGameObject == moveOrigin.gameObject)
            {
                int index = FocusIndex();
                if (index >= 0) Select(buttons[NextAvailable(index, moveStep)]);
            }
            moveOrigin = null;
            ApplyEndKeyStep();
            if (!gesturePending) return;
            gesturePending = false;
            if (endSubmitted || clickFrame == Time.frameCount || (binding && !binding.IsEligibleNow())) return;
            int choice;
            if (mode == CupGestureMode.Directional && (pendingGesture == CupGesture.Left || pendingGesture == CupGesture.Right))
                choice = pendingGesture == CupGesture.Left ? 0 : 1;
            else if (mode == CupGestureMode.Shake && pendingGesture == CupGesture.Shake)
                choice = FocusIndex();
            else return;
            if (choice < 0 || !CanUse(buttons[choice]) || !EventSystem.current) return;

            Button target = buttons[choice];
            if (mode == CupGestureMode.Directional)
            {
                BeginEndConfirmation(target);
                return;
            }
            Select(target);
            CupMenuHint.ShowConfirmation(target);
            Submit(target);
        }

        private void BeginEndConfirmation(Button target)
        {
            if (!CanUse(buttons[0]) || !CanUse(buttons[1])) return;
            endSubmitted = true;
            // 各コントローラーの interactable はそのまま残し、2つの Button コンポーネントだけを無効にする。
            // 画像・文字・既存のコールバック・階層は生きたまま。
            acceptedTarget = target;
            lockedLeft = buttons[0];
            lockedRight = buttons[1];
            dispatchAt = Time.unscaledTime + EndFeedbackSeconds;
            input.SetMode(CupGestureMode.Disabled);
            lockedLeft.enabled = false;
            lockedRight.enabled = false;
            KeepRestingTint(lockedLeft);
            KeepRestingTint(lockedRight);
            if (hint) hint.ShowEndAccepted(target);
            else CupMenuHint.ShowConfirmation(target, EndFeedbackSeconds);
        }

        // Selectable.OnDisable（InstantClearState）は ColorTint の対象を不透明な白に戻す。
        // 結果・ゲームオーバーのボタンは、通常時の色の不透明度 0 で隠した白い Image なので、
        // これがないと受け付け中に白い箱が光り、白い文字が見えなくなる。
        private static void KeepRestingTint(Button button)
        {
            if (button.transition != Selectable.Transition.ColorTint || !button.targetGraphic) return;
            ColorBlock colors = button.colors;
            button.targetGraphic.CrossFadeColor(colors.normalColor * colors.colorMultiplier, 0f, true, true);
        }

        // ボタンを一時的に無効にしている間も、受け付けた表示を残すために画面側が使う。外部の準備状態の変化では取り消す。
        internal bool IsPreviewingEnd(GameObject screenOwner, Button left, Button right)
        {
            return owner == screenOwner && acceptedTarget && lockedLeft == left && lockedRight == right &&
                CanStayReserved(left) && CanStayReserved(right);
        }

        private bool CanStayReserved(Button button)
        {
            // 有効なルート・元の Button のフラグ・有効な親の CanvasGroup を見る。
            // Button が無効の間、IsInteractable() は CanvasGroup の状態を古いまま持つことがある。
            if (!button || !button.gameObject.activeInHierarchy || !button.interactable) return false;
            for (Transform parent = button.transform; parent; parent = parent.parent)
            {
                parent.GetComponents(parentGroups);
                bool ignoreAncestors = false;
                foreach (var group in parentGroups)
                {
                    if (!group.isActiveAndEnabled) continue;
                    if (!group.interactable) return false;
                    if (group.ignoreParentGroups) ignoreAncestors = true;
                }
                if (ignoreAncestors) break;
            }
            return true;
        }

        private void FinishEndConfirmation()
        {
            bool stillAvailable = binding ? binding.IsEligibleNow() : IsPreviewingEnd(owner, buttons[0], buttons[1]);
            if (!EventSystem.current || !stillAvailable)
            {
                CloseView();
                return;
            }
            if (Time.unscaledTime < dispatchAt) return;
            Button target = acceptedTarget;
            ReleaseEndButtons();
            if (CanUse(target)) Submit(target);
            else CloseView();
        }

        private void ReleaseEndButtons()
        {
            // コンポーネントを戻す前に保留状態を消す。OnEnable やリスナーが別の画面を開くことがある。
            acceptedTarget = null;
            Button left = lockedLeft;
            Button right = lockedRight;
            lockedLeft = null;
            lockedRight = null;
            if (left) left.enabled = true;
            if (right) right.enabled = true;
        }

        private static void Submit(Button target)
        {
            ExecuteEvents.Execute(target.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
        }

        private void RecordClick()
        {
            clickFrame = Time.frameCount;
            gesturePending = false;
            if (mode == CupGestureMode.Directional) endSubmitted = true;
        }

        internal static bool CanUse(Button button)
        {
            return button && button.isActiveAndEnabled && button.IsInteractable();
        }

        // 入力モジュール（-1000）より先に動き、決定キーはボタンを確保してから受け付ける。
        // 確保中は Button が無効なので、同じフレームの標準の決定処理は二重に押さない。
        private void ReadEndKeys()
        {
            if (endSubmitted || lockedLeft || lockedRight || !EventSystem.current) return;
            if (binding && !binding.IsEligibleNow()) return;
            int step = WasdStepThisFrame();
            if (step != 0) endKeyStep = step;
            if (!SubmitPressedThisFrame()) return;
            int focused = FocusIndex();
            if (focused >= 0 && clickFrame != Time.frameCount) BeginEndConfirmation(buttons[focused]);
        }

        // 入力モジュールの移動の後で、押した向きのボタンを選び直す（左右2つなので向きで決める）。
        private void ApplyEndKeyStep()
        {
            int step = endKeyStep;
            endKeyStep = 0;
            if (mode != CupGestureMode.Directional || endSubmitted || buttons == null || buttons.Length < 2) return;
            if (step != 0)
            {
                Button target = buttons[step < 0 ? 0 : 1];
                if (CanUse(target)) Select(target);
            }
            // 終了画面のボタンは通常色の不透明度 0 で隠した白い Image。選択色を出すと灰色の箱になるので、
            // フォーカスは案内側の輪郭だけで示す。
            if (CupInputMode.Keyboard)
            {
                KeepRestingTint(buttons[0]);
                KeepRestingTint(buttons[1]);
            }
        }

        private static bool SubmitPressedThisFrame()
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            var keyboard = Keyboard.current;
            return keyboard != null && (keyboard.enterKey.wasPressedThisFrame ||
                keyboard.numpadEnterKey.wasPressedThisFrame || keyboard.spaceKey.wasPressedThisFrame);
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) ||
                Input.GetKeyDown(KeyCode.Space);
#else
            return false;
#endif
        }

        private int FocusIndex()
        {
            GameObject focused = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
            if (!focused || buttons == null) return -1;
            for (int i = 0; i < buttons.Length; i++)
                if (CanUse(buttons[i]) && buttons[i].gameObject == focused) return i;
            return -1;
        }

        private static void Select(Button button)
        {
            if (CanUse(button) && EventSystem.current && !EventSystem.current.alreadySelecting)
                EventSystem.current.SetSelectedGameObject(button.gameObject);
        }

        private int NextAvailable(int index, int step)
        {
            int n = buttons.Length;
            for (int offset = 1; offset <= n; offset++)
            {
                int candidate = (index + n + step * offset) % n;
                if (CanUse(buttons[candidate])) return candidate;
            }
            return Mathf.Clamp(index, 0, n - 1);
        }

        private void RefreshTitleNavigation()
        {
            for (int i = 0; i < buttons.Length; i++)
            {
                if (!buttons[i]) continue;
                Button previous = buttons[NextAvailable(i, -1)];
                Button next = buttons[NextAvailable(i, 1)];
                Navigation nav = buttons[i].navigation;
                if (nav.mode == Navigation.Mode.Explicit && nav.selectOnUp == previous &&
                    nav.selectOnLeft == previous && nav.selectOnDown == next && nav.selectOnRight == next) continue;
                nav.mode = Navigation.Mode.Explicit;
                nav.selectOnUp = nav.selectOnLeft = previous;
                nav.selectOnDown = nav.selectOnRight = next;
                buttons[i].navigation = nav;
            }
        }

        private static int WasdStepThisFrame()
        {
#if ENABLE_INPUT_SYSTEM
            var keyboard = Keyboard.current;
            if (keyboard == null) return 0;
            bool previous = keyboard.wKey.wasPressedThisFrame || keyboard.aKey.wasPressedThisFrame ||
                keyboard.upArrowKey.wasPressedThisFrame || keyboard.leftArrowKey.wasPressedThisFrame;
            bool next = keyboard.sKey.wasPressedThisFrame || keyboard.dKey.wasPressedThisFrame ||
                keyboard.downArrowKey.wasPressedThisFrame || keyboard.rightArrowKey.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
            // 矢印キーも扱う。入力モジュールは 1/inputActionsPerSecond（0.1 秒）以内の2回目の移動を捨てるので、
            // 素早い入力が消えることがある。ここではキー1回を必ず1歩にする。
            bool previous = Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.A) ||
                Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.LeftArrow);
            bool next = Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.D) ||
                Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.RightArrow);
#else
            return 0;
#endif
#if ENABLE_INPUT_SYSTEM || ENABLE_LEGACY_INPUT_MANAGER
            return previous == next ? 0 : previous ? -1 : 1;
#endif
        }
    }
}
