using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using CorridorHomeChoices;

// 分岐のある家で、衝突・補給・到着を水量とゲーム進行に反映する。
public class CorridorChoicesGameBridge : MonoBehaviour
{
    [Header("ゲーム進行との接続")]
    public WaterSystem waterSystem;
    public GameStateManager gameStateManager;
    public UIManager uiManager;
    [Tooltip("障害物・給水の水量と給水回数をまとめた設定。")]
    public GameBalance balance;

    [Header("ステージ環境")]
    public CorridorStageProgress stage;
    public CorridorContact contact;
    public CorridorRefill refill;
    public CorridorGoal goal;
    public Transform player;
    public AutoRunner90TurnController runner;

    [Header("水量の単位")]
    [Tooltip("障害物で減る水量を満水量に対する割合（％）として扱う。")]
    public bool spillAmountIsPercent = true;
    [Tooltip("給水量を満水量に対する割合（％）として扱う。")]
    public bool refillAmountIsPercent = true;

    [Header("給水操作")]
    public KeyCode refillKey = KeyCode.F;
    public Text refillPromptText;
    public string refillPlaceName = "ウォーターサーバー";
    [Tooltip("1プレイで給水できる回数。バランス設定があればその値を使う。")]
    public int maxRefills = 1;

    [Header("給水時の停止")]
    [Tooltip("水が満杯でなく給水回数が残っているとき、給水器の前で止まる。")]
    public bool stopAtRefill = true;
    [Tooltip("停止中にプレイヤーが向く給水器の位置（ワールド座標）。")]
    public Vector3 dispenserPoint;
    [Tooltip("給水キーの入力を待つ時間（秒）。時間切れで給水せずに進む。")]
    public float refillWaitSeconds = 3f;
    [Tooltip("給水後、再出発まで待つ時間（秒）。")]
    public float resumeDelay = 0.6f;
    [Tooltip("給水器に向くときと進行方向に戻るときの旋回速度（度/秒）。")]
    public float faceTurnSpeed = 240f;

    [Header("ゴール判定")]
    [Tooltip("クリアに必要な残水率の下限。この値を超えるとクリア。0なら水が残っていればクリア。")]
    [Range(0f, 1f)] public float minWaterRatioToClear = 0f;

    [Header("ゴールの演出")]
    [Tooltip("ゴールに光の柱と輪を表示し、到着時に火花と閃光を出す。")]
    public bool showGoalMarker = true;
    [Tooltip("ゴール到着からリザルト表示までの演出時間（実時間・秒）。")]
    public float goalCelebrationSeconds = 1.4f;
    [Tooltip("ゴール到着時に一度だけ鳴らす効果音。")]
    public AudioClip goalArrivalClip;
    [Range(0f, 1f), Tooltip("到着音を一度鳴らす際の音量倍率。")]
    public float goalArrivalVolume = 0.8f;
    [Range(0f, 1f), Tooltip("到着音を再生する2D音源の音量。")]
    public float goalAudioSourceVolume = 0.65f;

    HospitalGoalMarker goalMarker;
    AudioSource goalAudio;

    enum StopPhase { None, Facing, Waiting, Returning }

    CorridorContact boundContact;
    CorridorRefill boundRefill;
    CorridorGoal boundGoal;
    GameBalance boundBalance;

    int refillCount;
    bool promptVisible;
    bool promptFull;
    bool? mirroredRunning;

    StopPhase phase = StopPhase.None;
    bool stopUsedThisVisit;
    float resumeAt = -1f;
    Quaternion returnRotation;
    Coroutine facing;

    public int RefillCount => refillCount;
    bool RefillAvailable => refillCount < maxRefills;
    bool IsPlaying => gameStateManager != null && gameStateManager.State == GamePlayState.Playing;
    bool IsFinished => gameStateManager != null &&
        (gameStateManager.State == GamePlayState.GameOver || gameStateManager.State == GamePlayState.Clear);

    void OnEnable() => Bind();

    void OnDisable()
    {
        Unbind();
        SetPrompt(false, false);
        if (facing != null) StopCoroutine(facing);
        facing = null;
        EndStop();
    }

    public void Bind()
    {
        Unbind();
        boundContact = contact;
        boundRefill = refill;
        boundGoal = goal;
        boundBalance = Application.isPlaying ? balance : null;

        if (boundContact != null) boundContact.onSpill.AddListener(HandleSpill);
        if (boundRefill != null) boundRefill.onRefilled.AddListener(HandleRefilled);
        if (boundGoal != null) boundGoal.onReached.AddListener(HandleGoalReached);
        if (boundBalance != null) boundBalance.Changed += ApplyBalance;
        ApplyBalance();
    }

    void Unbind()
    {
        if (boundContact != null) boundContact.onSpill.RemoveListener(HandleSpill);
        if (boundRefill != null) boundRefill.onRefilled.RemoveListener(HandleRefilled);
        if (boundGoal != null) boundGoal.onReached.RemoveListener(HandleGoalReached);
        if (boundBalance != null) boundBalance.Changed -= ApplyBalance;
        boundContact = null;
        boundRefill = null;
        boundGoal = null;
        boundBalance = null;
    }

    void ApplyBalance()
    {
        if (balance == null) return;
        maxRefills = balance.maxRefills;
        if (refill != null)
        {
            refill.amount = balance.refillPercent;
            refill.maxUses = maxRefills;
        }
    }

    void Start()
    {
        if (stage != null)
        {
            stage.ResetStage();  // リセットで動き始めるため、プレイ開始まで停止する。
            stage.SetRunning(false);
        }
        if (contact != null) contact.ResetCooldown();
        if (showGoalMarker) CreateGoalMarker();
        if (goalArrivalClip != null) CreateGoalAudio();
    }

    void CreateGoalAudio()
    {
        var go = new GameObject("GoalArrivalAudio");
        go.transform.SetParent(transform, false);
        goalAudio = go.AddComponent<AudioSource>();
        goalAudio.playOnAwake = false;
        goalAudio.loop = false;
        goalAudio.spatialBlend = 0f;
        goalAudio.volume = goalAudioSourceVolume;
    }

    void CreateGoalMarker()
    {
        if (goal == null) return;
        Collider area = goal.GetComponent<Collider>();
        Vector3 point = area != null ? area.bounds.center : goal.transform.position;
        if (Physics.Raycast(point, Vector3.down, out RaycastHit floor, 5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            point.y = floor.point.y;
        else if (area != null)
            point.y = area.bounds.min.y;

        Transform parent = goal.transform.parent;
        goalMarker = HospitalGoalMarker.Create(parent, parent != null ? parent.InverseTransformPoint(point) : point);
        if (goalMarker == null) return;
        var presenter = FindObjectOfType<GameResultPresenter>(true);
        if (presenter != null) presenter.ShowDelaySeconds = Mathf.Max(0f, goalCelebrationSeconds);
    }

    void HandleSpill(float amount)
    {
        if (waterSystem == null || !IsPlaying) return;
        if (balance != null) amount = balance.hazardSpillPercent;
        float units = spillAmountIsPercent ? waterSystem.PercentToUnits(amount) : amount;
        // 揺れは画面、水しぶき、実機の振動に共通で伝える。
        waterSystem.Decrease(units, waterSystem.ObstacleShakeAmount);
    }

    void HandleRefilled(float amount)
    {
        if (waterSystem == null || !IsPlaying) return;
        float units = refillAmountIsPercent ? waterSystem.PercentToUnits(amount) : amount;
        if (waterSystem.Increase(units) <= 0f) return;
        refillCount++;
        if (phase == StopPhase.Waiting) resumeAt = Time.time + resumeDelay;
    }

    // 到着通知の前にステージ側が停止するため、成否はゲーム状態で判断する。
    void HandleGoalReached()
    {
        if (gameStateManager == null || !IsPlaying) return;

        if (goalAudio != null && goalArrivalClip != null) goalAudio.PlayOneShot(goalArrivalClip, goalArrivalVolume);

        float ratio = waterSystem != null ? waterSystem.WaterRatio : 1f;
        if (ratio > minWaterRatioToClear)
        {
            if (goalMarker != null) goalMarker.PlayArrival();
            gameStateManager.TriggerClear(ratio);
        }
        else gameStateManager.TriggerGameOver(GameOverReason.NotEnoughWater);
    }

    void Update()
    {
        MirrorRunningState();

        bool full = waterSystem != null && waterSystem.CurrentWater >= waterSystem.MaxWater;
        bool turningInPlace = phase == StopPhase.Facing || phase == StopPhase.Returning;
        bool inRange = IsPlaying && !turningInPlace && RefillAvailable && refill != null && player != null && refill.InRange(player);
        // 自動給水を使うときはキー操作を受け付けず、給水処理の合図に合わせて再出発する。
        var automatic = CupRefillDispenser.HomeAutoRefill.For(this);
        if (automatic != null)
        {
            SetPrompt(false, full);
            if (gameStateManager != null && gameStateManager.State == GamePlayState.Paused) return;
            bool waiting = phase == StopPhase.Waiting;
            bool stationaryStop = stopAtRefill && runner != null;
            var action = automatic.Tick(waiting, !stationaryStop);
            if (action == CupRefillDispenser.HomeAutoRefill.Step.Commit)
            {
                bool success = refill != null && player != null && refill.TryRefill(player);
                automatic.NotifyCommitResult(success);
                if (waiting) resumeAt = success ? Time.time + resumeDelay : Time.time;
            }
            else if (waiting && action == CupRefillDispenser.HomeAutoRefill.Step.Waiting) return;
            else if (waiting && action == CupRefillDispenser.HomeAutoRefill.Step.Release) resumeAt = Time.time;
            UpdateRefillStop(full || !automatic.IsAvailable);
            return;
        }
        SetPrompt(inRange, full);

        UpdateRefillStop(full);

        // 距離と待ち時間は補給側、ゲーム状態と満水はここで判定する。
        if (inRange && !full && Input.GetKeyDown(refillKey))
            refill.TryRefill(player);
    }

    void MirrorRunningState()
    {
        if (stage == null || gameStateManager == null) return;
        bool running = gameStateManager.State == GamePlayState.Playing;
        if (mirroredRunning == running) return;
        mirroredRunning = running;
        stage.SetRunning(running);
    }

    void UpdateRefillStop(bool full)
    {
        if (!stopAtRefill || runner == null || refill == null || player == null) return;

        switch (phase)
        {
            case StopPhase.None:
                if (!IsPlaying || !RefillAvailable) return;
                if (!refill.InRange(player)) { stopUsedThisVisit = false; return; }
                if (!stopUsedThisVisit && !full && !runner.IsTurning && ReachedRefillPoint()) BeginStop();
                return;

            case StopPhase.Waiting:
                if (Time.time < resumeAt) return;
                phase = StopPhase.Returning;
                facing = StartCoroutine(TurnPlayer(returnRotation, EndStop));
                return;
        }
    }

    bool ReachedRefillPoint()
    {
        Vector3 toPoint = refill.transform.position - player.position;
        toPoint.y = 0f;
        return Vector3.Dot(toPoint, player.forward) <= 0.02f;
    }

    void BeginStop()
    {
        stopUsedThisVisit = true;
        returnRotation = player.rotation;
        runner.SetHeld(true);

        Vector3 toDispenser = dispenserPoint - player.position;
        toDispenser.y = 0f;
        Quaternion face = toDispenser.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(toDispenser) : player.rotation;

        phase = StopPhase.Facing;
        facing = StartCoroutine(TurnPlayer(face, () =>
        {
            phase = StopPhase.Waiting;
            resumeAt = Time.time + refillWaitSeconds;
        }));
    }

    void EndStop()
    {
        if (phase == StopPhase.None) return;
        phase = StopPhase.None;
        resumeAt = -1f;
        facing = null;
        if (runner != null) runner.SetHeld(false);
    }

    IEnumerator TurnPlayer(Quaternion target, System.Action onDone)
    {
        while (Quaternion.Angle(player.rotation, target) > 0.1f)
        {
            if (IsFinished) { EndStop(); yield break; }
            player.rotation = Quaternion.RotateTowards(player.rotation, target, faceTurnSpeed * Time.deltaTime);
            yield return null;
        }
        player.rotation = target;
        facing = null;
        onDone?.Invoke();
    }

    void SetPrompt(bool visible, bool full)
    {
        if (visible == promptVisible && full == promptFull) return;
        promptVisible = visible;
        promptFull = full;
        if (uiManager != null) uiManager.SetRefillPrompt(refillPromptText, visible, full, refillKey, refillPlaceName);
        else if (refillPromptText != null) refillPromptText.gameObject.SetActive(visible);
    }
}
