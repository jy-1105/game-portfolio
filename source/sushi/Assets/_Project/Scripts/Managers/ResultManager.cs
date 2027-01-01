using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.Video;
using TMPro;

/// <summary>
/// 配膳成績をスロットのように一項目ずつ止め、最後にスコアとランクを表示する。
/// 数値はプレイ終了時に確定した PlayResult から取得する。ハイライトは成績の表示と並行して繰り返し再生する。
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class ResultManager : MonoBehaviour, IPageNavigator
{
    private const float SpinTick = 0.05f;

    [Header("ランク")]
    [Tooltip("基準点の高い順に並べなくてよい")]
    [SerializeField] private RankData[] ranks;
    [SerializeField] private Image rankImage;
    [FormerlySerializedAs("rankStaticImage")]
    [SerializeField] private Image rankBackgroundImage;
    [SerializeField] private VideoPlayer rankVideoPlayer;

    [Header("スコア・統計")]
    [SerializeField] private TMP_Text scoreText;
    [SerializeField] private TMP_Text servedCountText;
    [SerializeField] private TMP_Text wrongCountText;
    [SerializeField] private TMP_Text missedCountText;
    [SerializeField] private TMP_Text totalAngryTimeText;
    [SerializeField] private TMP_Text avgServiceTimeText;

    [Header("リプレイ")]
    [SerializeField] private RawImage replayImage;
    [Tooltip("再生中のハイライトの番号と種類を表示する")]
    [SerializeField] private TMP_Text replayLabel;
    [Tooltip("見出しの背景。見出しがないときは隠す")]
    [SerializeField] private GameObject replayLabelPanel;

    [Header("ページ")]
    [Tooltip("0: リザルト　1: タイトルに戻るか確認")]
    [SerializeField] private List<Sprite> resultImages;
    [SerializeField] private Image resultDisplayImage;
    [SerializeField] private string titleSceneName = "TitleScene";

    [Header("演出の間（秒）")]
    [Tooltip("全部の数字が回っている状態を見せる時間")]
    [SerializeField] private float spinDuration = 2f;
    [Tooltip("統計を1つずつ止めていく間隔")]
    [SerializeField] private float statInterval = 0.4f;
    [Tooltip("最後の集計項目が止まってから、スコアの数字が止まるまでの秒数")]
    [SerializeField] private float scoreRevealDelay = 1f;
    [SerializeField] private float completeDelay = 0.5f;

    [Header("効果音")]
    [SerializeField] private AudioClip drumRollSound;
    [SerializeField] private AudioClip popSound;
    [SerializeField] private AudioClip scoreFinishSound;
    [Tooltip("ランクに専用の効果音がないときに鳴らす")]
    [SerializeField] private AudioClip rankAppearSound;
    [SerializeField] private AudioClip resultCompleteSound;

    private readonly List<TMP_Text> spinningTexts = new List<TMP_Text>();
    private AudioSource audioSource;
    private PlayResult result;
    private int pageIndex;
    private TitleManager quitOwner;
    private bool isReturning;

    private void Awake()
    {
        audioSource = GetComponent<AudioSource>();

        // 既存シーンでは「終了」だけが TitleManager 宛て。同じ画像を使う相手を一度だけ探す。
        if (resultDisplayImage == null) return;
        foreach (TitleManager title in FindObjectsOfType<TitleManager>())
        {
            if (title.displayImage != resultDisplayImage) continue;
            quitOwner = title;
            quitOwner.UseResultDisplay();
            break;
        }
    }

    private void Start()
    {
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;

        ShowPage(0);

        result = PlayResult.Latest;
        if (result == null)
        {
            Debug.LogError($"[{nameof(ResultManager)}] プレイ結果がありません。メインシーンから遷移してください。", this);
            return;
        }

        StartCoroutine(SpinTexts());
        StartCoroutine(PlayResultSequence());
        StartCoroutine(PlayReplay());
    }

    public void NextPage()
    {
        if (isReturning || (quitOwner != null && !quitOwner.TryBeginPageAction())) return;
        if (resultImages != null && pageIndex + 1 < resultImages.Count) ShowPage(pageIndex + 1);
        else GoToTitle();
    }

    public void PreviousPage()
    {
        if (isReturning || (quitOwner != null && !quitOwner.TryBeginPageAction())) return;
        ShowPage(Mathf.Max(pageIndex - 1, 0));
    }

    private void ShowPage(int index)
    {
        if (resultDisplayImage == null || resultImages == null || index >= resultImages.Count) return;
        pageIndex = index;
        resultDisplayImage.sprite = resultImages[index];
        resultDisplayImage.gameObject.SetActive(true);
    }

    private void GoToTitle()
    {
        isReturning = true;
        StopAllCoroutines();
        ClearResult();
        SceneManager.LoadScene(titleSceneName);
    }

    private void OnDestroy() => ClearResult();

    private void ClearResult()
    {
        if (result == null) return;
        if (replayImage != null) replayImage.texture = null;
        // 別経路でシーンを離れた場合にも、自分の結果だけを解放する。
        if (PlayResult.Latest == result) PlayResult.Clear();
        result = null;
    }

    private IEnumerator PlayResultSequence()
    {
        PlayStats stats = result.Stats;
        RankData rank = RankData.Evaluate(ranks, stats.score);

        // ランク素材が未登録でも得点と統計の表示は最後まで進める。
        if (rankBackgroundImage != null)
        {
            if (rank != null) rankBackgroundImage.sprite = rank.backgroundSprite;
            rankBackgroundImage.gameObject.SetActive(rank != null);
        }
        if (rankImage != null)
        {
            if (rank != null) rankImage.sprite = rank.textSprite;
            rankImage.gameObject.SetActive(false);
        }

        audioSource.clip = drumRollSound;
        audioSource.loop = true;
        audioSource.Play();

        yield return new WaitForSeconds(spinDuration);

        (TMP_Text text, string value)[] statLines =
        {
            (servedCountText, stats.servedCount.ToString()),
            (wrongCountText, stats.wrongCount.ToString()),
            (totalAngryTimeText, stats.totalAngryTime.ToString("F1")),
            (missedCountText, stats.missedCount.ToString()),
            (avgServiceTimeText, stats.AverageServiceTime.ToString("F1")),
        };

        for (int i = 0; i < statLines.Length; i++)
        {
            if (i > 0) yield return new WaitForSeconds(statInterval);
            StopSpin(statLines[i].text, statLines[i].value);
            PlayOneShot(popSound);
        }

        yield return new WaitForSeconds(scoreRevealDelay);
        StopSpin(scoreText, stats.score.ToString());
        audioSource.Stop();

        PlayOneShot(scoreFinishSound);
        if (rank != null) ShowRank(rank);

        yield return new WaitForSeconds(completeDelay);
        PlayOneShot(resultCompleteSound);
    }

    private void ShowRank(RankData rank)
    {
        if (rankBackgroundImage != null) rankBackgroundImage.gameObject.SetActive(false);

        if (rank.video != null && rankVideoPlayer != null)
        {
            rankVideoPlayer.clip = rank.video;
            rankVideoPlayer.isLooping = true;
            rankVideoPlayer.Play();
        }

        if (rankImage != null)
        {
            rankImage.gameObject.SetActive(true);
            StartCoroutine(PopIn(rankImage.transform));
        }
        PlayOneShot(rank.sound != null ? rank.sound : rankAppearSound);
    }

    // 3倍の大きさから縮み、最後に少しだけ弾ませる
    private IEnumerator PopIn(Transform target)
    {
        const float duration = 0.5f;

        for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
        {
            float t = elapsed / duration;
            float scale = t < 0.7f
                ? Mathf.Lerp(3f, 1f, t / 0.7f)
                : 1f + Mathf.Sin((t - 0.7f) * 20f) * 0.1f * (1f - t);

            target.localScale = new Vector3(scale, scale, 1f);
            yield return null;
        }
        target.localScale = Vector3.one;
    }

    private IEnumerator SpinTexts()
    {
        spinningTexts.AddRange(new[] { servedCountText, wrongCountText, missedCountText, totalAngryTimeText, avgServiceTimeText, scoreText });

        var tick = new WaitForSeconds(SpinTick);
        while (spinningTexts.Count > 0)
        {
            // 4桁すべてが動いて見えるように1000〜9999を出す
            foreach (TMP_Text text in spinningTexts) text.text = Random.Range(1000, 10000).ToString();
            yield return tick;
        }
    }

    private void StopSpin(TMP_Text text, string value)
    {
        spinningTexts.Remove(text);
        text.text = value;
    }

    private IEnumerator PlayReplay()
    {
        IReadOnlyList<HighlightClip> clips = result.ReplayClips;
        if (replayImage == null) yield break;

        Vector3 originalScale = replayImage.rectTransform.localScale;
        float nextFrameTime = Time.time;
        // 画像が解放されると1周しても待機が入らないため、表示できた周だけ繰り返す。
        bool hasShownFrame;
        do
        {
            hasShownFrame = false;
            for (int clipIndex = 0; clipIndex < clips.Count; clipIndex++)
            {
                HighlightClip clip = clips[clipIndex];
                if (clip.Frames.Count == 0) continue;

                // 代替リプレイは成功場面ではないので、見出しを付けない。
                ShowReplayLabel(clip.Event.Kind == HighlightKind.None
                    ? string.Empty
                    : $"HIGHLIGHT {clipIndex + 1} / {clips.Count}\n{GetHighlightName(clip.Event.Kind)}");

                for (int i = 0; i < clip.Frames.Count; i++)
                {
                    ShowReplayFrame(clip.Frames[i].Texture, originalScale);
                    hasShownFrame = true;
                    // 録画と同じ間隔の予定時刻で切り替え、描画の端数で再生が遅れていくのを防ぐ。
                    // 読み込みなどで大きく遅れた場合も、溜まった画像を飛ばさず1枚ずつ見せる。
                    nextFrameTime = Mathf.Max(nextFrameTime + result.ReplayFrameInterval, Time.time);
                    do yield return null;
                    while (Time.time < nextFrameTime);
                }
            }
        }
        while (hasShownFrame);

        // 画像のない RawImage は白い板として見えるため、枠ごと隠す。
        replayImage.texture = null;
        replayImage.enabled = false;
        ShowReplayLabel(string.Empty);
    }

    private void ShowReplayFrame(RenderTexture frame, Vector3 originalScale)
    {
        // 録画中に画面比率が変わっても、元の表示枠に各画像を縦横比を保って収める。
        RectTransform panel = replayImage.rectTransform;
        Rect bounds = panel.rect;
        if (bounds.width > 0f && bounds.height > 0f)
        {
            float ratio = (float)frame.width / frame.height * bounds.height / bounds.width;
            panel.localScale = new Vector3(
                originalScale.x * Mathf.Min(1f, ratio),
                originalScale.y * Mathf.Min(1f, 1f / ratio),
                originalScale.z);
        }
        replayImage.texture = frame;
    }

    private void ShowReplayLabel(string label)
    {
        if (replayLabel != null) replayLabel.text = label;
        if (replayLabelPanel != null) replayLabelPanel.SetActive(label.Length > 0);
    }

    private static string GetHighlightName(HighlightKind kind)
    {
        switch (kind)
        {
            case HighlightKind.LastSecond: return "終了間際の配膳成功";
            case HighlightKind.LongThrow: return "ロングスロー成功";
            case HighlightKind.Streak: return "連続配膳成功";
            case HighlightKind.WasabiDefeat: return "わさびで撃退";
            default: return "配膳成功";
        }
    }

    private void PlayOneShot(AudioClip clip)
    {
        if (clip != null) audioSource.PlayOneShot(clip);
    }
}
