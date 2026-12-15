using System;
using TMPro;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

/// <summary>初回設定・デバイス設定・ポーズ画面で共用する持ち方調整パネル。</summary>
public sealed class CupGripCalibrationView : MonoBehaviour
{
    const string ResourcesFolder = "CupGripCalibration/";
    const float CardWidth = 960f, CardHeight = 632f;
    const float ConfirmSeconds = .82f;
    static readonly Color Ink = new Color32(245, 248, 249, 255);
    static readonly Color Muted = new Color32(192, 208, 213, 255);
    static readonly Color Water = new Color32(141, 180, 197, 255);
    static readonly Color Track = new Color32(69, 86, 94, 255);
    static readonly Color ButtonFace = new Color32(49, 68, 76, 255);
    static readonly Color CardFace = new Color32(34, 50, 58, 255);
    static CupGripCalibrationView instance;
    static int closedFrame = -1;
    static TMP_FontAsset fallbackFont;
    static Sprite panelSprite;

    public static bool IsVisible => instance != null && instance.isActiveAndEnabled;
    public static bool BlocksInput => IsVisible || Time.frameCount == closedFrame;

    public static CupGripCalibrationView Show(ImuCalibration calibration, Action onReady,
        Action onCancel, string cancelLabel = "戻る", bool reuseSavedGrip = false)
    {
        if (IsVisible) return instance;
        if (calibration == null)
        {
            onCancel?.Invoke();
            return null;
        }
        var root = new GameObject("Cup grip calibration", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CupGripCalibrationView));
        var view = root.GetComponent<CupGripCalibrationView>();
        instance = view;
        view.Open(calibration, onReady, onCancel, cancelLabel, reuseSavedGrip);
        return view;
    }

    public void Close() { Dismiss(); }

    ImuCalibration sensor;
    Action ready, cancel;
    GameObject previousSelection;
    RectTransform canvasRect, card, fill;
    RawImage fromArt, toArt;
    Image progressTrack;
    TMP_Text counter, instruction, detail;
    readonly Image[] steps = new Image[3];
    Button back, again, keys;
    TMP_FontAsset font;
    Texture2D upright, forward, returning;
    AudioSource audioSource;
    AudioClip stepClip, readyClip;
    int displayed = -2;
    float enteredAt;
    Vector2 previousSize;
    bool closing, cursorWasVisible, ownsCursor, waitingForSaved, choseKeyboard;
    CursorLockMode previousCursorLock;

    void Open(ImuCalibration calibration, Action onReady, Action onCancel, string cancelLabel, bool reuseSavedGrip)
    {
        sensor = calibration;
        ready = onReady;
        cancel = onCancel;
        previousCursorLock = Cursor.lockState;
        cursorWasVisible = Cursor.visible;
        ownsCursor = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        previousSelection = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        canvasRect = (RectTransform)transform;
        var canvas = GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32750;
        var scaler = GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);
        scaler.matchWidthOrHeight = .5f;
        // キーボード操作中でも、この画面の間はカップの受信を開いて切り替えられるようにする。
        if (CupInputMode.Keyboard) CupInputMode.BeginDeviceProbe();
        PrepareResources(cancelLabel);
        Build(cancelLabel);
        waitingForSaved = reuseSavedGrip && sensor.GripReady;
        if (!waitingForSaved) sensor.BeginGripCalibration();
        Refresh();
    }

    void PrepareResources(string cancelLabel)
    {
        var fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
        const string required = "カップ操作に切り替え持ち方の調整接続を待っていますカップの電源と通信状態を確認してください。まっすぐ持つ普段使う手で秒ほど静かに保ってください。画面のほうへゆっくり傾けるカップをゆっくり前に傾けるカップのふちを画面に近づけ、そのまま少し待ってください。元の位置に戻す最初の姿勢で、もう一度まっすぐ持ってください。準備ができましたこの持ち方でゲームを操作できます。やり直す戻るタイトルへキーボード操作123/ ";
        foreach (var f in fonts)
        {
            if (f == null || f.name.IndexOf("RoundedMPlus", StringComparison.OrdinalIgnoreCase) < 0) continue;
            bool covers = true;
            // 動的フォントは文字が未登録でも追加できるため、実際に表示できるかを確かめる。
            foreach (char c in required + cancelLabel)
                if (!f.HasCharacter(c, false, true))
                {
                    covers = false;
                    break;
                }
            if (covers)
            {
                font = f;
                break;
            }
        }
        if (font == null)
        {
            if (fallbackFont == null)
            {
                var source = Resources.Load<Font>(ResourcesFolder + "GripGuideFallback");
                if (source != null) fallbackFont = TMP_FontAsset.CreateFontAsset(source);
            }
            font = fallbackFont != null ? fallbackFont : TMP_Settings.defaultFontAsset;
        }
        upright = Resources.Load<Texture2D>(ResourcesFolder + "Upright");
        forward = Resources.Load<Texture2D>(ResourcesFolder + "Forward");
        returning = Resources.Load<Texture2D>(ResourcesFolder + "Return");
        stepClip = Resources.Load<AudioClip>(ResourcesFolder + "Step");
        readyClip = Resources.Load<AudioClip>(ResourcesFolder + "Ready");
        var mixer = Resources.Load<AudioMixer>("CupCaperAudioMixer");
        var groups = mixer == null ? null : mixer.FindMatchingGroups("SFX");
        if (groups != null && groups.Length > 0)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;
            audioSource.ignoreListenerPause = true;
            audioSource.outputAudioMixerGroup = groups[0];
            audioSource.volume = .55f;
        }
    }

    void Build(string cancelLabel)
    {
        var scrim = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
        var bg = scrim.GetComponent<RectTransform>();
        bg.SetParent(canvasRect, false);
        bg.anchorMin = Vector2.zero; bg.anchorMax = Vector2.one;
        bg.offsetMin = bg.offsetMax = Vector2.zero;
        scrim.GetComponent<Image>().color = new Color32(11, 18, 22, 204);
        card = Place(canvasRect, "Panel", 0, 0, CardWidth, CardHeight);
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(.5f, .5f);
        card.anchoredPosition = Vector2.zero;
        Paint(card, new Color32(99, 123, 135, 255), true);
        Paint(Place(card, "Surface", 1.5f, 1.5f, CardWidth - 3f, CardHeight - 3f), CardFace, true);
        Label(card, "Title", "持ち方の調整", 46, 28, 650, 45, 34, Ink, TextAlignmentOptions.MidlineLeft, true);
        counter = Label(card, "Step count", "", 750, 28, 160, 45, 24, Water, TextAlignmentOptions.MidlineRight, false);
        for (int i = 0; i < steps.Length; i++)
            steps[i] = Paint(Place(card, "Step " + (i + 1), 48 + i * 291, 90, 280, 4), Track, false);
        fromArt = Art("Demonstration from");
        toArt = Art("Demonstration to");
        instruction = Label(card, "Instruction", "", 36, 386, 888, 60, 39, Ink, TextAlignmentOptions.Center, true);
        detail = Label(card, "Hint", "", 40, 449, 880, 46, 22, Muted, TextAlignmentOptions.Center, false);
        progressTrack = Paint(Place(card, "Hold progress", 305, 510, 350, 6), Track, false);
        fill = Place(progressTrack.rectTransform, "Fill", 0, 0, 350, 6);
        Paint(fill, Water, false);
        Paint(Place(card, "Footer rule", 48, 547, 864, 1), Track, false);
        back = MakeButton("Back", cancelLabel, 48, FinishCancelled);
        // カップが無くても遊べるよう、方向キーで傾ける操作に切り替える。
        keys = MakeButton("Keyboard", "キーボード操作", 398, UseKeyboard);
        again = MakeButton("Retry", "やり直す", 748, Restart);
        Link(back, keys, again);
        Link(keys, again, back);
        Link(again, back, keys);
        // 直前の決定入力が残っても画面を閉じないよう、最初は「やり直す」を選ぶ。
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(again.gameObject);
    }

    static void Link(Button button, Button right, Button left)
    {
        button.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = left,
            selectOnRight = right, selectOnUp = left, selectOnDown = right };
    }

    void UseKeyboard()
    {
        if (closing) return;
        if (sensor != null && sensor.GripActive) sensor.CancelGripCalibration();
        choseKeyboard = true;
        CupInputMode.UseKeyboard();
        Finish(true);
    }

    void Update()
    {
        if (closing) return;
        if (sensor == null)
        {
            Finish(false);
            return;
        }
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            Dismiss();
            return;
        }
        if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame) Restart();
#elif ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            Dismiss();
            return;
        }
        if (Input.GetKeyDown(KeyCode.R)) Restart();
#endif
        Refresh();
    }

    void LateUpdate()
    {
        if (closing || EventSystem.current == null || !again.IsInteractable()) return;
        GameObject selection = EventSystem.current.currentSelectedGameObject;
        // 背面のメニューや画像のクリックで外れたフォーカスをパネルに戻す。
        if (selection == null || !selection.transform.IsChildOf(transform))
            EventSystem.current.SetSelectedGameObject(again.gameObject);
    }

    void Refresh()
    {
        Vector2 size = canvasRect.rect.size;
        if (size != previousSize && size.x > 0 && size.y > 0)
        {
            previousSize = size;
            float scale = Mathf.Min(1f, (size.x - 26f) / CardWidth, (size.y - 24f) / CardHeight);
            card.localScale = Vector3.one * Mathf.Max(.05f, scale);
        }
        float now = Time.unscaledTime;
        int step = -1;
        if (sensor.HasFreshGripSample)
        {
            if (waitingForSaved)
            {
                waitingForSaved = false;
                if (sensor.CanUseGrip)
                {
                    Finish(true);
                    return;
                }
                sensor.BeginGripCalibration();
            }
            // 完了画面の表示中に別の端末が接続される場合がある。
            if (sensor.GripPhase == GripCalibrationPhase.Complete && !sensor.CanUseGrip)
                sensor.BeginGripCalibration();
            switch (sensor.GripPhase)
            {
                case GripCalibrationPhase.Forward: step = 1; break;
                case GripCalibrationPhase.Return: step = 2; break;
                case GripCalibrationPhase.Complete: step = 3; break;
                default: step = 0; break;
            }
        }
        if (step != displayed)
        {
            int old = displayed;
            displayed = step; enteredAt = now;
            counter.text = step < 0 ? "" : (Mathf.Min(step + 1, 3)) + " / 3";
            for (int i = 0; i < steps.Length; i++) steps[i].color = i <= step ? Water : Track;
            again.interactable = step < 3;
            back.interactable = step < 3;
            keys.interactable = step < 3;
            progressTrack.gameObject.SetActive(step >= 0);
            switch (step)
            {
                case -1:
                    instruction.text = "接続を待っています";
                    detail.text = "カップの電源と通信状態を確認してください。";
                    break;
                case 0:
                    instruction.text = "カップをまっすぐ持つ";
                    detail.text = "普段使う手で持ち、2秒ほど静かに保ってください。";
                    break;
                case 1:
                    instruction.text = "カップをゆっくり前に傾ける";
                    detail.text = "カップのふちを画面に近づけ、そのまま少し待ってください。";
                    break;
                case 2:
                    instruction.text = "元の位置に戻す";
                    detail.text = "最初の姿勢で、もう一度まっすぐ持ってください。";
                    break;
                case 3:
                    instruction.text = "準備ができました";
                    detail.text = "この持ち方でゲームを操作できます。";
                    break;
            }
            if (old >= 0 && step > old && audioSource != null)
            {
                var clip = step == 3 ? readyClip : stepClip;
                if (clip != null) audioSource.PlayOneShot(clip);
            }
            fromArt.texture = step == 2 && forward != null ? forward : upright;
            toArt.texture = step == 1 ? forward : step == 2 ? returning : null;
        }
        float age = now - enteredAt;
        float pose = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / .55f));
        if (toArt.texture == null) pose = 0f;
        fromArt.color = new Color(1, 1, 1, 1 - pose);
        toArt.color = new Color(1, 1, 1, pose);
        fromArt.enabled = fromArt.texture != null;
        toArt.enabled = toArt.texture != null;
        fill.sizeDelta = new Vector2(350f * (step >= 3 ? 1f : Mathf.Clamp01(sensor.GripProgress)), 6f);
        if (step == 3 && age >= ConfirmSeconds) Finish(true);
    }

    void Restart()
    {
        if (closing || sensor == null || displayed == 3) return;
        waitingForSaved = false;
        sensor.BeginGripCalibration();
        displayed = -2;
        Refresh();
    }

    void FinishCancelled() { Dismiss(); }

    void Dismiss()
    {
        bool complete = sensor != null && sensor.GripPhase == GripCalibrationPhase.Complete &&
                        sensor.CanUseGrip;
        Finish(complete);
    }

    void RestoreCursor()
    {
        if (!ownsCursor) return;
        ownsCursor = false;
        Cursor.lockState = previousCursorLock;
        Cursor.visible = cursorWasVisible;
    }

    void Finish(bool succeeded)
    {
        if (closing) return;
        closing = true;
        if (!succeeded && sensor != null && sensor.GripActive) sensor.CancelGripCalibration();
        // 持ち方が使える状態で閉じたらカップ操作、そうでなければ開く前の操作方法に戻す。
        if (succeeded && !choseKeyboard) CupInputMode.UseCup();
        CupInputMode.EndDeviceProbe();
        closedFrame = Time.frameCount;
        if (instance == this) instance = null;
        GetComponent<Canvas>().enabled = false;
        GetComponent<GraphicRaycaster>().enabled = false;
        card.gameObject.SetActive(false);
        RestoreCursor();
        if (EventSystem.current != null)
        {
            var selected = EventSystem.current.currentSelectedGameObject;
            if (selected != null && selected.transform.IsChildOf(transform))
                EventSystem.current.SetSelectedGameObject(null);
        }
        StartCoroutine(RestoreFocusAfterRelease());
        var action = succeeded ? ready : cancel;
        ready = cancel = null;
        action?.Invoke();
    }

    System.Collections.IEnumerator RestoreFocusAfterRelease()
    {
        // 閉じる操作が、同じフレームで背面のメニューにも届くのを防ぐ。
        yield return null;
        if (!IsVisible && EventSystem.current != null && EventSystem.current.currentSelectedGameObject == null &&
            previousSelection != null && previousSelection.activeInHierarchy)
            EventSystem.current.SetSelectedGameObject(previousSelection);
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        RestoreCursor();
        if (!closing && instance == this) CupInputMode.EndDeviceProbe();
        if (instance != this) return;
        instance = null;
        closedFrame = Time.frameCount;
        if (!closing && sensor != null && sensor.GripActive) sensor.CancelGripCalibration();
    }

    RawImage Art(string objectName)
    {
        var r = Place(card, objectName, 249, 98, 462, 286);
        var image = r.gameObject.AddComponent<RawImage>();
        image.raycastTarget = false;
        var aspect = r.gameObject.AddComponent<AspectRatioFitter>();
        aspect.aspectMode = AspectRatioFitter.AspectMode.WidthControlsHeight;
        aspect.aspectRatio = upright != null && upright.height > 0 ? (float)upright.width / upright.height : 920f / 570f;
        return image;
    }

    Button MakeButton(string objectName, string value, float x, UnityEngine.Events.UnityAction click)
    {
        var r = Place(card, objectName, x, 562, 164, 49);
        var face = Paint(r, ButtonFace, true);
        face.raycastTarget = true;
        var button = r.gameObject.AddComponent<Button>();
        button.targetGraphic = face;
        // 選択色は背景画像の色と乗算される。
        var colors = button.colors;
        face.color = Color.white;
        colors.normalColor = ButtonFace;
        colors.highlightedColor = new Color32(79, 103, 114, 255);
        colors.selectedColor = new Color32(79, 103, 114, 255);
        colors.pressedColor = new Color32(89, 119, 130, 255);
        colors.disabledColor = new Color32(41, 56, 62, 255);
        colors.fadeDuration = .08f;
        button.colors = colors;
        Label(r, "Label", value, 4, 0, 156, 49, 22, Ink, TextAlignmentOptions.Center, false);
        button.onClick.AddListener(click);
        return button;
    }

    TMP_Text Label(RectTransform parent, string objectName, string value, float x, float y, float w, float h,
        float size, Color color, TextAlignmentOptions alignment, bool bold)
    {
        var r = Place(parent, objectName, x, y, w, h);
        var t = r.gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.text = value;
        t.fontSize = size;
        t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        t.alignment = alignment;
        t.color = color;
        t.enableWordWrapping = true;
        t.raycastTarget = false;
        return t;
    }

    static RectTransform Place(RectTransform parent, string objectName, float x, float y, float w, float h)
    {
        var r = (RectTransform)new GameObject(objectName, typeof(RectTransform)).transform;
        r.SetParent(parent, false);
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(0, 1);
        r.anchoredPosition = new Vector2(x, -y);
        r.sizeDelta = new Vector2(w, h);
        return r;
    }

    static Image Paint(RectTransform r, Color color, bool rounded)
    {
        var image = r.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        if (rounded)
        {
            if (panelSprite == null)
            {
                const int n = 32, radius = 12;
                var pixels = new Color32[n * n];
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = Mathf.Max(radius - .5f - x, x - (n - radius - .5f), 0f);
                    float dy = Mathf.Max(radius - .5f - y, y - (n - radius - .5f), 0f);
                    float a = Mathf.Clamp01(radius + .5f - Mathf.Sqrt(dx * dx + dy * dy));
                    pixels[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
                var texture = new Texture2D(n, n, TextureFormat.RGBA32, false);
                texture.name = "Grip panel corners";
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.SetPixels32(pixels); texture.Apply(false, true);
                panelSprite = Sprite.Create(texture, new Rect(0, 0, n, n), Vector2.one * .5f, 100f, 0,
                    SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
            }
            image.sprite = panelSprite;
            image.type = Image.Type.Sliced;
        }
        return image;
    }
}
