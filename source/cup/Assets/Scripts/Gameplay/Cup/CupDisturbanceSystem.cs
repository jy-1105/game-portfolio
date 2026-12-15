using UnityEngine;

/// <summary>ランダムな方向にカップを傾けて課題を開始し、終了するまでその向きを保つ。</summary>
public class CupDisturbanceSystem : MonoBehaviour
{
    // x は前後、y は左右。
    private static readonly Vector2[] Directions =
    {
        new Vector2(1f, 0f),
        new Vector2(-1f, 0f),
        new Vector2(0f, 1f),
        new Vector2(0f, -1f),
        new Vector2(1f, 1f).normalized,
        new Vector2(1f, -1f).normalized,
        new Vector2(-1f, 1f).normalized,
        new Vector2(-1f, -1f).normalized,
    };

    [Header("参照")]
    public GameStateManager gameStateManager;

    [Header("発生間隔（秒）")]
    [Min(0f)] [SerializeField] private float minInterval = 3f;
    [Min(0f)] [SerializeField] private float maxInterval = 6f;
    [Tooltip("課題が終わってから次の課題までの最短の間隔")]
    [Min(0f)] [SerializeField] private float minGapAfterChallenge = 1.5f;

    [Header("傾き（度）")]
    [Tooltip("チャレンジで画面のカップに加える傾きの下限（度）。")]
    [SerializeField] private float minTiltAngle = 15f;
    [SerializeField] private float maxTiltAngle = 30f;
    [Tooltip("傾きが最大になるまでの時間（秒）")]
    [Min(0.01f)] [SerializeField] private float rampInTime = 0.15f;

    public event System.Action OnDisturbanceStart;
    public event System.Action OnDisturbanceEnd;

    public bool IsActive { get; private set; }
    public Vector2 DisturbanceTilt { get; private set; }

    private Vector2 direction;
    private float magnitude;
    private float activeTime;
    private float waitTime;
    private float nextDelay;
    private bool suppressed;

    /// <summary>自動ドアやカートの演出中は新しい課題を始めない。進行中の課題は判定まで続ける。</summary>
    public void SetSuppressed(bool value) => suppressed = value;

    /// <summary>ステージごとに発生間隔を上書きする（課題中でなければ次の間隔も引き直す）。</summary>
    public void SetIntervals(float min, float max, float gapAfterChallenge)
    {
        minInterval = Mathf.Max(0f, min);
        maxInterval = Mathf.Max(minInterval, max);
        minGapAfterChallenge = Mathf.Max(0f, gapAfterChallenge);
        if (!IsActive) nextDelay = Mathf.Max(minGapAfterChallenge, Random.Range(minInterval, maxInterval));
    }

    private void Start()
    {
        ScheduleNext();
    }

    private void Update()
    {
        switch (gameStateManager.State)
        {
            case GamePlayState.Paused:
                return;
            case GamePlayState.Playing:
                break;
            default:
                EndCurrent();
                return;
        }

        if (IsActive)
        {
            activeTime += Time.deltaTime;
            float t = Mathf.Clamp01(activeTime / rampInTime);
            DisturbanceTilt = direction * (magnitude * t);
        }
        else
        {
            // ステージ演出の間も、次の課題までの待ち時間には含める。
            waitTime += Time.deltaTime;
            if (!suppressed && waitTime >= nextDelay) Begin();
        }
    }

    public void EndCurrent()
    {
        if (!IsActive) return;

        IsActive = false;
        DisturbanceTilt = Vector2.zero;
        OnDisturbanceEnd?.Invoke();
        ScheduleNext();
    }

    public void ForceTrigger()
    {
        if (!IsActive) waitTime = nextDelay;
    }

    private void Begin()
    {
        direction = Directions[Random.Range(0, Directions.Length)];
        magnitude = Random.Range(minTiltAngle, maxTiltAngle);
        activeTime = 0f;
        DisturbanceTilt = Vector2.zero;
        IsActive = true;
        OnDisturbanceStart?.Invoke();
    }

    private void ScheduleNext()
    {
        nextDelay = Mathf.Max(minGapAfterChallenge, Random.Range(minInterval, maxInterval));
        waitTime = 0f;
    }
}
