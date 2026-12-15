using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using CorridorHome;

// 住宅の衝突・補給・到着を水量とゲーム進行に反映する。
public class CorridorGameBridge : MonoBehaviour
{
    [Header("ゲーム進行との接続")]
    public WaterSystem waterSystem;
    public GameStateManager gameStateManager;
    public UIManager uiManager;
    [Tooltip("障害物・給水の水量と給水回数をまとめた設定。")]
    public GameBalance balance;

    [Header("住宅マップ")]
    public CorridorContact contact;
    public CorridorRefill refill;
    public CorridorGoal goal;
    public Transform player;

    [Header("水量の単位")]
    [Tooltip("障害物で減る水量を満水量に対する割合（％）として扱う。")]
    public bool spillAmountIsPercent = true;
    [Tooltip("給水量を満水量に対する割合（％）として扱う。")]
    public bool refillAmountIsPercent = true;

    [Header("給水操作")]
    [Tooltip("給水に使うキー。")]
    public KeyCode refillKey = KeyCode.F;
    public Text refillPromptText;
    [Tooltip("1プレイで給水できる回数。上限に達すると案内表示と停止も解除する。")]
    public int maxRefills = 1;

    [Header("給水台での停止と移動")]
    [Tooltip("給水台で止める自動歩行コンポーネント。未設定なら通過しながら給水する。")]
    public AutoRunner90TurnController runner;
    [Tooltip("給水台に近づいたときに停止して台へ向き、給水後は経路に戻る。満水時は通過する。")]
    public bool stopAtRefill = true;
    [Tooltip("給水後、もとの経路に戻り始めるまでの時間（秒）。")]
    public float resumeDelay = 0.6f;
    [Tooltip("給水台の周囲を接近判定に含める水平距離（m）。")]
    public float approachMargin = 1.6f;
    [Tooltip("給水位置との往復速度（m/s）。")]
    public float glideSpeed = 2.5f;
    [Tooltip("給水位置との往復中に視点を旋回させる速度（度/秒）。")]
    public float glideTurnSpeed = 240f;
    [Tooltip("給水の接近範囲と回り込み経路の基準となる台のコライダー。")]
    public Collider refillTableCollider;
    [HideInInspector] public Bounds tableBounds;
    [HideInInspector] public bool hasTableBounds;

    [Header("ゴール判定")]
    [Tooltip("クリアに必要な残水率の下限。この値を超えるとクリア。0なら水が残っていればクリア。")]
    [Range(0f, 1f)] public float minWaterRatioToClear = 0f;

    enum RefillStopPhase { None, MovingIn, Waiting, MovingOut }

    CorridorContact boundContact;
    CorridorRefill boundRefill;
    CorridorGoal boundGoal;
    GameBalance boundBalance;
    bool promptVisible;
    bool promptFull;
    int refillCount;

    bool RefillAvailable => refillCount < maxRefills;

    public int RefillCount => refillCount;

    RefillStopPhase phase = RefillStopPhase.None;
    // 戻り先も補給範囲内にあるため、いったん離れるまでは再停止させない。
    bool refillStopUsed;
    float resumeAt = -1f;
    Vector3 returnPosition;
    Quaternion returnRotation;
    Coroutine glide;

    bool IsPlaying => gameStateManager == null || gameStateManager.State == GamePlayState.Playing;
    bool IsFinished => gameStateManager != null &&
        (gameStateManager.State == GamePlayState.GameOver || gameStateManager.State == GamePlayState.Clear);

    void OnEnable()
    {
        if (contact != null || refill != null || goal != null) Bind();
    }

    void OnDisable()
    {
        Unbind();
        SetPrompt(false, false);
        // 補給中に無効化されても移動制限が残らないようにする。
        if (glide != null) StopCoroutine(glide);
        glide = null;
        SetControllerEnabled(true);
        EndRefillStop();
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

    void Start()
    {
        if (!hasTableBounds && refillTableCollider != null)
        {
            tableBounds = refillTableCollider.bounds;
            hasTableBounds = true;
        }
    }

    void ApplyBalance()
    {
        if (balance == null) return;
        maxRefills = balance.maxRefills;
        spillAmountIsPercent = true;
        refillAmountIsPercent = true;
        if (refill != null) refill.amount = balance.refillPercent;
    }

    public void Unbind()
    {
        if (boundContact != null) boundContact.onSpill.RemoveListener(HandleSpill);
        if (boundRefill != null) boundRefill.onRefilled.RemoveListener(HandleRefilled);
        if (boundGoal != null) boundGoal.onReached.RemoveListener(HandleGoalReached);
        if (boundBalance != null) boundBalance.Changed -= ApplyBalance;
        boundBalance = null;
        boundContact = null;
        boundRefill = null;
        boundGoal = null;
    }

    // 接触の重複はマップ側のクールダウンで除かれている。
    void HandleSpill(float amount)
    {
        if (waterSystem == null || !IsPlaying) return;
        if (balance != null) amount = balance.hazardSpillPercent;
        float units = spillAmountIsPercent ? waterSystem.PercentToUnits(amount) : amount;
        waterSystem.Decrease(units, waterSystem.ObstacleShakeAmount);
    }

    void HandleRefilled(float amount)
    {
        if (waterSystem == null || !IsPlaying) return;
        float units = refillAmountIsPercent ? waterSystem.PercentToUnits(amount) : amount;
        waterSystem.Increase(units);
        refillCount++;

        if (phase == RefillStopPhase.Waiting && resumeAt < 0f) resumeAt = Time.time + resumeDelay;
    }

    void HandleGoalReached()
    {
        if (gameStateManager == null || !IsPlaying) return;

        float ratio = waterSystem != null ? waterSystem.WaterRatio : 1f;
        if (ratio > minWaterRatioToClear)
            gameStateManager.TriggerClear(ratio);
        else
            gameStateManager.TriggerGameOver(GameOverReason.NotEnoughWater);
    }

    void Update()
    {
        bool full = waterSystem != null && waterSystem.CurrentWater >= waterSystem.MaxWater;
        bool gliding = phase == RefillStopPhase.MovingIn || phase == RefillStopPhase.MovingOut;
        bool inRange = IsPlaying && !gliding && RefillAvailable && refill != null && player != null && refill.InRange(player);
        // 自動給水を使うときはキー操作を受け付けず、給水処理の合図に合わせて再出発する。
        var automatic = CupRefillDispenser.HomeAutoRefill.For(this);
        if (automatic != null)
        {
            SetPrompt(false, full);
            if (gameStateManager != null && gameStateManager.State == GamePlayState.Paused) return;
            bool waiting = phase == RefillStopPhase.Waiting;
            bool stationaryStop = stopAtRefill && runner != null && hasTableBounds;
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

        if (inRange && !full && Input.GetKeyDown(refillKey))
            refill.TryRefill(player);
    }

    void UpdateRefillStop(bool full)
    {
        if (!stopAtRefill || runner == null || refill == null || player == null || !hasTableBounds) return;

        switch (phase)
        {
            case RefillStopPhase.None:
                if (!IsPlaying || !RefillAvailable) return;
                if (!InApproachZone(player.position)) { refillStopUsed = false; return; }
                // 元の進行方向へ戻せるように、旋回が終わってから補給を始める。
                if (!refillStopUsed && !full && !runner.IsTurning) BeginRefillStop();
                return;

            case RefillStopPhase.Waiting:
                if (resumeAt >= 0f && Time.time >= resumeAt)
                {
                    phase = RefillStopPhase.MovingOut;
                    glide = StartCoroutine(Glide(PlanPath(player.position, returnPosition), returnRotation, EndRefillStop));
                }
                return;
        }
    }

    void BeginRefillStop()
    {
        refillStopUsed = true;
        resumeAt = -1f;
        returnPosition = player.position;
        returnRotation = player.rotation;
        runner.SetHeld(true);

        Vector3 stand = refill.transform.position;
        stand.y = player.position.y;
        Vector3 toTable = tableBounds.center - stand;
        toTable.y = 0f;
        Quaternion faceTable = toTable.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(toTable) : player.rotation;

        phase = RefillStopPhase.MovingIn;
        glide = StartCoroutine(Glide(PlanPath(player.position, stand), faceTable,
            () => phase = RefillStopPhase.Waiting));
    }

    void EndRefillStop()
    {
        if (phase == RefillStopPhase.None) return;
        phase = RefillStopPhase.None;
        resumeAt = -1f;
        glide = null;
        if (runner != null) runner.SetHeld(false);
    }

    bool InApproachZone(Vector3 p)
    {
        return Mathf.Abs(p.x - tableBounds.center.x) <= tableBounds.extents.x + approachMargin &&
               Mathf.Abs(p.z - tableBounds.center.z) <= tableBounds.extents.z + approachMargin;
    }

    // 直行と机を回る経路を順に試し、プレイヤーのカプセルが通れる経路を選ぶ。
    List<Vector3> PlanPath(Vector3 from, Vector3 to)
    {
        CharacterController controller = player.GetComponent<CharacterController>();
        float clearance = (controller != null ? controller.radius + controller.skinWidth : 0.4f) + 0.1f;

        float minX = tableBounds.min.x - clearance, maxX = tableBounds.max.x + clearance;
        float minZ = tableBounds.min.z - clearance, maxZ = tableBounds.max.z + clearance;

        var candidates = new List<List<Vector3>>();
        if (!SegmentHitsRect(from, to, minX, maxX, minZ, maxZ))
            candidates.Add(new List<Vector3> { to });
        bool southFirst = (from.z + to.z) * 0.5f < tableBounds.center.z;
        float[] sides = southFirst ? new[] { minZ, maxZ } : new[] { maxZ, minZ };
        // 戸口の枠を避けるため、机の脇へ寄ってから回る経路も試す。
        foreach (bool viaColumn in new[] { false, true })
        {
            foreach (float sideZ in sides)
            {
                float fromX = viaColumn ? ColumnX(from.x, minX, maxX) : from.x;
                float toX = viaColumn ? ColumnX(to.x, minX, maxX) : to.x;
                var path = new List<Vector3>();
                if (fromX != from.x) path.Add(new Vector3(fromX, from.y, from.z));
                path.Add(new Vector3(fromX, from.y, sideZ));
                path.Add(new Vector3(toX, from.y, sideZ));
                if (toX != to.x) path.Add(new Vector3(toX, from.y, to.z));
                path.Add(to);
                candidates.Add(path);
            }
        }

        foreach (List<Vector3> path in candidates)
            if (PathClear(from, path, controller)) return path;

        Debug.LogWarning("CorridorGameBridge: no clear glide path around the refill table; using the first candidate.");
        return candidates[0];
    }

    // 床を障害物と誤判定しないよう、カプセルの下端を少し浮かせて通路幅を調べる。
    bool PathClear(Vector3 from, List<Vector3> path, CharacterController controller)
    {
        float radius = controller != null ? controller.radius : 0.35f;
        float height = controller != null ? controller.height : 1.8f;
        float centerY = controller != null ? controller.center.y : 0.9f;
        Vector3 bottom = Vector3.up * (centerY - height * 0.5f + radius + 0.05f);
        Vector3 top = Vector3.up * (centerY + height * 0.5f - radius);

        Vector3 a = from;
        foreach (Vector3 b in path)
        {
            Vector3 delta = b - a;
            float distance = delta.magnitude;
            if (distance > 0.001f)
            {
                RaycastHit[] hits = Physics.CapsuleCastAll(a + bottom, a + top, radius, delta / distance,
                    distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                foreach (RaycastHit hit in hits)
                {
                    if (hit.collider == controller || hit.collider.transform.IsChildOf(player)) continue;
                    // 出発時点ですでに触れている物は進路上の障害物に含めない。
                    if (hit.distance <= 0f) continue;
                    return false;
                }
            }
            a = b;
        }
        return true;
    }

    static float ColumnX(float x, float minX, float maxX)
    {
        if (x > maxX) return maxX;
        if (x < minX) return minX;
        return x;
    }

    static bool SegmentHitsRect(Vector3 a, Vector3 b, float minX, float maxX, float minZ, float maxZ)
    {
        int steps = Mathf.Max(2, Mathf.CeilToInt(Vector3.Distance(a, b) / 0.05f));
        for (int i = 0; i <= steps; i++)
        {
            Vector3 p = Vector3.Lerp(a, b, i / (float)steps);
            if (p.x > minX && p.x < maxX && p.z > minZ && p.z < maxZ) return true;
        }
        return false;
    }

    IEnumerator Glide(List<Vector3> waypoints, Quaternion finalRotation, System.Action onDone)
    {
        SetControllerEnabled(false);

        int index = 0;
        while (index < waypoints.Count || Quaternion.Angle(player.rotation, finalRotation) > 0.1f)
        {
            if (IsFinished) { SetControllerEnabled(true); glide = null; yield break; }

            if (index < waypoints.Count)
            {
                player.position = Vector3.MoveTowards(player.position, waypoints[index], glideSpeed * Time.deltaTime);
                if ((player.position - waypoints[index]).sqrMagnitude < 0.0001f) index++;
            }
            player.rotation = Quaternion.RotateTowards(player.rotation, finalRotation, glideTurnSpeed * Time.deltaTime);
            yield return null;
        }

        player.rotation = finalRotation;
        SetControllerEnabled(true);
        glide = null;
        onDone?.Invoke();
    }

    void SetControllerEnabled(bool enabled)
    {
        if (player == null) return;
        CharacterController controller = player.GetComponent<CharacterController>();
        if (controller != null) controller.enabled = enabled;
    }

    void SetPrompt(bool visible, bool full)
    {
        if (visible == promptVisible && full == promptFull) return;
        promptVisible = visible;
        promptFull = full;
        if (uiManager != null) uiManager.SetRefillPrompt(refillPromptText, visible, full, refillKey);
        else if (refillPromptText != null) refillPromptText.gameObject.SetActive(visible);
    }
}
