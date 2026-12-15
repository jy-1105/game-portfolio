using System.Collections;
using UnityEngine;
using TMPro;

/// <summary>
/// 得点が変わると、ScoreManager からの通知に合わせて表示・効果音・エフェクトを切り替える。
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class ScoreView : MonoBehaviour
{
    [SerializeField] private ScoreManager scoreManager;

    [Header("表示")]
    [SerializeField] private TMP_Text scoreText;

    [Header("文字色")]
    [SerializeField] private Color defaultColor = Color.white;
    [SerializeField] private Color positiveColor = Color.green;
    [SerializeField] private Color negativeColor = Color.red;
    [Tooltip("色が元に戻るまでの秒数")]
    [SerializeField] private float colorResetTime = 0.5f;

    [Header("演出")]
    [SerializeField] private GameObject positiveEffect;
    [SerializeField] private GameObject negativeEffect;
    [SerializeField] private AudioClip scoreSound;
    [SerializeField] private AudioClip highScoreSound;
    [SerializeField] private AudioClip negativeSound;

    private AudioSource audioSource;
    private Coroutine flashRoutine;

    private void Awake()
    {
        audioSource = GetComponent<AudioSource>();
    }

    private void OnEnable() => scoreManager.ScoreChanged += OnScoreChanged;
    private void OnDisable() => scoreManager.ScoreChanged -= OnScoreChanged;

    private void Start()
    {
        scoreText.color = defaultColor;
        Refresh();
    }

    private void OnScoreChanged(int delta, bool brokeRecord)
    {
        Refresh();

        bool isGain = delta > 0;
        SpawnEffect(isGain ? positiveEffect : negativeEffect);

        AudioClip clip = negativeSound;
        if (isGain) clip = brokeRecord && highScoreSound != null ? highScoreSound : scoreSound;
        PlaySound(clip);

        if (flashRoutine != null) StopCoroutine(flashRoutine);
        flashRoutine = StartCoroutine(Flash(isGain ? positiveColor : negativeColor));
    }

    private void Refresh()
    {
        scoreText.text = $"スコア: {scoreManager.Score}";
    }

    private IEnumerator Flash(Color color)
    {
        scoreText.color = color;
        yield return new WaitForSeconds(colorResetTime);
        scoreText.color = defaultColor;
    }

    private void SpawnEffect(GameObject prefab)
    {
        if (prefab == null) return;
        Transform anchor = scoreText.transform;
        Instantiate(prefab, anchor.position, Quaternion.identity, anchor.parent);
    }

    private void PlaySound(AudioClip clip)
    {
        if (clip != null) audioSource.PlayOneShot(clip);
    }
}
