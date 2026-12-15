using System;
using UnityEngine;

/// <summary>ゲームが加えた傾きとプレイヤーの傾きを合成し、水の減少と課題の成否を判定する。</summary>
public class CupCorrectionJudge : MonoBehaviour
{
    [Header("参照")]
    [SerializeField] private CupDisturbanceSystem disturbance;
    [SerializeField] private ImuCalibration calibration;
    [SerializeField] private WaterSystem waterSystem;
    [SerializeField] private GameStateManager gameStateManager;
    [Tooltip("判定に使う時間・角度・失敗時の減水量")]
    [SerializeField] private GameBalance balance;
    [Tooltip("ステージの傾きを加える ICupExternalTilt コンポーネント（任意）")]
    [SerializeField] private MonoBehaviour externalTiltSource;

    [Header("判定")]
    [Tooltip("プレイヤーの傾きにかける倍率")]
    [SerializeField] private float correctionPower = 1f;
    [Tooltip("課題を即座に失敗と判定する傾きの下限（度）")]
    [SerializeField] private float catastrophicTiltThreshold = 70f;
    [Tooltip("方向転換後、課題の成否判定を待つ時間（秒）")]
    [SerializeField] private float turnGraceDuration = 0.5f;
    [Tooltip("失敗したときのカップの揺れ（度）")]
    [SerializeField] private float failShakeAmount = 8.4f;
    [Tooltip("こぼれる角度に達してから、水平を保った時間をリセットするまでの猶予（秒）")]
    [Min(0f)] [SerializeField] private float holdBreakGrace = 0.4f;
    [Tooltip("チャレンジ中に方向転換した後、こぼれる量を減らす時間（秒）。0なら減らさない。")]
    [Min(0f)] [SerializeField] private float turnSpillReliefSeconds = 1.2f;
    [Tooltip("方向転換直後のチャレンジ中に、こぼれる量に掛ける倍率（1で通常どおり）。")]
    [Range(0f, 1f)] [SerializeField] private float turnSpillReliefScale = 0.3f;

    public CupDisturbanceSystem Disturbance => disturbance;
    public GameBalance Balance => balance;
    public GamePlayState? CurrentState => gameStateManager != null ? gameStateManager.State : (GamePlayState?)null;

    public event Action OnCorrectionSuccess;
    public event Action OnCorrectionFailed;

    /// <summary>合成したカップの傾き（度）。x は前後、y は左右。</summary>
    public Vector2 CurrentCupTilt { get; private set; }

    /// <summary>課題とステージが加えた傾き（度）。プレイヤーの入力は含まない。</summary>
    public Vector2 GameTilt { get; private set; }
    public float TimeRemaining { get; private set; }

    /// <summary>このプレイで成功した課題の数。結果画面のランクボーナスに使う。</summary>
    public int SuccessCount { get; private set; }
    public int FailCount { get; private set; }

    private float correctionTime;
    private float stableTime;
    private float overTime;
    private float turnGraceRemaining;
    private float turnSpillReliefRemaining;

    /// <summary>成功に必要な時間のうち、水平を保てた割合（0〜1）。</summary>
    public float HoldProgress => balance != null && balance.successHoldTime > 0f
        ? Mathf.Clamp01(stableTime / balance.successHoldTime)
        : 0f;

    [Obsolete("HoldProgress を使用してください。")]
    public float RimShimmerHold01 => HoldProgress;

    public void Configure(CupDisturbanceSystem disturbance, WaterSystem waterSystem,
        ImuCalibration calibration, GameStateManager gameStateManager, GameBalance balance)
    {
        this.disturbance = disturbance;
        this.waterSystem = waterSystem;
        this.calibration = calibration;
        this.gameStateManager = gameStateManager;
        this.balance = balance;
    }

    public void SetExternalTiltSource(MonoBehaviour source) => externalTiltSource = source;

    // 参照は生成後に設定されるため、Start で購読する。
    private void Start()
    {
        disturbance.OnDisturbanceStart += ResetTimers;
        waterSystem.OnPlayerTurn += StartTurnGrace;
    }

    private void OnDestroy()
    {
        disturbance.OnDisturbanceStart -= ResetTimers;
        waterSystem.OnPlayerTurn -= StartTurnGrace;
    }

    private void Update()
    {
        GamePlayState state = gameStateManager.State;
        if (state == GamePlayState.Paused)
        {
            return;
        }

        turnGraceRemaining = Mathf.Max(turnGraceRemaining - Time.deltaTime, 0f);
        turnSpillReliefRemaining = Mathf.Max(turnSpillReliefRemaining - Time.deltaTime, 0f);
        ICupExternalTilt external = externalTiltSource as ICupExternalTilt;
        Vector2 externalTilt = external != null ? external.ExternalTilt : Vector2.zero;
        bool externalActive = external != null && external.ExternalTiltActive;

        GameTilt = disturbance.DisturbanceTilt + externalTilt;
        CurrentCupTilt = GameTilt + calibration.CalibratedTilt * correctionPower;

        if (state != GamePlayState.Playing)
        {
            TimeRemaining = balance.correctionTimeLimit;
            return;
        }

        float tilt = CurrentCupTilt.magnitude;
        bool eventTilt = disturbance.IsActive || externalActive;
        float spillThreshold = balance.strongTiltThreshold;
        if (!eventTilt)
        {
            // 通常時は専用の流出角度を使う。0以下に設定すると、通常時の傾きでは水が減らない。
            spillThreshold = balance.freeTiltSpillThreshold > 0f
                ? balance.freeTiltSpillThreshold
                : float.PositiveInfinity;
        }

        if (tilt >= spillThreshold)
        {
            // チャレンジ中に曲がった直後は、持ち直すまでの間こぼれる量を減らす。
            float drainScale = disturbance.IsActive && turnSpillReliefRemaining > 0f ? turnSpillReliefScale : 1f;
            waterSystem.DrainContinuous(balance.strongTiltDrainPerSecond * drainScale * Time.deltaTime);
            // 水切れ時は同じフレームで課題の判定を進めない。
            if (gameStateManager.State != GamePlayState.Playing)
            {
                return;
            }
        }

        if (!disturbance.IsActive)
        {
            TimeRemaining = balance.correctionTimeLimit;
            return;
        }

        // 曲がった直後は持ち直す時間を残す。猶予中も、流出角度を超えた分の水は減る。
        if (turnGraceRemaining > 0f)
        {
            return;
        }

        Evaluate(tilt);
    }

    private void Evaluate(float tilt)
    {
        correctionTime += Time.deltaTime;
        TimeRemaining = Mathf.Max(balance.correctionTimeLimit - correctionTime, 0f);

        if (tilt >= catastrophicTiltThreshold)
        {
            Fail();
            return;
        }

        if (tilt < balance.strongTiltThreshold)
        {
            overTime = 0f;
            stableTime += Time.deltaTime;
        }
        else
        {
            // 一瞬の手ぶれでは、それまで水平を保てた時間を失わない。傾きが続いた場合だけ数え直す。
            overTime += Time.deltaTime;
            if (overTime > holdBreakGrace)
            {
                stableTime = 0f;
            }
        }
        if (stableTime >= balance.successHoldTime)
        {
            Succeed();
            return;
        }

        if (correctionTime >= balance.correctionTimeLimit)
        {
            Fail();
        }
    }

    private void ResetTimers()
    {
        correctionTime = 0f;
        stableTime = 0f;
        overTime = 0f;
    }

    private void StartTurnGrace()
    {
        turnGraceRemaining = turnGraceDuration;
        turnSpillReliefRemaining = turnSpillReliefSeconds;
    }

    private void Succeed()
    {
        SuccessCount++;
        OnCorrectionSuccess?.Invoke();
        disturbance.EndCurrent();
    }

    private void Fail()
    {
        FailCount++;
        waterSystem.Decrease(balance.failPenalty, failShakeAmount);
        OnCorrectionFailed?.Invoke();
        disturbance.EndCurrent();
    }
}
