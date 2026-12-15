using TMPro;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UI;

// ステージの準備と持ち方の調整が済んだら、カウントダウンしてゲームを開始する。
public class StartCountdown : MonoBehaviour
{
    [Tooltip("カウントダウンと連動するゲーム進行コンポーネント。未設定ならシーン内で探す。")]
    public GameStateManager gameStateManager;
    [Tooltip("日本語表示に使うTMPフォント。未設定ならTMPの既定フォントを使う。")]
    public TMP_FontAsset font;
    [Min(1)] public int countFrom = 3;
    [Min(0.2f)] public float stepSeconds = 1f;
    public string goText = "スタート！";
    [Min(0f)] public float goSeconds = 0.7f;
    [Tooltip("カウントダウンを1フレームで進める時間の上限（実時間・秒）。")]
    [Min(0.02f)] public float maxFrameSeconds = 0.1f;
    [Tooltip("カウントダウンを表示するキャンバスの描画順。")]
    public int sortingOrder = 90;
    [Tooltip("数字と「スタート！」の後ろに敷く背景の不透明度。リニア色空間では見た目より薄く合成されるため、高めにする。")]
    [Range(0f, 1f)] public float backdropOpacity = 0.94f;

    [Header("カウントダウンの効果音")]
    public AudioClip count3Clip;
    public AudioClip count2Clip;
    public AudioClip count1Clip;
    public AudioClip startClip;
    [Tooltip("数字を表示するときの効果音の音量。")]
    [Range(0f, 1f)] public float countVolume = 0.5f;
    [Tooltip("開始を知らせる効果音の音量。")]
    [Range(0f, 1f)] public float startVolume = 0.65f;

    enum Phase { Waiting, Counting, Go, Done }
    Phase phase;
    float time;
    Canvas canvas;
    GameObject countdownRoot;
    CanvasGroup group;
    TMP_Text label;
    AudioSource sfxSource;
    RectTransform labelRect, backdropRect;
    int shownStep = -1;

    void Start()
    {
        if (gameStateManager == null) gameStateManager = FindObjectOfType<GameStateManager>();
        BuildView();
        SetVisible(false);
    }

    void Update()
    {
        if (gameStateManager == null) return;
        // リトライ直後の重いフレームでも数字を飛ばさないよう、加算時間に上限を設ける。
        float dt = Mathf.Min(Time.unscaledDeltaTime, maxFrameSeconds);
        if (gameStateManager.IsPausedBeforeStart) return;

        switch (phase)
        {
            case Phase.Waiting: UpdateWaiting(); break;
            case Phase.Counting: UpdateCounting(dt); break;
            case Phase.Go: UpdateGo(dt); break;
        }
    }

    void UpdateWaiting()
    {
        if (gameStateManager.State != GamePlayState.WaitingToStart)
        {
            phase = Phase.Done;
            return;
        }
        if (!gameStateManager.IsInitialized || StageLoadTransition.IsBusy) return;
        if (!gameStateManager.CanBeginWithGrip)
        {
            gameStateManager.EnsureGripBeforeCountdown();
            return;
        }
        phase = Phase.Counting;
        time = 0f;
        shownStep = -1;
        SetVisible(true);
    }

    void UpdateCounting(float dt)
    {
        if (gameStateManager.State != GamePlayState.WaitingToStart)
        {
            EnterGo();
            return;
        }
        if (!gameStateManager.CanBeginWithGrip)
        {
            // カウント中に接続が切れたり調整が始まったりした場合は、音も止める。
            if (sfxSource != null) sfxSource.Stop();
            phase = Phase.Waiting;
            SetVisible(false);
            return;
        }
        time += dt;
        int step = Mathf.FloorToInt(time / stepSeconds);
        if (step >= countFrom)
        {
            gameStateManager.BeginAfterCountdown();
            if (gameStateManager.State == GamePlayState.Playing) EnterGo();
            return;
        }
        if (step != shownStep)
        {
            shownStep = step;
            label.text = (countFrom - step).ToString();
            PlayCountSound(countFrom - step);
        }
        Animate(time - step * stepSeconds, stepSeconds);
    }

    // 「スタート！」を表示し、後半でフェードアウトする。
    void UpdateGo(float dt)
    {
        time += dt;
        if (time >= goSeconds || gameStateManager.State == GamePlayState.GameOver)
        {
            SetVisible(false);
            phase = Phase.Done;
            return;
        }
        Animate(time, goSeconds);
        group.alpha = 1f - Mathf.Clamp01((time - goSeconds * 0.5f) / (goSeconds * 0.5f));
    }

    void OnDestroy()
    {
        if (countdownRoot != null) Destroy(countdownRoot);
    }

    void EnterGo()
    {
        phase = Phase.Go;
        time = 0f;
        label.text = goText;
        backdropRect.sizeDelta = new Vector2(820f, 220f);
        group.alpha = 1f;
        Play(startClip, startVolume);
    }

    // 数字が変わるタイミングでだけ音を鳴らし、表示と同期させる。
    void PlayCountSound(int number)
    {
        AudioClip clip = number == 3 ? count3Clip : number == 2 ? count2Clip : number == 1 ? count1Clip : null;
        Play(clip, countVolume);
    }

    void Play(AudioClip clip, float volume)
    {
        if (clip != null && sfxSource != null) sfxSource.PlayOneShot(clip, Mathf.Clamp01(volume));
    }

    void BuildAudio(GameObject host)
    {
        sfxSource = host.AddComponent<AudioSource>();
        sfxSource.playOnAwake = false;
        sfxSource.loop = false;
        sfxSource.spatialBlend = 0f;
        AudioMixer mixer = Resources.Load<AudioMixer>("CupCaperAudioMixer");
        AudioMixerGroup[] groups = mixer != null ? mixer.FindMatchingGroups("SFX") : null;
        if (groups != null && groups.Length > 0) sfxSource.outputAudioMixerGroup = groups[0];
    }

    void Animate(float t, float duration)
    {
        float k = Mathf.Clamp01(t / Mathf.Min(0.25f, duration));
        float scale = Mathf.Lerp(1.35f, 1f, 1f - (1f - k) * (1f - k));
        labelRect.localScale = new Vector3(scale, scale, 1f);
    }

    void SetVisible(bool visible)
    {
        if (canvas != null) canvas.enabled = visible;
        if (group != null) group.alpha = visible ? 1f : 0f;
    }

    void BuildView()
    {
        var root = new GameObject("StartCountdownCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
        countdownRoot = root;
        BuildAudio(root);
        canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.overrideSorting = true;
        canvas.sortingOrder = sortingOrder;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        group = root.GetComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;

        var disc = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
        disc.transform.SetParent(root.transform, false);
        var discRect = backdropRect = (RectTransform)disc.transform;
        discRect.anchorMin = discRect.anchorMax = discRect.pivot = new Vector2(0.5f, 0.5f);
        discRect.sizeDelta = new Vector2(420f, 220f);
        var discImage = disc.GetComponent<Image>();
        discImage.color = new Color(8f / 255f, 12f / 255f, 16f / 255f, backdropOpacity);
        discImage.raycastTarget = false;

        var text = new GameObject("Count", typeof(RectTransform), typeof(TextMeshProUGUI));
        text.transform.SetParent(root.transform, false);
        labelRect = (RectTransform)text.transform;
        labelRect.anchorMin = labelRect.anchorMax = labelRect.pivot = new Vector2(0.5f, 0.5f);
        labelRect.sizeDelta = new Vector2(900f, 220f);
        label = text.GetComponent<TextMeshProUGUI>();
        if (font != null) label.font = font;
        label.fontSize = 140f;
        label.alignment = TextAlignmentOptions.Center;
        label.enableWordWrapping = false;
        label.color = Color.white;
        label.raycastTarget = false;
        label.text = "";
    }
}
