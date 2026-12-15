using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using System.Collections.Generic;

/// <summary>
/// タイトル画面でチュートリアルと終了確認を切り替え、最後のページからゲームを開始する。
/// </summary>
public class TitleManager : MonoBehaviour, IPageNavigator
{
    [Header("チュートリアル設定")]
    [Tooltip("表示するチュートリアル画像のリスト（順番に表示）")]
    public List<Sprite> tutorialImages;

    [Tooltip("チュートリアル画像を表示するUI Image")]
    public Image displayImage;

    [Header("参照")]
    [Tooltip("操作する寿司（ボタン）への参照")]
    public TutorialSushi tutorialSushi;

    [Header("シーン設定")]
    [Tooltip("遷移先のメインゲームシーン名")]
    public string mainGameSceneName = "mainScene";

    [Header("終了確認")]
    [Tooltip("終了確認用の画像")]
    public Sprite quitConfirmationImage;

    [Header("音声")]
    [Tooltip("タイトル画面のBGM（ループ再生）")]
    public AudioClip titleBGM;
    [Tooltip("ゲーム開始時の効果音")]
    public AudioClip startGameSound;
    [Range(0f, 1f)]
    [Tooltip("BGMの音量")]
    public float bgmVolume = 0.5f;

    private int currentIndex = 0;
    private bool isConfirmingQuit = false;
    private AudioSource audioSource;

    private void Awake()
    {
        audioSource = gameObject.GetComponent<AudioSource>();
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
        }
    }

    void Start()
    {
        UpdateTutorialState();

        if (titleBGM != null && audioSource != null)
        {
            audioSource.clip = titleBGM;
            audioSource.loop = true;
            audioSource.volume = bgmVolume;
            audioSource.Play();
        }
    }

    /// <summary>
    /// 次の説明を表示する。最終ページで進むとゲームを開始する。
    /// </summary>
    public void NextPage()
    {
        if (isConfirmingQuit)
        {
            isConfirmingQuit = false;
        }

        currentIndex++;

        if (currentIndex >= tutorialImages.Count)
        {
            StartGame();
        }
        else
        {
            UpdateTutorialState();
        }
    }

    /// <summary>
    /// 前の説明に戻る。終了確認中はページを切り替えず、確認だけを取り消す。
    /// </summary>
    public void PreviousPage()
    {
        if (isConfirmingQuit)
        {
            isConfirmingQuit = false;
            UpdateTutorialState();
            return;
        }

        currentIndex--;

        if (currentIndex < 0)
        {
            currentIndex = 0;
        }

        UpdateTutorialState();
    }

    private void UpdateTutorialState()
    {
        if (isConfirmingQuit)
        {
            if (displayImage != null && quitConfirmationImage != null)
            {
                displayImage.sprite = quitConfirmationImage;
                displayImage.gameObject.SetActive(true);
            }
            if (tutorialSushi != null) tutorialSushi.UpdateText("本当に終了？");
            return;
        }

        if (displayImage != null && tutorialImages != null && currentIndex >= 0 && currentIndex < tutorialImages.Count)
        {
            displayImage.sprite = tutorialImages[currentIndex];
            displayImage.gameObject.SetActive(true);
        }
        
        if (tutorialSushi != null)
        {
            if (currentIndex < tutorialImages.Count - 1)
            {
                tutorialSushi.UpdateText("次へ");
            }
            else
            {
                tutorialSushi.UpdateText("ゲーム開始");
            }
        }
    }

    private void StartGame()
    {
        if (audioSource != null) audioSource.Stop();

        if (startGameSound != null)
        {
            StartCoroutine(PlaySoundAndLoadScene());
        }
        else
        {
            LoadGameScene();
        }
    }

    private System.Collections.IEnumerator PlaySoundAndLoadScene()
    {
        Vector3 sePosition = Camera.main != null ? Camera.main.transform.position : transform.position;
        AudioSource.PlayClipAtPoint(startGameSound, sePosition);

        // 開始音の長い素材でも、ゲーム開始までの待ち時間は2秒以内に収める。
        float waitTime = Mathf.Min(startGameSound.length, 2.0f);
        yield return new WaitForSeconds(waitTime);

        LoadGameScene();
    }

    private void LoadGameScene()
    {
        SceneManager.LoadScene(mainGameSceneName);
    }

    /// <summary>
    /// 1回目の操作で確認画面を開き、もう一度選ぶとゲームを終了する。
    /// </summary>
    public void ExitGame()
    {
        if (!isConfirmingQuit)
        {
            isConfirmingQuit = true;
            UpdateTutorialState();
        }
        else
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
