using UnityEngine;

// ゲームの状態に合わせて曲を切り替える。停止中もフェードが進むよう、実時間で音量を調整する。
[RequireComponent(typeof(AudioSource))]
public class BackgroundMusicController : MonoBehaviour
{
    public GameStateManager gameStateManager;

    [Header("プレイ中のBGM")]
    public AudioClip music;
    [Range(0f, 1f)] public float volume = 0.5f;
    [Tooltip("プレイ開始時のフェードイン時間（実時間・秒）。")]
    [Min(0f)] public float fadeInTime = 1f;
    [Tooltip("ゲームオーバーまたはクリア時のフェードアウト時間（実時間・秒）。")]
    [Min(0f)] public float fadeOutTime = 0.6f;

    [Header("クリア時のBGM")]
    [Tooltip("リザルト画面でループする曲。未設定なら無音。")]
    public AudioClip clearMusic;
    [Range(0f, 1f)] public float clearVolume = 0.5f;
    [Tooltip("プレイ中のBGMが消えてから、クリア曲が立ち上がるまでの時間（実時間・秒）。")]
    [Min(0f)] public float clearFadeInTime = 0.5f;

    [Header("ゲームオーバー")]
    [Tooltip("ゲームオーバー画面で一度だけ鳴らす曲。")]
    public AudioClip gameOverIntroMusic;
    [Range(0f, 1f)] public float gameOverVolume = 0.5f;

    enum GameOverMusic { None, Intro, Stopped }

    AudioSource source;
    float fade; // クリップ音量に掛ける係数（0〜1）。
    bool paused;
    GameOverMusic gameOverMusic = GameOverMusic.None;

    public string GameOverPhase => gameOverMusic.ToString();
    public AudioSource Source => source;

    /// <summary>ジングルを一度だけ再生し、画面を閉じるまで通常の曲切り替えを止める。</summary>
    public void PlayGameOverIntro()
    {
        if (gameOverMusic != GameOverMusic.None) return;
        gameOverMusic = GameOverMusic.Intro;
        StartGameOverClip(gameOverIntroMusic);
    }

    public void StopGameOverMusic()
    {
        gameOverMusic = GameOverMusic.Stopped;
        if (source == null) return;
        source.Stop();
        source.clip = null;
    }

    void StartGameOverClip(AudioClip clip)
    {
        if (source == null) return;
        paused = false;
        source.Stop();
        source.clip = clip;
        source.loop = false;
        source.time = 0f;
        fade = 1f;
        source.volume = gameOverVolume;
        if (clip != null) source.Play();
    }

    void Awake()
    {
        source = GetComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = true;
        source.spatialBlend = 0f;
        source.clip = music;
        source.volume = 0f;
        if (source.isPlaying) source.Stop();

        // 初めて鳴らす瞬間に曲を展開すると画面が一瞬止まるため、ステージの読み込み中に準備しておく。
        if (music != null) music.LoadAudioData();
        if (clearMusic != null) clearMusic.LoadAudioData();
    }

    void Update()
    {
        if (gameOverMusic != GameOverMusic.None) return;

        GamePlayState state = gameStateManager != null ? gameStateManager.State : GamePlayState.Playing;
        float dt = Time.unscaledDeltaTime;

        if (state == GamePlayState.Paused)
        {
            if (source.isPlaying)
            {
                source.Pause();
                paused = true;
            }
            return;
        }

        if (paused)
        {
            paused = false;
            if (state == GamePlayState.Playing)
            {
                source.UnPause();
            }
            else
            {
                source.Stop();
                fade = 0f;
            }
        }

        AudioClip wanted = state == GamePlayState.Playing ? music
                         : state == GamePlayState.Clear ? clearMusic
                         : null;

        if (source.isPlaying && source.clip != wanted)
        {
            // 同じ音源を使うため、無音になってから次の曲に切り替える。
            fade = fadeOutTime > 0f ? Mathf.MoveTowards(fade, 0f, dt / fadeOutTime) : 0f;
            if (fade <= 0f) source.Stop();
        }
        else if (!source.isPlaying && wanted != null)
        {
            source.clip = wanted;
            fade = FadeInTime(wanted) > 0f ? 0f : 1f;
            source.Play();
        }
        else if (source.isPlaying)
        {
            float time = FadeInTime(source.clip);
            fade = time > 0f ? Mathf.MoveTowards(fade, 1f, dt / time) : 1f;
        }

        source.volume = ClipVolume(source.clip) * fade;
    }

    float FadeInTime(AudioClip clip) => clip != null && clip == clearMusic ? clearFadeInTime : fadeInTime;

    float ClipVolume(AudioClip clip) => clip != null && clip == clearMusic ? clearVolume : volume;
}
