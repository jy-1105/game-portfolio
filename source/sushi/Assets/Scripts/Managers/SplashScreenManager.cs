using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

/// <summary>
/// VR カメラの正面にロゴを順に表示し、タイトル画面へ移る。
/// </summary>
public class SplashScreenManager : MonoBehaviour
{
    [System.Serializable]
    public class LogoData
    {
        [Tooltip("ロゴ画像")]
        public Sprite logoSprite;

        [Tooltip("表示時間（秒）")]
        public float displayDuration = 3f;

        [Tooltip("フェードイン時間（秒）")]
        public float fadeInDuration = 0.5f;

        [Tooltip("フェードアウト時間（秒）")]
        public float fadeOutDuration = 0.5f;

        [Tooltip("ロゴ表示時のサウンド")]
        public AudioClip logoSound;
    }

    [Header("ロゴ設定")]
    [Tooltip("表示するロゴのリスト（順番に表示）")]
    public LogoData[] logos;

    [Header("UIの参照")]
    [Tooltip("ロゴを表示するUI Image")]
    public Image logoImage;

    [Tooltip("カメラの背景色")]
    public Color backgroundColor = Color.white;

    [Header("シーン設定")]
    [Tooltip("最後に遷移するシーン名（通常はタイトルシーン）")]
    public string nextSceneName = "TitleScene";

    [Header("スキップ設定")]
    [Tooltip("スキップ可能にする")]
    public bool canSkip = true;

    [Tooltip("スキップ用のキー")]
    public KeyCode skipKey = KeyCode.Space;

    [Header("VR設定")]
    [Tooltip("カメラからの距離（VR用）")]
    public float distanceFromCamera = 3f;

    [Tooltip("Canvasの参照（自動でカメラ前に配置）")]
    public Canvas canvas;

    private AudioSource audioSource;
    private bool isPlaying = true;
    private Camera mainCamera;

    void Awake()
    {
        audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
            audioSource = gameObject.AddComponent<AudioSource>();
    }

    void Start()
    {
        mainCamera = Camera.main;

        // ロゴの背景にスカイボックスが映らないよう、カメラの背景を単色にする。
        if (mainCamera != null)
        {
            mainCamera.clearFlags = CameraClearFlags.SolidColor;
            mainCamera.backgroundColor = backgroundColor;
        }

        SetupCanvasForVR();

        if (logoImage != null)
        {
            Color c = logoImage.color;
            c.a = 0f;
            logoImage.color = c;
            logoImage.gameObject.SetActive(false);
        }

        StartCoroutine(PlayLogoSequence());
    }

    void SetupCanvasForVR()
    {
        if (canvas == null || mainCamera == null) return;

        canvas.renderMode = RenderMode.WorldSpace;

        Vector3 cameraForward = mainCamera.transform.forward;
        Vector3 canvasPosition = mainCamera.transform.position + cameraForward * distanceFromCamera;

        canvas.transform.position = canvasPosition;
        canvas.transform.rotation = Quaternion.LookRotation(cameraForward);

        // ロゴが視界を占めすぎないよう、ワールド空間に合わせて表示サイズを縮める。
        canvas.transform.localScale = Vector3.one * 0.002f;
    }

    void Update()
    {
        if (canSkip && isPlaying && Input.GetKeyDown(skipKey))
        {
            SkipToNextScene();
        }
    }


    IEnumerator PlayLogoSequence()
    {
        if (logos == null || logos.Length == 0)
        {
            Debug.LogWarning("ロゴが設定されていません。次のシーンへ移動します。");
            LoadNextScene();
            yield break;
        }

        foreach (LogoData logo in logos)
        {
            if (logo.logoSprite != null)
            {
                yield return StartCoroutine(ShowLogo(logo));
            }
        }

        LoadNextScene();
    }

    IEnumerator ShowLogo(LogoData logo)
    {
        if (logoImage == null) yield break;

        logoImage.sprite = logo.logoSprite;
        logoImage.gameObject.SetActive(true);

        if (logo.logoSound != null && audioSource != null)
        {
            audioSource.PlayOneShot(logo.logoSound);
        }

        yield return StartCoroutine(FadeImage(logoImage, 0f, 1f, logo.fadeInDuration));

        yield return new WaitForSeconds(logo.displayDuration);

        yield return StartCoroutine(FadeImage(logoImage, 1f, 0f, logo.fadeOutDuration));

        logoImage.gameObject.SetActive(false);
    }

    IEnumerator FadeImage(Image image, float startAlpha, float endAlpha, float duration)
    {
        float elapsed = 0f;
        Color color = image.color;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / duration;
            color.a = Mathf.Lerp(startAlpha, endAlpha, t);
            image.color = color;
            yield return null;
        }

        color.a = endAlpha;
        image.color = color;
    }

    void SkipToNextScene()
    {
        StopAllCoroutines();
        LoadNextScene();
    }

    void LoadNextScene()
    {
        isPlaying = false;
        SceneManager.LoadScene(nextSceneName);
    }
}
