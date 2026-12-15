using UnityEngine;
using UnityEngine.UI;

// 立て直し課題の警告・成功・失敗を、画面内のカップの上に画像で知らせる。
// 成功と失敗は CupCorrectionJudge の既存イベントを受けるだけで、判定には関わらない。
// 警告は SpillNoticeText の表示状態（点滅ではなく、実際に水があふれているか）を読む。
// 旧テキストは GameObject を残したまま CanvasGroup で見た目だけ消すので、実機 LED の制御はそのまま動く。
[DisallowMultipleComponent]
public class ChallengeFeedbackUI : MonoBehaviour
{
    [Header("参照")]
    [Tooltip("判定イベントと旧テキストの参照元。未設定なら同じオブジェクトから取る。")]
    public HudController hud;

    [Header("画像")]
    public Sprite warningSprite;
    public Sprite successSprite;
    public Sprite failSprite;
    public Sprite sparkleSprite;
    public Sprite dropletSprite;

    [Header("配置（1920×1080 基準、PNG の透明な余白を含む大きさ）")]
    [Tooltip("画面に対する表示位置（左下 0,0 ～ 右上 1,1）。解像度や縦横比が変わっても同じ割合の位置に出る。")]
    public Vector2 anchor = new Vector2(1f, 0f);
    [Tooltip("アンカーからのずれ（ピクセル）。カップの縁との間隔の微調整に使う。")]
    public Vector2 offset = new Vector2(-380f, 210f);
    public Vector2 warningSize = new Vector2(105f, 90f);
    public Vector2 successSize = new Vector2(300f, 90f);
    public Vector2 failSize = new Vector2(105f, 90f);
    [Tooltip("旧テキスト（Warning / Success / Fail）の見た目を隠す。オブジェクトと点滅処理は残す。")]
    public bool hideLegacyText = true;

    [Header("警告")]
    public float warningEnterSeconds = 0.15f;
    public float warningExitSeconds = 0.15f;
    [Tooltip("脈動の周期（秒）。")]
    public float warningPulsePeriod = 0.5f;
    [Tooltip("脈動の大きさ。0.04 なら 0.96 ～ 1.04 倍。")]
    public float warningPulseAmount = 0.04f;
    [Tooltip("脈動に合わせた上下の動き（ピクセル）。")]
    public float warningBobPixels = 2f;
    public float warningExitScale = 0.85f;
    [Tooltip("流出が途切れてから消し始めるまでの猶予（秒）。一瞬の途切れでちらつかないようにする。")]
    public float warningReleaseSeconds = 0.08f;

    [Header("成功")]
    public float successSeconds = 1.2f;
    [Tooltip("0.70 → 1.12 倍に広がり終える時刻。")]
    public float successPopEnd = 0.13f;
    [Tooltip("弾んで 1.0 倍に戻り終える時刻。")]
    public float successSettleEnd = 0.34f;
    [Tooltip("上へ消え始める時刻。")]
    public float successFadeStart = 0.85f;
    [Tooltip("登場時に下から上がってくる距離（ピクセル）。")]
    public float successEnterRisePixels = 16f;
    [Tooltip("消えるときに上がる距離（ピクセル）。")]
    public float successExitRisePixels = 22f;
    [Range(0, 8)] public int sparkleCount = 5;
    [Tooltip("きらめきが出る時刻の範囲（秒）。")]
    public Vector2 sparkleStartWindow = new Vector2(0.34f, 0.74f);
    public Vector2 sparkleLifeRange = new Vector2(0.32f, 0.46f);
    public Vector2 sparkleSizeRange = new Vector2(16f, 29f);
    [Tooltip("きらめきが外へ広がる距離（ピクセル）。")]
    public float sparkleSpreadPixels = 10f;
    [Range(0f, 1f)] public float sparkleMaxAlpha = 0.9f;

    [Header("失敗")]
    public float failSeconds = 1.1f;
    [Tooltip("上から降りて現れ終える時刻。")]
    public float failEnterEnd = 0.2f;
    [Tooltip("下へ消え始める時刻。")]
    public float failFadeStart = 0.75f;
    public float failEnterDropPixels = 10f;
    public float failExitDropPixels = 18f;
    [Range(0, 4)] public int dropletCount = 3;
    [Tooltip("しずくが出る時刻の範囲（秒）。")]
    public Vector2 dropletStartWindow = new Vector2(0.22f, 0.45f);
    public float dropletLife = 0.45f;
    public Vector2 dropletWidthRange = new Vector2(11f, 15f);
    [Tooltip("しずくの重力加速度（ピクセル/秒²）。")]
    public float dropletGravity = 900f;
    [Tooltip("アイコン中心から見た、しずくが出る高さ（アイコンの高さに対する割合）。")]
    public float dropletSpawnHeight = -0.36f;

    enum Verdict { None, Success, Fail }
    enum WarningPhase { Hidden, Enter, Hold, Exit }

    struct Particle
    {
        public float start, life, size, rotation, spin;
        public Vector2 from, direction;
    }

    RectTransform root;
    Image warningImage, successImage, failImage;
    Image[] sparkles = new Image[0];
    Image[] droplets = new Image[0];
    Particle[] sparkleData = new Particle[0];
    Particle[] dropletData = new Particle[0];

    CupCorrectionJudge boundJudge;
    CanvasGroup[] legacyGroups = new CanvasGroup[0];
    float[] legacyAlpha = new float[0];
    bool warnedMissingSprites;

    Verdict verdict;
    float verdictTime;
    WarningPhase warningPhase;
    float warningTime;
    float spillOffTime;
    float exitFromAlpha = 1f, exitFromScale = 1f, exitFromY;
    // 判定ごとの位置のばらつき。全体の乱数（課題の発生間隔など）を消費しないよう専用にする。
    readonly System.Random random = new System.Random();

    bool Ready => warningSprite != null && successSprite != null && failSprite != null;

    void Awake()
    {
        if (hud == null) hud = GetComponent<HudController>();
    }

    void OnEnable()
    {
        if (hud == null) hud = GetComponent<HudController>();
        if (!Ready)
        {
            if (!warnedMissingSprites) Debug.LogWarning("ChallengeFeedbackUI: 判定画像が未設定のため、旧テキストのまま表示します。", this);
            warnedMissingSprites = true;
            return;
        }
        EnsureBuilt();
        HideLegacyText();
        ResetVisuals();
        Bind();
    }

    void OnDisable()
    {
        Unbind();
        ResetVisuals();
        RestoreLegacyText();
    }

    // HudController の判定元は、シーン構築後やチュートリアルの初期化で差し替わることがある。
    void Bind()
    {
        CupCorrectionJudge judge = hud != null ? hud.judge : null;
        if (judge == boundJudge) return;
        Unbind();
        boundJudge = judge;
        if (boundJudge == null) return;
        boundJudge.OnCorrectionSuccess += HandleSuccess;
        boundJudge.OnCorrectionFailed += HandleFail;
    }

    void Unbind()
    {
        if (boundJudge != null)
        {
            boundJudge.OnCorrectionSuccess -= HandleSuccess;
            boundJudge.OnCorrectionFailed -= HandleFail;
        }
        boundJudge = null;
    }

    GamePlayState? CurrentState =>
        boundJudge != null && boundJudge.gameStateManager != null ? boundJudge.gameStateManager.State : (GamePlayState?)null;

    void HandleSuccess() => BeginVerdict(Verdict.Success);
    void HandleFail() => BeginVerdict(Verdict.Fail);

    void BeginVerdict(Verdict next)
    {
        // ゲームオーバー・クリアの表示を優先する（失敗の減点で水が尽きた場合など）。
        if (!isActiveAndEnabled || root == null || CurrentState != GamePlayState.Playing) return;
        // 警告と前の判定は残さず、すぐに新しい判定を始める。
        ResetVisuals();
        verdict = next;
        verdictTime = 0f;
        if (next == Verdict.Success) PrepareSparkles();
        else PrepareDroplets();
        Image image = next == Verdict.Success ? successImage : failImage;
        SetAlpha(image, 0f);
        image.gameObject.SetActive(true);
        ApplyLayout();
        Animate(0f);
    }

    void LateUpdate()
    {
        if (root == null) return;
        Bind();

        GamePlayState? state = CurrentState;
        // 一時停止中はそのまま止める（timeScale も 0 になる）。
        if (state == GamePlayState.Paused) return;
        if (state != GamePlayState.Playing)
        {
            if (verdict != Verdict.None || warningPhase != WarningPhase.Hidden) ResetVisuals();
            return;
        }

        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        ApplyLayout();

        if (verdict != Verdict.None)
        {
            verdictTime += dt;
            float duration = verdict == Verdict.Success ? successSeconds : failSeconds;
            if (verdictTime >= duration)
            {
                // 判定の表示が終わったら、まだあふれているかを見直して警告に戻す。
                ResetVisuals();
                spillOffTime = 0f;
            }
            else
            {
                Animate(verdictTime);
                return;
            }
        }

        UpdateWarning(dt);
    }

    bool IsSpilling()
    {
        Text notice = hud != null ? hud.spillNoticeText : null;
        return notice != null && notice.gameObject.activeSelf;
    }

    void UpdateWarning(float dt)
    {
        bool spilling = IsSpilling();
        spillOffTime = spilling ? 0f : spillOffTime + dt;
        bool want = spilling || spillOffTime < warningReleaseSeconds;

        switch (warningPhase)
        {
            case WarningPhase.Hidden:
                if (!spilling) return;
                warningPhase = WarningPhase.Enter;
                warningTime = 0f;
                warningImage.gameObject.SetActive(true);
                break;
            case WarningPhase.Enter:
            case WarningPhase.Hold:
                warningTime += dt;
                if (!want) { BeginWarningExit(); break; }
                if (warningPhase == WarningPhase.Enter && warningTime >= warningEnterSeconds)
                {
                    warningPhase = WarningPhase.Hold;
                    warningTime -= warningEnterSeconds;
                }
                break;
            case WarningPhase.Exit:
                warningTime += dt;
                if (spilling)
                {
                    // 消えかけの濃さから戻し、ぱっと消えて出直す見え方を避ける。
                    float alpha = warningImage.color.a;
                    warningPhase = WarningPhase.Enter;
                    warningTime = (1f - Mathf.Pow(1f - Mathf.Clamp01(alpha), 1f / 3f)) * warningEnterSeconds;
                }
                else if (warningTime >= warningExitSeconds)
                {
                    warningPhase = WarningPhase.Hidden;
                    warningImage.gameObject.SetActive(false);
                    return;
                }
                break;
        }
        AnimateWarning();
    }

    void BeginWarningExit()
    {
        exitFromAlpha = warningImage.color.a;
        exitFromScale = warningImage.rectTransform.localScale.x;
        exitFromY = warningImage.rectTransform.anchoredPosition.y;
        warningPhase = WarningPhase.Exit;
        warningTime = 0f;
    }

    void AnimateWarning()
    {
        float scale, alpha, y = 0f;
        switch (warningPhase)
        {
            case WarningPhase.Enter:
            {
                float p = Mathf.Clamp01(warningTime / Mathf.Max(0.001f, warningEnterSeconds));
                scale = p < 0.6f
                    ? Mathf.Lerp(0.75f, 1.08f, EaseOutCubic(p / 0.6f))
                    : Mathf.Lerp(1.08f, 1f, EaseInOutSine((p - 0.6f) / 0.4f));
                alpha = EaseOutCubic(p);
                break;
            }
            case WarningPhase.Hold:
            {
                // 点滅はさせず、ゆっくり大きさと高さだけを揺らす。
                float wave = Mathf.Sin(warningTime / Mathf.Max(0.05f, warningPulsePeriod) * Mathf.PI * 2f);
                scale = 1f + warningPulseAmount * wave;
                alpha = 1f;
                y = warningBobPixels * wave;
                break;
            }
            case WarningPhase.Exit:
            {
                float p = Mathf.Clamp01(warningTime / Mathf.Max(0.001f, warningExitSeconds));
                float e = EaseOutCubic(p);
                scale = Mathf.Lerp(exitFromScale, warningExitScale, e);
                alpha = Mathf.Lerp(exitFromAlpha, 0f, e);
                y = exitFromY;
                break;
            }
            default: return;
        }
        Place(warningImage, scale, alpha, y);
    }

    void Animate(float t)
    {
        if (verdict == Verdict.Success) AnimateSuccess(t);
        else if (verdict == Verdict.Fail) AnimateFail(t);
    }

    void AnimateSuccess(float t)
    {
        float scale = 1f, alpha = 1f, y = 0f;
        if (t < successPopEnd)
        {
            float e = EaseOutCubic(t / Mathf.Max(0.001f, successPopEnd));
            scale = Mathf.Lerp(0.70f, 1.12f, e);
            alpha = e;
            y = -successEnterRisePixels * (1f - e);
        }
        else if (t < successSettleEnd)
        {
            // 少しだけ 1.0 を下回ってから戻る、弾むような収まり。
            float p = (t - successPopEnd) / Mathf.Max(0.001f, successSettleEnd - successPopEnd);
            float decay = (1f - p) * (1f - p);
            scale = 1f + 0.12f * Mathf.Cos(p * Mathf.PI * 1.5f) * decay;
        }
        else if (t >= successFadeStart)
        {
            float p = Mathf.Clamp01((t - successFadeStart) / Mathf.Max(0.001f, successSeconds - successFadeStart));
            y = successExitRisePixels * EaseOutSine(p);
            alpha = 1f - EaseInOutSine(p);
        }
        Place(successImage, scale, alpha, y);

        for (int i = 0; i < sparkles.Length; i++)
        {
            Image s = sparkles[i];
            if (i >= sparkleCount) { if (s.gameObject.activeSelf) s.gameObject.SetActive(false); continue; }
            Particle d = sparkleData[i];
            float local = (t - d.start) / d.life;
            bool alive = local >= 0f && local < 1f;
            if (s.gameObject.activeSelf != alive) s.gameObject.SetActive(alive);
            if (!alive) continue;
            float a = local < 0.3f ? EaseOutCubic(local / 0.3f) : 1f - EaseInOutSine((local - 0.3f) / 0.7f);
            float grow = local < 0.35f ? Mathf.Lerp(0.4f, 1f, EaseOutCubic(local / 0.35f)) : Mathf.Lerp(1f, 0.7f, (local - 0.35f) / 0.65f);
            RectTransform rt = s.rectTransform;
            rt.sizeDelta = new Vector2(d.size, d.size);
            rt.anchoredPosition = d.from + d.direction * (sparkleSpreadPixels * EaseOutCubic(local)) + new Vector2(0f, y);
            rt.localScale = Vector3.one * grow;
            rt.localRotation = Quaternion.Euler(0f, 0f, d.rotation + d.spin * local);
            SetAlpha(s, a * sparkleMaxAlpha);
        }
    }

    void AnimateFail(float t)
    {
        float scale = 1f, alpha = 1f, y = 0f;
        if (t < failEnterEnd)
        {
            float e = EaseOutCubic(t / Mathf.Max(0.001f, failEnterEnd));
            scale = Mathf.Lerp(0.85f, 1f, e);
            alpha = e;
            y = failEnterDropPixels * (1f - e);
        }
        else if (t >= failFadeStart)
        {
            float p = Mathf.Clamp01((t - failFadeStart) / Mathf.Max(0.001f, failSeconds - failFadeStart));
            float e = EaseInOutSine(p);
            y = -failExitDropPixels * e;
            alpha = 1f - e;
        }
        Place(failImage, scale, alpha, y);

        for (int i = 0; i < droplets.Length; i++)
        {
            Image s = droplets[i];
            if (i >= dropletCount) { if (s.gameObject.activeSelf) s.gameObject.SetActive(false); continue; }
            Particle d = dropletData[i];
            float age = t - d.start;
            float local = age / d.life;
            bool alive = local >= 0f && local < 1f;
            if (s.gameObject.activeSelf != alive) s.gameObject.SetActive(alive);
            if (!alive) continue;
            // 初速は小さく、重力で加速しながら落ちる。
            float fall = d.spin * age + 0.5f * dropletGravity * age * age;
            float a = local < 0.15f ? EaseOutCubic(local / 0.15f) : 1f - EaseInSine((local - 0.15f) / 0.85f);
            RectTransform rt = s.rectTransform;
            rt.sizeDelta = DropletSize(d.size);
            rt.anchoredPosition = d.from + new Vector2(0f, -fall);
            rt.localScale = new Vector3(1f - 0.08f * local, 1f + 0.15f * local, 1f);
            SetAlpha(s, a);
        }
    }

    void PrepareSparkles()
    {
        int count = Mathf.Min(sparkleCount, sparkles.Length);
        // 文字のまわりの楕円上に、偏らないよう角度を分けて置く。
        float baseAngle = Range(0f, Mathf.PI * 2f);
        Vector2 radii = new Vector2(successSize.x * 0.46f, successSize.y * 0.42f);
        for (int i = 0; i < count; i++)
        {
            float angle = baseAngle + (i + Range(-0.3f, 0.3f)) / Mathf.Max(1, count) * Mathf.PI * 2f;
            Vector2 unit = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            float reach = Range(0.92f, 1.08f);
            Vector2 from = new Vector2(unit.x * radii.x, unit.y * radii.y) * reach;
            sparkleData[i] = new Particle
            {
                start = Mathf.Lerp(sparkleStartWindow.x, sparkleStartWindow.y, (i + Range(0f, 0.8f)) / Mathf.Max(1, count)),
                life = Range(sparkleLifeRange.x, sparkleLifeRange.y),
                size = Range(sparkleSizeRange.x, sparkleSizeRange.y),
                rotation = Range(-20f, 20f),
                spin = Range(-35f, 35f),
                from = from,
                direction = (from.sqrMagnitude > 0.01f ? from.normalized : Vector2.up) * Range(0.6f, 1f),
            };
        }
        Shuffle(sparkleData, count);
    }

    void PrepareDroplets()
    {
        int count = Mathf.Min(dropletCount, droplets.Length);
        for (int i = 0; i < count; i++)
        {
            float spread = count > 1 ? (i / (float)(count - 1) - 0.5f) : 0f;
            dropletData[i] = new Particle
            {
                start = Mathf.Lerp(dropletStartWindow.x, dropletStartWindow.y, count > 1 ? i / (float)(count - 1) : 0f) + Range(-0.03f, 0.03f),
                life = dropletLife * Range(0.9f, 1.1f),
                size = Range(dropletWidthRange.x, dropletWidthRange.y),
                spin = Range(20f, 60f),   // 落ち始めの初速（ピクセル/秒）
                from = new Vector2(spread * failSize.x * 0.26f + Range(-4f, 4f), failSize.y * dropletSpawnHeight),
            };
        }
        Shuffle(dropletData, count);
    }

    Vector2 DropletSize(float width)
    {
        if (dropletSprite == null) return new Vector2(width, width);
        Rect r = dropletSprite.rect;
        return new Vector2(width, width * r.height / Mathf.Max(1f, r.width));
    }

    // 出る時刻の順は保ったまま、位置だけを入れ替える。
    void Shuffle(Particle[] items, int count)
    {
        for (int i = count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            Vector2 from = items[i].from, direction = items[i].direction;
            items[i].from = items[j].from; items[i].direction = items[j].direction;
            items[j].from = from; items[j].direction = direction;
        }
    }

    float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);

    void Place(Image image, float scale, float alpha, float y)
    {
        RectTransform rt = image.rectTransform;
        rt.localScale = new Vector3(scale, scale, 1f);
        rt.anchoredPosition = new Vector2(0f, y);
        SetAlpha(image, alpha);
    }

    static void SetAlpha(Image image, float alpha)
    {
        Color c = image.color;
        c.a = alpha;
        image.color = c;
    }

    void ApplyLayout()
    {
        root.anchorMin = root.anchorMax = anchor;
        root.anchoredPosition = offset;
        warningImage.rectTransform.sizeDelta = warningSize;
        successImage.rectTransform.sizeDelta = successSize;
        failImage.rectTransform.sizeDelta = failSize;
    }

    void ResetVisuals()
    {
        verdict = Verdict.None;
        verdictTime = 0f;
        warningPhase = WarningPhase.Hidden;
        warningTime = 0f;
        if (root == null) return;
        Hide(warningImage);
        Hide(successImage);
        Hide(failImage);
        foreach (Image s in sparkles) Hide(s);
        foreach (Image d in droplets) Hide(d);
    }

    static void Hide(Image image)
    {
        if (image == null) return;
        SetAlpha(image, 0f);
        image.rectTransform.localScale = Vector3.one;
        image.gameObject.SetActive(false);
    }

    // 画像はすべて最初に作り、以降は表示の切り替えだけで使い回す。
    void EnsureBuilt()
    {
        if (root != null) return;
        var go = new GameObject("ChallengeFeedback", typeof(RectTransform));
        go.layer = gameObject.layer;
        root = (RectTransform)go.transform;
        root.SetParent(transform, false);
        root.SetAsLastSibling();
        root.pivot = new Vector2(0.5f, 0.5f);
        root.sizeDelta = Vector2.zero;

        warningImage = CreateImage("Warning", warningSprite);
        failImage = CreateImage("Fail", failSprite);
        droplets = new Image[4];
        dropletData = new Particle[droplets.Length];
        for (int i = 0; i < droplets.Length; i++) droplets[i] = CreateImage("Droplet" + i, dropletSprite);
        successImage = CreateImage("Success", successSprite);
        sparkles = new Image[8];
        sparkleData = new Particle[sparkles.Length];
        for (int i = 0; i < sparkles.Length; i++) sparkles[i] = CreateImage("Sparkle" + i, sparkleSprite);
        ApplyLayout();
    }

    Image CreateImage(string name, Sprite sprite)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = gameObject.layer;
        go.transform.SetParent(root, false);
        Image image = go.AddComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        image.raycastTarget = false;
        image.maskable = false;
        image.color = new Color(1f, 1f, 1f, 0f);
        RectTransform rt = image.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        go.SetActive(false);
        return image;
    }

    void HideLegacyText()
    {
        if (!hideLegacyText || hud == null || legacyGroups.Length > 0) return;
        Text[] texts = { hud.spillNoticeText, hud.correctionResultText };
        legacyGroups = new CanvasGroup[texts.Length];
        legacyAlpha = new float[texts.Length];
        for (int i = 0; i < texts.Length; i++)
        {
            if (texts[i] == null) continue;
            CanvasGroup group = texts[i].GetComponent<CanvasGroup>();
            if (group == null) group = texts[i].gameObject.AddComponent<CanvasGroup>();
            legacyGroups[i] = group;
            legacyAlpha[i] = group.alpha;
            group.alpha = 0f;
            group.blocksRaycasts = false;
            group.interactable = false;
        }
    }

    void RestoreLegacyText()
    {
        for (int i = 0; i < legacyGroups.Length; i++)
            if (legacyGroups[i] != null) legacyGroups[i].alpha = legacyAlpha[i];
        legacyGroups = new CanvasGroup[0];
        legacyAlpha = new float[0];
    }

    static float EaseOutCubic(float x) { x = Mathf.Clamp01(x); float k = 1f - x; return 1f - k * k * k; }
    static float EaseInOutSine(float x) => -(Mathf.Cos(Mathf.PI * Mathf.Clamp01(x)) - 1f) * 0.5f;
    static float EaseOutSine(float x) => Mathf.Sin(Mathf.Clamp01(x) * Mathf.PI * 0.5f);
    static float EaseInSine(float x) => 1f - Mathf.Cos(Mathf.Clamp01(x) * Mathf.PI * 0.5f);
}
