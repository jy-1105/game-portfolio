using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using TMPro;

/// <summary>
/// 制限時間が切れたら注文の受付を止め、スコアと録画画像をリザルトシーンに引き継ぐ。
/// </summary>
public class GameTimer : MonoBehaviour
{
    public static GameTimer Instance { get; private set; }

    [Header("時間")]
    [SerializeField] private float timeLimit = 120f;
    [SerializeField] private TextMeshProUGUI timerText;

    [Header("終了処理")]
    [SerializeField] private ScoreManager scoreManager;
    [SerializeField] private ReplayRecorder replayRecorder;
    [SerializeField] private AudioClip timeUpSound;
    [Tooltip("時間切れからリザルトへ移るまでの秒数")]
    [SerializeField] private float resultTransitionDelay = 1.5f;
    [SerializeField] private string resultSceneName = "resultScene";

    public bool IsPlaying { get; private set; }
    public float RemainingTime { get; private set; }

    /// <summary>結果演出への待機に入る前に、プレイ終了を通知する。</summary>
    public event Action PlayEnded;

    private int shownSeconds = -1;

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError($"[{nameof(GameTimer)}] シーンに2つ以上置かれています。「{name}」は使いません。", this);
            enabled = false;
            return;
        }

        Instance = this;
        RemainingTime = timeLimit;
        IsPlaying = true;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (!IsPlaying) return;

        RemainingTime = Mathf.Max(RemainingTime - Time.deltaTime, 0f);
        UpdateTimerText();

        if (RemainingTime <= 0f) StartCoroutine(EndPlay());
    }

    private IEnumerator EndPlay()
    {
        IsPlaying = false;
        PlayEnded?.Invoke();

        PlayResult.Publish(scoreManager.FinishPlay(), replayRecorder.StopAndTakeFrames());
        GameFx.PlaySound(timeUpSound, transform.position);

        yield return new WaitForSeconds(resultTransitionDelay);
        SceneManager.LoadScene(resultSceneName);
    }

    private void UpdateTimerText()
    {
        int seconds = Mathf.CeilToInt(RemainingTime);
        if (seconds == shownSeconds) return;

        shownSeconds = seconds;
        timerText.text = $"{seconds / 60:00}:{seconds % 60:00}";
    }
}
