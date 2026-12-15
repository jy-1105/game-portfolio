using System.Collections;
using UnityEngine;

/// <summary>
/// 残り時間に合わせて通常曲から終盤の曲へフェードで切り替え、時間切れで再生を止める。
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class GameBgm : MonoBehaviour
{
    [SerializeField] private GameTimer gameTimer;
    [SerializeField] private AudioClip mainBgm;
    [SerializeField] private AudioClip hurryUpBgm;
    [Tooltip("急ぎ用BGMに切り替える残り秒数")]
    [SerializeField] private float hurryUpTime = 30f;
    [Tooltip("切り替えにかける秒数（フェードアウトとフェードインの合計）")]
    [SerializeField] private float switchTime = 2f;
    [Range(0f, 1f)] [SerializeField] private float volume = 0.5f;

    private AudioSource source;
    private bool isHurryUp;
    private Coroutine switchRoutine;

    private void Awake()
    {
        source = GetComponent<AudioSource>();
        source.loop = true;
        source.volume = volume;
    }

    private void OnEnable() => gameTimer.PlayEnded += Stop;
    private void OnDisable() => gameTimer.PlayEnded -= Stop;

    private void Start()
    {
        Play(mainBgm);
    }

    private void Update()
    {
        if (isHurryUp || !gameTimer.IsPlaying || gameTimer.RemainingTime > hurryUpTime) return;

        isHurryUp = true;
        switchRoutine = StartCoroutine(SwitchTo(hurryUpBgm));
    }

    private void Stop()
    {
        if (switchRoutine != null) StopCoroutine(switchRoutine);
        source.Stop();
    }

    private void Play(AudioClip clip)
    {
        source.clip = clip;
        source.Play();
    }

    private IEnumerator SwitchTo(AudioClip clip)
    {
        float half = switchTime / 2f;
        yield return Fade(volume, 0f, half);
        Play(clip);
        yield return Fade(0f, volume, half);
    }

    private IEnumerator Fade(float from, float to, float duration)
    {
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            source.volume = Mathf.Lerp(from, to, t / duration);
            yield return null;
        }
        source.volume = to;
    }
}
