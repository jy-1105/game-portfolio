using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CupCaper.Practice
{
    /// <summary>
    /// Tutorial-only interface: one short goal and the control hint for the current step.
    /// Water, countdown, pause and the end buttons all come from the main game's UI.
    /// This component reads no keys of its own.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CupPracticeHUD : MonoBehaviour
    {
        enum Moment { Start, Walk, Turn, Challenge, Success, Try, Goal }
        static readonly Color Ink = new Color(.055f, .13f, .15f, .88f);
        static readonly Color Water = new Color(.61f, .91f, .98f, 1f);
        Font font;
        RectTransform canvas, card;
        Text heading, direction;
        bool keyboard;
        bool waitingForCup, hidden;
        Moment moment;

        void Awake()
        {
            font = Resources.Load<Font>("CupPracticeStage/PracticeJapanese");
            canvas = Rect("Practice instruction canvas", null);
            if (canvas.gameObject.scene != gameObject.scene)
                SceneManager.MoveGameObjectToScene(canvas.gameObject, gameObject.scene);
            var overlay = canvas.gameObject.AddComponent<Canvas>();
            overlay.renderMode = RenderMode.ScreenSpaceOverlay;
            overlay.sortingOrder = 30;   // under the countdown (90) and the pause menu
            var scaler = canvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = .4f;

            card = Panel("Practice instruction", canvas, Ink);
            // Tall enough for a two-line direction (hand action, then what to check on screen).
            Place(card, .5f, 0, 0, 89, 670, 112);
            var edge = Panel("Water edge", card, Water);
            Place(edge, 0, .5f, 1.5f, 0, 3, 112);
            heading = Label(card, 17, Water, 26, 76, 620, 28);
            direction = Label(card, 23, Color.white, 26, 10, 620, 64);
            ShowStart();
        }

        /// <summary>Use the main game's menu fonts; the bundled subset lacks many of the card's kanji.</summary>
        public void UseFonts(Font headingFont, Font bodyFont)
        {
            if (heading && headingFont) heading.font = headingFont;
            if (direction && bodyFont) direction.font = bodyFont;
        }

        public void SetKeyboardInput(bool value)
        {
            if (keyboard == value && heading && heading.text.Length > 0) return;
            keyboard = value;
            Refresh();
        }
        public void ShowStart() => Show(Moment.Start);
        public void ShowMovement() => Show(Moment.Walk);
        public void ShowTurn() => Show(Moment.Turn);
        public void ShowChallenge() => Show(Moment.Challenge);
        public void ShowOutcome(bool success) => Show(success ? Moment.Success : Moment.Try);
        public void ShowGoal() => Show(Moment.Goal);

        public void ShowWaitingForCup(bool waiting)
        {
            waitingForCup = waiting;
            Refresh();
        }

        public void HideAll()
        {
            hidden = true;
            if (card) card.gameObject.SetActive(false);
        }

        public void SetCardVisible(bool visible)
        {
            if (card && !hidden && card.gameObject.activeSelf != visible) card.gameObject.SetActive(visible);
        }

        void Show(Moment value)
        {
            moment = value;
            Refresh();
        }

        void Refresh()
        {
            if (!heading) return;
            if (waitingForCup)
            {
                heading.text = "カップとの接続が切れました";
                direction.text = "カップの電源と接続を確認してください。\n接続が戻ると、自動で再開します";
                return;
            }
            switch (moment)
            {
                case Moment.Start:
                    heading.text = "朝の台所";
                    direction.text = "カップに水をくんだ。今朝も窓辺でひと息つこう";
                    break;
                case Moment.Walk:
                    heading.text = "揺れる水面";
                    direction.text = keyboard ? "手の震えで、水面が揺れる\n移動は自動。矢印キーでカップをまっすぐに"
                                              : "手の震えで、水面が揺れる\n移動は自動。手元のカップはまっすぐに";
                    break;
                case Moment.Turn:
                    heading.text = "廊下の角";
                    direction.text = "Dキーを押して右に曲がる";
                    break;
                case Moment.Challenge:
                    heading.text = "カップが左に傾いた";
                    direction.text = keyboard ? "→キーで、画面のカップを少し右へ\n画面のカップがまっすぐになったら、そのまま1秒"
                                              : "手元のカップを少し右へ\n画面のカップがまっすぐになったら、そのまま1秒";
                    break;
                case Moment.Success:
                    heading.text = "持ち直せた";
                    direction.text = "水面が落ち着いた。さあ、先へ進もう";
                    break;
                case Moment.Try:
                    heading.text = "少しこぼれた";
                    direction.text = "まだ水は残っている。このまま運ぼう";
                    break;
                case Moment.Goal:
                    heading.text = "いつもの席";
                    direction.text = "窓辺のテーブルが見えてきた";
                    break;
            }
        }

        void OnDestroy()
        {
            if (canvas) Destroy(canvas.gameObject);
        }

        Text Label(Transform parent, int size, Color color, float x, float y, float w, float h)
        {
            var rect = Rect("Label", parent);
            Place(rect, 0, 0, x + w * .5f, y + h * .5f, w, h);
            var label = rect.gameObject.AddComponent<Text>();
            label.font = font;
            label.fontSize = size; label.color = color; label.alignment = TextAnchor.MiddleLeft;
            label.supportRichText = false; label.raycastTarget = false;
            label.resizeTextForBestFit = true; label.resizeTextMinSize = Mathf.Max(12, size - 6); label.resizeTextMaxSize = size;
            return label;
        }

        static RectTransform Panel(string name, Transform parent, Color color)
        {
            var rect = Rect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color; image.raycastTarget = false;
            return rect;
        }

        static RectTransform Rect(string name, Transform parent)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            return rect;
        }

        static void Place(RectTransform rect, float ax, float ay, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(ax, ay);
            rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
        }
    }
}
