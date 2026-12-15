using UnityEngine;
using UnityEngine.Audio;

// 傾きイベントの開始、残り時間の警告、補正成功を音で伝える。
public class CupChallengeSfx : MonoBehaviour
{
    [Header("ゲーム進行")]
    public GameStateManager gameStateManager;
    public CupDisturbanceSystem disturbance;
    public CupCorrectionJudge judge;

    [Header("効果音クリップ")]
    public AudioClip startClip;
    public AudioClip warningClip;
    public AudioClip successClip;

    [Header("音量（SEミキサー適用前）")]
    [Range(0f, 1f)] public float startVolume = 0.8f;
    [Range(0f, 1f)] public float warningVolume = 0.8f;
    [Range(0f, 1f)] public float successVolume = 0.8f;

    [Header("警告音")]
    [Tooltip("警告音を一度鳴らすときの、立て直しの残り時間（秒）。")]
    [Min(0f)] public float warningRemainingSeconds = 2f;

    const string MixerResource = "CupCaperAudioMixer";

    AudioSource source;
    GameStateManager boundState;
    CupDisturbanceSystem boundDisturbance;
    CupCorrectionJudge boundJudge;

    bool challengeOpen;
    bool warned;

    public int StartCount { get; private set; }
    public int WarningCount { get; private set; }
    public int SuccessCount { get; private set; }

    void Awake()
    {
        source = GetComponent<AudioSource>();
        if (source == null) source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
        if (source.outputAudioMixerGroup == null)
        {
            AudioMixer mixer = Resources.Load<AudioMixer>(MixerResource);
            AudioMixerGroup[] groups = mixer != null ? mixer.FindMatchingGroups("SFX") : null;
            if (groups != null && groups.Length > 0) source.outputAudioMixerGroup = groups[0];
        }
    }

    void OnEnable() => Rebind();
    void OnDisable() => Unbind();

    public void Rebind()
    {
        Unbind();
        if (gameStateManager == null) gameStateManager = FindInOwnScene<GameStateManager>();
        if (disturbance == null) disturbance = FindInOwnScene<CupDisturbanceSystem>();
        if (judge == null) judge = FindInOwnScene<CupCorrectionJudge>();

        boundState = gameStateManager;
        boundDisturbance = disturbance;
        boundJudge = judge;
        if (boundDisturbance != null)
        {
            boundDisturbance.OnDisturbanceStart += HandleStart;
            boundDisturbance.OnDisturbanceEnd += CloseChallenge;
        }
        if (boundJudge != null)
        {
            boundJudge.OnCorrectionSuccess += HandleSuccess;
            boundJudge.OnCorrectionFailed += CloseChallenge;
        }
        if (boundState != null) boundState.OnGameOver += HandleGameOver;
    }

    void Unbind()
    {
        if (boundDisturbance != null)
        {
            boundDisturbance.OnDisturbanceStart -= HandleStart;
            boundDisturbance.OnDisturbanceEnd -= CloseChallenge;
        }
        if (boundJudge != null)
        {
            boundJudge.OnCorrectionSuccess -= HandleSuccess;
            boundJudge.OnCorrectionFailed -= CloseChallenge;
        }
        if (boundState != null) boundState.OnGameOver -= HandleGameOver;
        boundState = null;
        boundDisturbance = null;
        boundJudge = null;
        challengeOpen = false;
    }

    bool IsPlaying => boundState == null || boundState.State == GamePlayState.Playing;

    void HandleStart()
    {
        if (!IsPlaying) return;
        challengeOpen = true;
        warned = false;
        StartCount++;
        Play(startClip, startVolume);
    }

    void HandleSuccess()
    {
        if (!challengeOpen) return;
        challengeOpen = false;
        SuccessCount++;
        Play(successClip, successVolume);
    }

    void CloseChallenge() => challengeOpen = false;

    void HandleGameOver(GameOverReason reason)
    {
        challengeOpen = false;
        if (source != null) source.Stop();
    }

    void LateUpdate()
    {
        if (!challengeOpen || warned || !IsPlaying) return;
        if (boundDisturbance == null || !boundDisturbance.IsActive || boundJudge == null)
        {
            challengeOpen = false;
            return;
        }
        if (boundJudge.TimeRemaining > warningRemainingSeconds) return;
        warned = true;
        WarningCount++;
        Play(warningClip, warningVolume);
    }

    void Play(AudioClip clip, float volume)
    {
        if (clip != null && source != null) source.PlayOneShot(clip, Mathf.Clamp01(volume));
    }

    T FindInOwnScene<T>() where T : Component
    {
        foreach (T candidate in FindObjectsOfType<T>(true))
            if (candidate.gameObject.scene == gameObject.scene) return candidate;
        return null;
    }
}
