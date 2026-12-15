// 表示だけの uGUI の案内。入力ハンドラーを持たず、ボタンを選ぶこともない。
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace CupMenuControls
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class CupMenuHint : MonoBehaviour
    {
        [Tooltip("タイトル画面用の、WASD と振って決定の操作ガイドを使う。")]
        [SerializeField] private bool titleScreen;
        [SerializeField] private bool animateExample = true;

        private const string Art = "CupMenuArt/";
        private const string HintName = "Cup gesture hint";
        private const float CaptionGap = 64f;
        private static readonly Vector2 TitleSize = new Vector2(550f, 60f);
        // 設置済みの案内との互換のため、ホストの大きさは下側の説明文に合わせたまま。
        private static readonly Vector2 EndSize = new Vector2(552f, 56f);
        private RectTransform host, artwork, row, cup, leftButton, rightButton;
        private RawImage legend, ghost, leftArrow, rightArrow;
        private float age;
        private bool built;
        private RawImage leftState, rightState;
        private Texture2D outlineTexture, focusTexture, retryAcceptedTexture, titleAcceptedTexture;
        private Button endAccepted;
        // キーボード操作中は、カップの絵の代わりにキー操作の文字案内を出す。
        private Text keyboardLegend;
        private bool showingKeyboard;
        private const string TitleKeys = "矢印キーで選ぶ　｜　Enterで決定";
        private const string EndKeys = "←→キーで選ぶ　｜　Enterで決定";
        private const float DemoDuration = 4.2f;
        private const float EndTiltDegrees = 28f;

        public void Configure(bool isTitle)
        {
            if (titleScreen == isTitle) return;
            titleScreen = isTitle;
            if (built) ApplyLayout();
        }

        // 実際のボタンの間にカップを置く。画面が隠れている間に参照を設定してもよい。
        public void BindEndButtons(Button leftRetry, Button rightTitle)
        {
            leftButton = leftRetry ? leftRetry.transform as RectTransform : null;
            rightButton = rightTitle ? rightTitle.transform as RectTransform : null;
            if (built && !titleScreen)
            {
                PlaceEndHintInFront();
                AlignEndRow();
                ApplyButtonStates();
            }
        }

        // アンカーとオフセットで、デザインの枠の中にホストを置く。終了画面では、結び付けたボタンが最終的な行と説明文の位置を決める。
        // 拡大率は 1920x1080 を基準にした単位。
        public static CupMenuHint Create(RectTransform parent, bool isTitle, Vector2 anchor,
                                         Vector2 offset, float zoom = 1f, bool initiallyActive = true)
        {
            CupMenuHint hint = null;
            for (int i = 0; i < parent.childCount; ++i)
            {
                Transform child = parent.GetChild(i);
                if (child.name != HintName) continue;
                var candidate = child.GetComponent<CupMenuHint>();
                if (candidate && candidate.titleScreen == isTitle) { hint = candidate; break; }
            }
            bool fresh = hint == null;
            if (fresh)
            {
                var root = new GameObject(HintName, typeof(RectTransform));
                root.SetActive(false);
                root.transform.SetParent(parent, false);
                hint = root.AddComponent<CupMenuHint>();
            }
            else if (!initiallyActive) hint.gameObject.SetActive(false);

            var rect = (RectTransform)hint.transform;
            rect.anchorMin = rect.anchorMax = anchor;
            rect.anchoredPosition = offset;
            rect.sizeDelta = (isTitle ? TitleSize : EndSize) * Mathf.Max(0.1f, zoom);
            hint.Configure(isTitle);
            if (initiallyActive && !hint.gameObject.activeSelf) hint.gameObject.SetActive(true);
            return hint;
        }

        private void OnEnable()
        {
            // 古い設置済みの案内や、再生中のスクリプトの再読み込みでは、新しいフィールドができても以前の子が残っていることがある。
            if (!built || !row || !cup || !leftArrow || !rightArrow || !ghost || !legend || !leftState || !rightState || !keyboardLegend)
            {
                built = false;
                host = (RectTransform)transform;
                Transform old = host.Find("Artwork");
                if (old)
                {
                    Transform tag = old.Find("Japanese control legend");
                    if (tag && tag.GetComponent<RawImage>())
                    {
                        old.gameObject.SetActive(false);
                        old.name = "Retired cup hint artwork";
                        if (Application.isPlaying) Destroy(old.gameObject);
                        else DestroyImmediate(old.gameObject);
                    }
                }
                artwork = NewRect("Artwork", host);
                // 操作できないマスクで、元のボタンの範囲だけを塗る。塗った状態では元の文字を上に重ね、画像に焼き込まれた結果の文字も読めるようにする。
                leftState = NewImage("Retry gesture state", artwork, null);
                rightState = NewImage("Title gesture state", artwork, null);
                outlineTexture = Resources.Load<Texture2D>(Art + "EndButtonOutline");
                focusTexture = Resources.Load<Texture2D>(Art + "EndButtonFocus");
                retryAcceptedTexture = Resources.Load<Texture2D>(Art + "EndRetryAccepted");
                titleAcceptedTexture = Resources.Load<Texture2D>(Art + "EndTitleAccepted");
                legend = NewImage("Japanese control legend", artwork, null);
                row = NewRect("Gesture diagram", artwork);
                row.sizeDelta = new Vector2(176, 72);

                leftArrow = NewImage("Left arrow", row, "DirectionArrow");
                rightArrow = NewImage("Right arrow", row, "DirectionArrow");
                Place(leftArrow, -70, 0, 32, 24);
                Place(rightArrow, 70, 0, 32, 24);
                leftArrow.rectTransform.localScale = new Vector3(-1, 1, 1);

                ghost = NewImage("Previous cup position", row, "CupGhost");
                Place(ghost, 0, 0, 72, 72);
                cup = NewImage("Cup", row, "CupGlyph").rectTransform;
                keyboardLegend = NewKeyboardLegend(artwork);
                built = true;
            }
            ApplyLayout();
        }

        private static Text NewKeyboardLegend(Transform parent)
        {
            var label = NewRect("Keyboard control legend", parent).gameObject.AddComponent<Text>();
            label.font = MenuFont();
            label.fontSize = 30;
            label.color = Color.white;
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            var shadow = label.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, .6f);
            shadow.effectDistance = new Vector2(2f, -2f);
            label.gameObject.SetActive(false);
            return label;
        }

        // メニューと同じ丸ゴシック（M PLUS Rounded 1c）を使う。読み込まれていなければ標準フォント。
        private static Font MenuFont()
        {
            Font medium = null;
            foreach (var font in Resources.FindObjectsOfTypeAll<Font>())
            {
                if (!font || font.name.IndexOf("MPLUSRounded", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (font.name.IndexOf("Bold", System.StringComparison.OrdinalIgnoreCase) >= 0) return font;
                medium = font;
            }
            return medium ? medium : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private void ApplyInputMode()
        {
            showingKeyboard = CupInputMode.Keyboard;
            legend.enabled = !showingKeyboard;
            row.gameObject.SetActive(!showingKeyboard);
            keyboardLegend.gameObject.SetActive(showingKeyboard);
            keyboardLegend.text = titleScreen ? TitleKeys : EndKeys;
            var rect = keyboardLegend.rectTransform;
            rect.sizeDelta = legend.rectTransform.sizeDelta;
            rect.anchoredPosition = legend.rectTransform.anchoredPosition;
        }

        private static RectTransform NewRect(string label, Transform parent)
        {
            var child = new GameObject(label, typeof(RectTransform));
            child.transform.SetParent(parent, false);
            return (RectTransform)child.transform;
        }

        private static void Place(RawImage image, float x, float y, float w, float h)
        {
            image.rectTransform.anchoredPosition = new Vector2(x, y);
            image.rectTransform.sizeDelta = new Vector2(w, h);
        }

        private static RawImage NewImage(string label, Transform parent, string texture)
        {
            var child = new GameObject(label, typeof(RectTransform), typeof(RawImage));
            child.transform.SetParent(parent, false);
            var image = child.GetComponent<RawImage>();
            image.raycastTarget = false;
            if (texture != null) image.texture = Resources.Load<Texture2D>(Art + texture);
            return image;
        }

        private void ApplyLayout()
        {
            age = 0;
            endAccepted = null;
            ApplyButtonStates();
            var size = titleScreen ? TitleSize : EndSize;
            legend.texture = Resources.Load<Texture2D>(Art + (titleScreen ? "TitleLegend" : "DirectionLegend"));
            legend.rectTransform.sizeDelta = size;
            legend.rectTransform.anchoredPosition = Vector2.zero;
            artwork.sizeDelta = size;
            cup.sizeDelta = Vector2.one * (titleScreen ? 52f : 72f);
            leftArrow.enabled = rightArrow.enabled = ghost.enabled = !titleScreen;
            row.anchoredPosition = titleScreen ? new Vector2(247f - TitleSize.x * .5f, 0) : new Vector2(0, CaptionGap);
            if (titleScreen) row.localScale = Vector3.one;
            else PlaceEndHintInFront();
            Resize();
            DrawGesture(0);
            ApplyInputMode();
        }

        private void OnRectTransformDimensionsChange()
        {
            if (built) Resize();
        }

        private void Resize()
        {
            var size = titleScreen ? TitleSize : EndSize;
            float scale = Mathf.Min(host.rect.width / size.x, host.rect.height / size.y);
            artwork.localScale = Vector3.one * Mathf.Max(0f, scale);
            if (!titleScreen) AlignEndRow();
        }

        private void AlignEndRow()
        {
            // 絵も説明文も操作できず、説明文のホストの外へはみ出すことがある。切り抜きのマスクを使わず、既存のメニューのデザイン枠を使う。
            leftState.enabled = rightState.enabled = leftButton && rightButton;
            if (artwork.localScale.x <= 0f) return;
            Vector2 midpoint = new Vector2(0, CaptionGap);
            if (leftButton && rightButton)
            {
                Vector3 left = leftButton.TransformPoint(leftButton.rect.center);
                Vector3 right = rightButton.TransformPoint(rightButton.rect.center);
                midpoint = artwork.InverseTransformPoint((left + right) * 0.5f);
                Vector2 leftCenter = artwork.InverseTransformPoint(left);
                Vector2 rightCenter = artwork.InverseTransformPoint(right);
                SetUpEndButtons(leftCenter, rightCenter);
                // 配布した結果画面では、2つのボタンの幅が 30 px 違う。元の区切り線は枠の中心線上にあり、中点から 5 px 以内。
                var frame = host.parent as RectTransform;
                if (frame)
                {
                    float center = artwork.InverseTransformPoint(frame.TransformPoint(frame.rect.center)).x;
                    if (Mathf.Abs(midpoint.x - center) <= 6f) midpoint.x = center;
                }
            }
            if (row.anchoredPosition != midpoint) row.anchoredPosition = midpoint;
            Vector2 caption = midpoint - new Vector2(0, CaptionGap);
            if (legend.rectTransform.anchoredPosition != caption) legend.rectTransform.anchoredPosition = caption;
        }

        private void PlaceEndHintInFront()
        {
            // 元の結果画面の文字は、枠全体の1枚のテクスチャにある。カップ操作の案内を同じ枠の中に加え、受け付けた不透明な表示でその範囲を覆う。
            if (host.parent && leftButton && rightButton && leftButton.IsChildOf(host.parent) &&
                rightButton.IsChildOf(host.parent)) host.SetAsLastSibling();
        }

        private void SetUpEndButtons(Vector2 leftCenter, Vector2 rightCenter)
        {
            float gap = Mathf.Abs(rightCenter.x - leftCenter.x);
            // 結果画面とゲームオーバー画面では、ボタンの幅と間隔が違う。どちらでも矢印を輪郭の間の空きに収める。
            float fit = Mathf.Min(1f, gap / 340f);
            float width = Mathf.Min(228f * fit, gap - 150f * fit);
            Vector2 cell = new Vector2(width, 60f * fit);
            AlignCell(leftState.rectTransform, leftCenter, cell);
            AlignCell(rightState.rectTransform, rightCenter, cell);
            row.localScale = Vector3.one * fit;
            if (fit <= 0f) return;
            float arrowX = Mathf.Min(70f, (gap - width) / (2f * fit) - 23f);
            AlignCell(leftArrow.rectTransform, new Vector2(-arrowX, 0), new Vector2(32, 24));
            AlignCell(rightArrow.rectTransform, new Vector2(arrowX, 0), new Vector2(32, 24));
        }

        private static void AlignCell(RectTransform cell, Vector2 pos, Vector2 size)
        {
            if (cell.anchoredPosition != pos) cell.anchoredPosition = pos;
            if (cell.sizeDelta != size) cell.sizeDelta = size;
        }

        // 実際の左右の入力だけで呼ぶ。受け付け中は、メニュー側が両方のボタンをロックする。
        public void ShowEndAccepted(Button target)
        {
            if (!built || titleScreen || !target || !target.gameObject.activeInHierarchy) return;
            if (target.transform != leftButton && target.transform != rightButton) return;
            endAccepted = target;
            ApplyButtonStates();
            DrawGesture(age);
        }

        private void ApplyButtonStates()
        {
            bool show = !titleScreen && leftButton && rightButton;
            leftState.enabled = rightState.enabled = show;
            if (!show) return;
            // uGUI のホバー・押下の色が、透明な輪郭から透けて見えることがある。
            // キーボードのフォーカスには別の輪郭を使い、チェックは受け付けたときだけに使う。
            GameObject focused = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
            bool acceptedLeft = endAccepted && endAccepted.transform == leftButton;
            bool acceptedRight = endAccepted && endAccepted.transform == rightButton;
            leftState.texture = acceptedLeft ? retryAcceptedTexture :
                (!endAccepted && focused == leftButton.gameObject ? focusTexture : outlineTexture);
            rightState.texture = acceptedRight ? titleAcceptedTexture :
                (!endAccepted && focused == rightButton.gameObject ? focusTexture : outlineTexture);
        }

        private void LateUpdate()
        {
            if (!built) return;
            if (showingKeyboard != CupInputMode.Keyboard ||
                keyboardLegend.rectTransform.anchoredPosition != legend.rectTransform.anchoredPosition) ApplyInputMode();
            if (!titleScreen)
            {
                AlignEndRow();
                ApplyButtonStates();
                if (animateExample && !endAccepted) age = Mathf.Min(age + Time.unscaledDeltaTime, DemoDuration);
            }
            else if (animateExample) age += Time.unscaledDeltaTime;
            DrawGesture(animateExample ? age : 0);
        }

        private void DrawGesture(float time)
        {
            float dx;
            if (titleScreen)
            {
                float p = Mathf.Clamp01((Mathf.Repeat(time, 2.35f) - .35f) / .65f);
                dx = 6.5f * Mathf.Sin(p * 4 * Mathf.PI) * Mathf.Sin(p * Mathf.PI);
            }
            else
            {
                // 横に短く押してから静かに戻す。次の拍では左右を反転する。
                float side = time < 2.1f ? -1f : 1f;
                float t = time < 2.1f ? time : time - 2.1f;
                float stroke = time < DemoDuration
                    ? Ease((t - .38f) / .19f) * (1f - Ease((t - .66f) / .38f)) : 0f;
                if (endAccepted)
                {
                    side = endAccepted.transform == leftButton ? -1f : 1f;
                    stroke = 1f;
                }
                dx = side * 20f * stroke;
                ghost.color = new Color(1, 1, 1, .36f * stroke);
                leftArrow.color = new Color(1, 1, 1, .7f + (side < 0 ? .3f * stroke : 0));
                rightArrow.color = new Color(1, 1, 1, .7f + (side > 0 ? .3f * stroke : 0));
            }
            if (titleScreen)
            {
                cup.anchoredPosition = new Vector2(dx, 0);
                cup.localRotation = Quaternion.identity;
            }
            else
            {
                // 傾けて選ぶ：カップをその側へ傾ける（左は画面上で Z が正）。後ろにまっすぐな影を置く。
                cup.anchoredPosition = Vector2.zero;
                cup.localRotation = Quaternion.Euler(0f, 0f, -dx / 20f * EndTiltDegrees);
            }
        }

        private static float Ease(float x)
        {
            return .5f - .5f * Mathf.Cos(Mathf.Clamp01(x) * Mathf.PI);
        }

        // 実際の操作を受け付けたとき、通常のボタン処理の直前に呼ぶ。印はその画面が見えている間、ボタンに残る。
        public static void ShowConfirmation(Button button, float duration = 0.12f)
        {
            if (button == null || !button.gameObject.activeInHierarchy) return;
            var tick = NewImage("Cup confirm", button.transform, "ConfirmCheck");
            var rect = tick.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(1, 0.5f);
            rect.pivot = new Vector2(1, 0.5f);
            var parentRect = (RectTransform)button.transform;
            float size = Mathf.Min(40f, parentRect.rect.height * 0.64f, parentRect.rect.width * 0.16f);
            rect.sizeDelta = Vector2.one * size;
            rect.anchoredPosition = new Vector2(-size * 0.2f, 0);
            var lifetime = tick.gameObject.AddComponent<CupHintLifetime>();
            lifetime.ExpiresAt = Time.unscaledTime + Mathf.Max(0.04f, duration);
        }
    }

}
