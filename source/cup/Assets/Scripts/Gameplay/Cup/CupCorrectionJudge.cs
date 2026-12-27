using System;
using UnityEngine;
using Kobosanai.Keyboard;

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

    [Header("左右キーで水平を保つ操作（任意）")]
    [Tooltip("キーボードのチャレンジを、左右キーを押し替えて水平を保つ操作にする。チュートリアル・家・病院で同じアセットを使う。未設定なら長押しの操作。")]
    [SerializeField] private SteerBalanceSettings steerSettings;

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
    private float challengeTime;

    // 練習ステージが課題を指定しないときだけ、固定方向の元の判定（assist）を使う。
    private readonly KeyboardBalanceAssist assist = new KeyboardBalanceAssist();
    private readonly BalanceChallenge main = new BalanceChallenge();
    private readonly SteerBalance steer = new SteerBalance();
    private LeanDeck leans;
    private Vector2 nextLean;
    private bool frozenByFocus;
    private ChallengeDeck deck;
    private ChallengePlan? nextPlan;
    private MockImuInputProvider keyboardInput;
    private bool wasPaused, pausedKeysChanged;
    private CupArrowKeys pausedKeys;

    /// <summary>方向キーの模擬入力が、実際の入力元として選ばれているか。</summary>
    public bool UsesKeyboard => keyboardInput != null;

    /// <summary>方向キーで立て直すチャレンジが進行中か。</summary>
    public bool KeyboardBalanceActive => UsesKeyboard && (main.Active || assist.IsActive || steer.Active);

    /// <summary>左右キーで水平を保つ操作の設定。使わないステージでは null。</summary>
    public SteerBalanceSettings SteerSettings => steerSettings;
    /// <summary>左右キーで水平を保つチャレンジが進行中か。</summary>
    public bool SteerActive => UsesKeyboard && steer.Active;
    /// <summary>前後（↑ ↓）のチャレンジか。false なら左右（← →）。</summary>
    public bool SteerVertical => SteerActive && steer.Vertical;
    public bool SteerInRange => SteerActive && steer.InRange;
    /// <summary>傾きが付き終わり、左右キーで動かせる段階か。</summary>
    public bool SteerReady => SteerActive && steer.Ready;
    /// <summary>いまカップを動かしている矢印キー。</summary>
    public CupArrowKeys SteerKey => SteerActive ? steer.Acting : CupArrowKeys.None;
    /// <summary>最初の練習だけで使う。true の間は制限時間を進めない。</summary>
    public bool TimeLimitSuspended { get; set; }
    public CupArrowKeys KeyboardRequiredKey => main.Active ? main.Required : assist.RequiredKey;
    public CupArrowKeys KeyboardNextKey => main.Next;
    public CupArrowKeys KeyboardPressed => main.Active ? main.Pressed : CupArrowKeys.None;
    public int KeyboardStage => main.Active && main.Kind == Pattern.Shift ? main.Stage : 0;
    public bool KeyboardKeyHeld => main.Active ? main.Pressed == main.Required : assist.KeyHeld;

    /// <summary>必要な軸がすべて水平に戻り、保つ段階に入っているか。</summary>
    public bool KeyboardLeveled => main.Active ? main.Leveled : assist.IsActive && assist.Correction >= 1f;

    /// <summary>現在の段階で、正しい組み合わせを一度でも押したか。</summary>
    public bool KeyboardMatched => main.Active && main.Matched;

    /// <summary>離すのを待っているため、まだ操作に使われていないキー。</summary>
    public CupArrowKeys KeyboardBlockedKeys =>
        KeyboardWaitingForRelease ? MockImuInputProvider.PressedKeys : CupArrowKeys.None;

    /// <summary>前から押したままのキーがあり、一度離すのを待っているか。</summary>
    public bool KeyboardWaitingForRelease => KeyboardBalanceActive && keyboardInput.WaitingForRelease;

    /// <summary>傾きによって、この更新で水が減っているか。</summary>
    public bool IsSpilling { get; private set; }

    /// <summary>流出の判定に使った傾きの大きさ（度）。</summary>
    public float SpillTilt { get; private set; }

    /// <summary>成功に必要な時間のうち、水平を保てた割合（0〜1）。</summary>
    public float HoldProgress
    {
        get
        {
            if (balance == null) return 0f;
            if (main.Active) return main.Progress;
            if (steer.Active) return steer.Progress;
            if (UsesKeyboard) return assist.HoldProgress(balance.keyboard);
            return balance.successHoldTime > 0f ? Mathf.Clamp01(stableTime / balance.successHoldTime) : 0f;
        }
    }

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

    /// <summary>次の1回だけ、キーボードの課題を指定する。本編の出題順は進めない。null で取り消す。</summary>
    public void SetNextKeyboardChallenge(ChallengePlan? plan) => nextPlan = plan;

    /// <summary>次の1回だけ、傾く向きを指定する。x は奥が 1・手前が -1、y は左が 1・右が -1。ゼロで取り消す。</summary>
    public void SetNextSteerLean(Vector2 lean) => nextLean = lean;

    public void SetSteerSettings(SteerBalanceSettings settings) => steerSettings = settings;

    public void SetExternalTiltSource(MonoBehaviour source) => externalTiltSource = source;

    // 参照は生成後に設定されるため、Start で購読する。
    private void Start()
    {
        disturbance.OnDisturbanceStart += HandleChallengeStart;
        disturbance.OnDisturbanceEnd += StopKeyboardBalance;
        waterSystem.OnPlayerTurn += StartTurnGrace;
#if UNITY_EDITOR
        PrepareComparison();
#endif
        UpdateInputMode();
    }

    private void OnDestroy()
    {
        disturbance.OnDisturbanceStart -= HandleChallengeStart;
        disturbance.OnDisturbanceEnd -= StopKeyboardBalance;
        waterSystem.OnPlayerTurn -= StartTurnGrace;
        if (frozenByFocus) Time.timeScale = 1f;
    }

    // 別のウィンドウに移っている間は、チャレンジも歩行も止める。戻ったら新しい入力から使う。
    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
        {
            if (!SteerActive || gameStateManager.State != GamePlayState.Playing || Time.timeScale <= 0f) return;
            frozenByFocus = true;
            Time.timeScale = 0f;
        }
        else if (frozenByFocus)
        {
            frozenByFocus = false;
            if (gameStateManager.State != GamePlayState.Paused) Time.timeScale = 1f;
            if (SteerActive) steer.IgnoreHeldKeys(MockImuInputProvider.PressedKeys);
        }
    }

    private void Update()
    {
        GamePlayState state = gameStateManager.State;
        if (state == GamePlayState.Paused)
        {
            WatchKeysWhilePaused();
            return;
        }
        UpdateInputMode();
        IgnoreKeysPressedWhilePaused();

        turnGraceRemaining = Mathf.Max(turnGraceRemaining - Time.deltaTime, 0f);
        turnSpillReliefRemaining = Mathf.Max(turnSpillReliefRemaining - Time.deltaTime, 0f);
        ICupExternalTilt external = externalTiltSource as ICupExternalTilt;
        Vector2 externalTilt = external != null ? external.ExternalTilt : Vector2.zero;
        bool externalActive = external != null && external.ExternalTiltActive;

        GameTilt = disturbance.DisturbanceTilt + externalTilt;
        // 病院のカートなど、チャレンジとは別にステージが加えた傾きは打ち消さない。
        Vector2 stageTilt = external is ICupChallengeTilt ? Vector2.zero : externalTilt;
        bool balancing = KeyboardBalanceActive && state == GamePlayState.Playing;
        float levelTime = 0f;
        if (balancing && steer.Active)
        {
            // 傾き終えた後は、チャレンジの角度を足さずに操作で動いた角度だけを使う。
            Vector2 target = disturbance.TargetTilt;
            bool tilted = disturbance.DisturbanceTilt.sqrMagnitude >= target.sqrMagnitude - 0.001f;
            int axis = steer.Vertical ? 0 : 1;
            steer.Tick(MockImuInputProvider.PressedKeys, Time.deltaTime, disturbance.DisturbanceTilt[axis], tilted,
                stageTilt[axis], turnGraceRemaining > 0f);
            CurrentCupTilt = stageTilt + (steer.Vertical ? new Vector2(steer.Angle, 0f) : new Vector2(0f, steer.Angle));
        }
        else if (balancing && main.Active)
        {
            int stage = main.Stage;
            main.Tick(keyboardInput.ActiveKeys, Time.deltaTime, disturbance.DisturbanceTilt.magnitude,
                stageTilt.x, stageTilt.y, balance.strongTiltThreshold, turnGraceRemaining > 0f);
            if (main.Stage != stage)
            {
                disturbance.SetKeyboardDirection(main.TargetPitch, main.TargetRoll);
                GameTilt = disturbance.DisturbanceTilt + stageTilt;
            }
            CurrentCupTilt = new Vector2(main.Pitch, main.Roll);
        }
        else if (balancing)
        {
            levelTime = assist.Tick(keyboardInput.ActiveKeys, Time.deltaTime, balance.keyboard);
            CurrentCupTilt = stageTilt + (GameTilt - stageTilt) * (1f - assist.Correction);
        }
        else
        {
            CurrentCupTilt = GameTilt + calibration.CalibratedTilt * correctionPower;
        }
        IsSpilling = false;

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

        challengeTime += Time.deltaTime;
        // キーボード操作の開始直後は、チャレンジの傾きによる流出だけを待つ。
        SpillTilt = balancing && challengeTime <= balance.keyboard.spillGraceSeconds ? stageTilt.magnitude : tilt;
        if (SpillTilt >= spillThreshold)
        {
            IsSpilling = true;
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

        Evaluate(tilt, balancing, levelTime);
    }

    private void Evaluate(float tilt, bool balancing, float levelTime)
    {
        if (!TimeLimitSuspended) correctionTime += Time.deltaTime;
        TimeRemaining = Mathf.Max(balance.correctionTimeLimit - correctionTime, 0f);

        if (tilt >= catastrophicTiltThreshold)
        {
            Fail();
            return;
        }

        if (balancing && steer.Active)
        {
            if (steer.Complete) Succeed();
            else if (correctionTime >= balance.correctionTimeLimit) Fail();
            return;
        }

        // 本編の途中段階では通知せず、制限時間も最初から数え続ける。
        if (balancing && main.Active)
        {
            if (main.Complete) Succeed();
            else if (correctionTime >= balance.correctionTimeLimit) Fail();
            return;
        }

        if (tilt < balance.strongTiltThreshold)
        {
            overTime = 0f;
            if (balancing) assist.AddHold(levelTime);
            else stableTime += Time.deltaTime;
        }
        else
        {
            // 一瞬の手ぶれでは、それまで水平を保てた時間を失わない。傾きが続いた場合だけ数え直す。
            overTime += Time.deltaTime;
            if (overTime > holdBreakGrace)
            {
                stableTime = 0f;
                assist.ClearHold();
            }
        }
        // キーボード操作では、正しいキーで水平に戻して保っている間だけ成功にする。
        bool held = balancing
            ? levelTime > 0f && tilt < balance.strongTiltThreshold && assist.HoldComplete(balance.keyboard)
            : stableTime >= balance.successHoldTime;
        if (held)
        {
            Succeed();
            return;
        }

        if (correctionTime >= balance.correctionTimeLimit)
        {
            Fail();
        }
    }

    private void HandleChallengeStart()
    {
        correctionTime = 0f;
        stableTime = 0f;
        overTime = 0f;
        challengeTime = 0f;
        UpdateInputMode(true);
        if (UsesKeyboard) StartKeyboardBalance(false);
    }

    // 入力元が実際に切り替わったときだけ、立て直しの途中経過を取り消す。
    private void UpdateInputMode(bool starting = false)
    {
        // 持ち方の調整画面が一時的にカップを受信している間は、キーボード操作のまま扱う。
        if (CupInputMode.Keyboard && CupInputMode.ProbingDevice) return;

        MockImuInputProvider mock = calibration != null ? calibration.MockProvider : null;
        if (mock != null && !mock.isActiveAndEnabled) mock = null;
        if (mock == keyboardInput) return;

        StopKeyboardBalance();
        stableTime = 0f;
        overTime = 0f;
        keyboardInput = mock;
        disturbance.CardinalOnly = UsesKeyboard && externalTiltSource is ICupChallengeTilt;
        if (!starting && UsesKeyboard && disturbance.IsActive)
        {
            disturbance.SnapToCardinal();
            StartKeyboardBalance(true);
        }
    }

    private void StartKeyboardBalance(bool switched)
    {
        if (steerSettings != null)
        {
            // 左右キーの操作では、以前の課題の指定や段階の予告を使わない。
            nextPlan = null;
            // 途中でキーボードに切り替えたときは、すでに傾いている向きを変えない。
            Vector2 lean = switched ? disturbance.TargetTilt.normalized : nextLean;
            nextLean = Vector2.zero;
            if (lean == Vector2.zero)
            {
                if (leans == null) leans = new LeanDeck(Environment.TickCount);
                (int pitch, int roll) = leans.Next();
                lean = new Vector2(pitch, roll);
            }
            disturbance.SetKeyboardDirection(lean.x, lean.y);
            // 時間を計らない最初の練習では、案内を読んで先に押したキーもそのまま使う。
            steer.Begin(steerSettings, TimeLimitSuspended ? CupArrowKeys.None : MockImuInputProvider.PressedKeys, lean.x != 0f);
        }
        else if (!nextPlan.HasValue && externalTiltSource is ICupChallengeTilt practice)
        {
            assist.Begin(practice.ChallengeTarget);
        }
        else
        {
            // 操作切替時は既存の残り時間で続けるため、新たな3段階の課題にはしない。
            ChallengePlan plan = switched
                ? new ChallengePlan(Pattern.Single, KeyboardBalanceAssist.KeyAgainst(disturbance.TargetTilt))
                : DrawChallenge();
            KeyboardBalanceSettings settings = balance.keyboard;
            main.Configure(
                correctSeconds: settings.correctionSeconds,
                holdSeconds: settings.mainHoldSeconds,
                stepSeconds: settings.stepHoldSeconds,
                previewSeconds: settings.previewSeconds,
                releaseGrace: settings.mainInputGraceSeconds,
                returnSeconds: settings.returnSeconds,
                externalGrace: holdBreakGrace);
            main.Begin(plan.Kind, plan.First, plan.Second);
            disturbance.SetKeyboardDirection(main.TargetPitch, main.TargetRoll);
        }
        keyboardInput.RequireRelease();
        keyboardInput.SetBalancing(true);
        calibration.ClearMockTilt();
    }

#if UNITY_EDITOR
    public void OverrideNextKeyboardChallenge(Pattern kind, CupArrowKeys first, CupArrowKeys second = CupArrowKeys.None)
    {
        nextPlan = new ChallengePlan(kind, first, second);
    }

    /// <summary>進行中の本編課題の種類。記録用。</summary>
    public Pattern? KeyboardKind => main.Active ? main.Kind : (Pattern?)null;

    // 難易度比較の間だけ、出題のシードと B 案の出題条件を使う。A 案と通常のプレイでは何も変えない。
    private void PrepareComparison()
    {
        if (!DifficultyComparison.InSession || DifficultyComparison.WaitRandom == null) return;
        HospitalGameBridge hospital = externalTiltSource as HospitalGameBridge;
        bool planB = DifficultyComparison.PlanB;
        deck = new ChallengeDeck(DifficultyComparison.DeckSeed, planB && hospital == null ? 1 : 2);
        if (!planB || hospital == null) return;

        // 扉や台車まで余裕がないときは変化型を後に回し、回せなければ安全な区間まで待つ。
        disturbance.StartGate = () => !UsesKeyboard || nextPlan.HasValue ||
            !DifficultyComparison.ShiftWouldMeetEvent(hospital.stage, hospital.walkSpeed) || deck.TryPostponeShift();
    }
#endif

    private ChallengePlan DrawChallenge()
    {
        if (nextPlan.HasValue)
        {
            ChallengePlan plan = nextPlan.Value;
            nextPlan = null;
            return plan;
        }
        if (deck == null) deck = new ChallengeDeck(Environment.TickCount);
        var runner = gameStateManager.runner;
        bool busy = runner != null && (runner.IsTurning || runner.IsHeld || runner.TurnCooldownRemaining > 0f ||
            (runner.routeAssist != null && runner.routeAssist.IsNearKeyboardTurn()));
        return deck.Draw(!busy);
    }

    private void StopKeyboardBalance()
    {
        if (!assist.IsActive && !main.Active && !steer.Active) return;
        main.Reset();
        steer.Reset();
        assist.Reset();
        if (keyboardInput != null)
        {
            // 押したままのキーを、通常のカップ操作や次のチャレンジに持ち越さない。
            keyboardInput.SetBalancing(false);
            keyboardInput.RequireRelease();
        }
        calibration.ClearMockTilt();
    }

    private void WatchKeysWhilePaused()
    {
        if (!UsesKeyboard) return;
        CupArrowKeys keys = MockImuInputProvider.PressedKeys;
        if (!wasPaused)
        {
            wasPaused = true;
            pausedKeysChanged = false;
            pausedKeys = keys;
        }
        else if (keys != pausedKeys) pausedKeysChanged = true;
    }

    // メニューの操作で押したキーは、再開後に離すまで使わない。押し続けていたキーはそのまま使える。
    private void IgnoreKeysPressedWhilePaused()
    {
        if (!wasPaused) return;
        wasPaused = false;
        if (SteerActive)
        {
            steer.IgnoreHeldKeys(MockImuInputProvider.PressedKeys);
            return;
        }
        if (pausedKeysChanged && UsesKeyboard) keyboardInput.RequireRelease();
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
