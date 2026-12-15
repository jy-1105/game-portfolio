using CorridorHospital;
using UnityEngine;
using UnityEngine.UI;

// 病院の移動・扉・台車・補給をゲーム進行につなぎ、移動による傾きを判定に渡す。
[DefaultExecutionOrder(-50)]
public class HospitalGameBridge : MonoBehaviour, ICupExternalTilt, IStageLoadReadiness
{
    [Header("ゲーム進行との接続")]
    public WaterSystem waterSystem;
    public GameStateManager gameStateManager;
    public UIManager uiManager;
    public AutoRunner90TurnController runner;
    public CupDisturbanceSystem disturbance;
    public CupController cupController;
    public HapticFeedbackController haptics;

    [Header("病院ステージ")]
    public HospitalStage stage;
    public Transform player;
    public Text guideText;
    [Tooltip("分岐・台車・給水の案内を表示する。")]
    public bool showStageGuide = false;

    [Header("移動")]
    [Tooltip("歩行と自動扉のタイミングに使う移動速度（m/s）。")]
    public float walkSpeed = 2.5f;
    [Tooltip("床面からプレイヤーの原点までの高さ（m）。")]
    public float playerRootHeight = 1f;
    [Min(1f)] public float turnResponse = 9f;

    [Header("経路の進行判定")]
    [Tooltip("経路上を歩いているとみなす中心線からの最大距離（m）。")]
    public float routeWidth = 3.2f;
    [Tooltip("分岐点から次の経路に入ったとみなす進行方向の距離（m）。")]
    public float nextRouteEntry = 1f;
    [Tooltip("次の経路上とみなす範囲の半幅（m）。")]
    public float nextRouteHalfWidth = 1.6f;
    [Tooltip("経路の終点の手前で次の経路を探し始める距離（m）。")]
    public float nextRouteLookBack = 8f;
    [Tooltip("経路の終点に到達したとみなす距離（m）。")]
    public float goalTolerance = 0.45f;
    [Tooltip("給水位置までプレイヤーを誘導し始める距離（m）。")]
    public float refillRadius = 2.5f;
    [Tooltip("給水器に向くときと進行方向に戻るときの旋回速度（度/秒）。")]
    public float refillTurnSpeed = 240f;

    [Header("移動に伴うカップの傾き")]
    [Tooltip("歩行加速度1 m/s²あたりの傾斜角（度）。")]
    public float accelerationToTiltDegrees = 9f;
    [Tooltip("歩行加速度の変化に対するカップの追従率（1/秒）。")]
    public float motionResponse = 8f;
    [Tooltip("台車の影響が最大のときに加える左右の傾斜角（度）。")]
    public float cartTiltDegrees = 26f;
    [Tooltip("台車による傾きが減衰する時定数（秒）。")]
    public float cartDecaySeconds = 1.25f;

    [Header("台車との接触")]
    [Tooltip("台車との距離で衝突・すれ違いを判定する。無効時は経路上の指定位置で揺らす。")]
    public bool contactBasedCarts = true;
    [Tooltip("台車とのすれ違いとみなすプレイヤーとの隙間（m）。")]
    public float nearMissMargin = 0.75f;
    [Tooltip("衝突時の傾きと揺れに掛ける倍率。")]
    public float hitStrengthScale = 1.6f;
    [Tooltip("台車とすれ違ったときの傾きに掛ける倍率。")]
    public float nearMissStrengthScale = 0.4f;
    [Tooltip("台車との衝突で減る水量（満水量に対する％）。")]
    public float hitSpillPercent = 4f;

    [Header("扉との接触")]
    [Tooltip("開き切っていない扉との接触で、扉ごとに1回だけカップを揺らし、水を減らす。")]
    public bool doorContactPenalty = true;
    [Range(0f, 1f)] public float doorHitStrength = 0.6f;
    [Tooltip("動く扉とのすれ違いで軽く揺れる範囲（m）。")]
    public float doorNearMissMargin = 0.25f;
    [Range(0f, 1f)] public float doorNearMissStrength = 0.2f;
    public float doorHitSpillPercent = 4f;
    [Tooltip("ステージの影響で水がこぼれ得ると判定する最小の傾斜角（度）。")]
    public float activeTiltEpsilon = 0.5f;

    [Header("壁・家具との衝突")]
    [Tooltip("壁や家具にぶつかると、カップの揺れと振動を起こし、水を減らす。")]
    public bool bumpPenalty = true;
    [Range(0f, 1f)] public float bumpStrength = 0.45f;
    public float bumpSpillPercent = 3f;
    [Tooltip("正面からの衝突とみなす向きのしきい値（移動方向と面の法線の内積）。")]
    [Range(0f, 1f)] public float bumpMinHeadOn = 0.5f;
    [Tooltip("次の衝突を数えるまでの最短時間（秒）。")]
    public float bumpCooldown = 1.2f;

    [Header("ランダムチャレンジ")]
    [Tooltip("扉や台車の手前で新しいチャレンジを止める距離（m）。")]
    public float challengeClearanceMetres = 5f;
    [Tooltip("病院ステージ専用のチャレンジ発生間隔を使う。")]
    public bool overrideChallengeIntervals = true;
    public float challengeMinInterval = 2f;
    public float challengeMaxInterval = 4.5f;
    public float challengeGapAfter = 1f;

    [Header("ゴールの演出")]
    [Tooltip("ゴールに光の柱と輪を表示し、到着時に火花と閃光を出す。")]
    public bool showGoalMarker = true;
    [Tooltip("ゴール到着からリザルト表示までの演出時間（実時間・秒）。")]
    public float goalCelebrationSeconds = 1.4f;
    [Tooltip("歩行経路から右にずらすゴールマーカーの距離（m）。到達判定の位置は変わらない。")]
    public float goalMarkerRightOffset = 0.30f;
    [Tooltip("ゴールの光柱とリングの太さの倍率。1で標準の大きさ。")]
    [Min(.1f)] public float goalMarkerScale = 1.5f;
    [Tooltip("ゴールの光柱の高さ（m）。天井（2.9 m）より低くする。0以下なら標準の高さ。")]
    public float goalPillarHeight = 2.85f;

    [Header("壁のすり抜け防止")]
    [Tooltip("壁や固定物を1フレームで通り抜ける移動を取り消す。")]
    public bool wallGuard = true;

    [Header("描画")]
    [Tooltip("このステージで使うMSAAのサンプル数。")]
    public int sceneMsaa = 4;

    [Header("クリア判定")]
    [Tooltip("ゴール時の残水率がこの値以下ならゲームオーバー。")]
    [Range(0f, 1f)] public float minWaterRatioToClear = 0f;
    public int maxRefills = 1;

    HospitalStage bound;
    bool hasSafePosition;
    Vector3 safePosition;
    /// <summary>壁の通り抜けを検出し、プレイヤーを戻した回数。</summary>
    public int WallGuardCorrections { get; private set; }
    HospitalGoalMarker goalMarker;
    CharacterController controller;
    Vector2 motionSample;
    Vector2 motionTilt;
    Vector2 cartTilt;
    string guideShown = "";
    bool begun;
    bool lastPaused;
    RefillPhase refillPhase = RefillPhase.None;
    Quaternion refillReturnRotation;
    float nextBumpTime, lastBumpContactTime = -1f;

    enum RefillPhase { None, Approach, Service, Return }
    int savedMsaa = -1;

    public int RefillCount { get; private set; }
    /// <summary>このプレイで接触ペナルティを適用した回数。扉と台車は個別に判定する。</summary>
    public int BumpCount { get; private set; }

    bool startFinished;
    readonly System.Collections.Generic.HashSet<string> cartsHit = new System.Collections.Generic.HashSet<string>();
    readonly System.Collections.Generic.HashSet<string> cartsNearMissed = new System.Collections.Generic.HashSet<string>();
    readonly System.Collections.Generic.HashSet<string> doorsHit = new System.Collections.Generic.HashSet<string>();
    readonly System.Collections.Generic.HashSet<string> doorsNearMissed = new System.Collections.Generic.HashSet<string>();
    public StageLoadReadiness LoadReadiness => !startFinished ? StageLoadReadiness.Pending
        : stage != null && stage.IsReady ? StageLoadReadiness.Ready : StageLoadReadiness.Failed;
    public string LoadError => stage == null ? "HospitalGameBridge: stage is not assigned." : stage.Error;
    public Vector2 ExternalTilt => motionTilt + cartTilt;
    public bool ExternalTiltActive => ExternalTilt.magnitude >= activeTiltEpsilon;

    bool IsPlaying => gameStateManager != null && gameStateManager.State == GamePlayState.Playing;

    void OnEnable()
    {
        Bind();
        savedMsaa = QualitySettings.antiAliasing;
        QualitySettings.antiAliasing = sceneMsaa;
    }

    void OnDisable()
    {
        if (savedMsaa >= 0) QualitySettings.antiAliasing = savedMsaa;
        Unbind();
        if (disturbance != null) disturbance.SetSuppressed(false);
        ClearGuide();
    }

    void Bind()
    {
        Unbind();
        bound = stage;
        if (bound == null) return;
        bound.onWarning.AddListener(HandleWarning);
        bound.onDisturbance.AddListener(HandleDisturbance);
        bound.onMotion.AddListener(HandleMotion);
        bound.onRefill.AddListener(HandleRefill);
        bound.onGoal.AddListener(HandleGoal);
    }

    void Unbind()
    {
        if (bound == null) return;
        bound.onWarning.RemoveListener(HandleWarning);
        bound.onDisturbance.RemoveListener(HandleDisturbance);
        bound.onMotion.RemoveListener(HandleMotion);
        bound.onRefill.RemoveListener(HandleRefill);
        bound.onGoal.RemoveListener(HandleGoal);
        bound = null;
    }

    // 到着区間の進行方向を基準に、目印を右へずらす。
    Vector3 GoalMarkerLocalPosition()
    {
        Vector3 goal = HospitalDefinition.Vector(stage.Definition.goal);
        if (Mathf.Approximately(goalMarkerRightOffset, 0f) || stage.Definition.routes == null) return goal;
        foreach (var route in stage.Definition.routes)
        {
            if (route == null || route.points == null || route.points.Length < 2) continue;
            Vector3 end = route.points[route.points.Length - 1].Value;
            if (Vector3.Distance(end, goal) > .02f) continue;
            Vector3 forward = end - route.points[route.points.Length - 2].Value;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-6f) continue;
            return goal + Vector3.Cross(Vector3.up, forward.normalized) * goalMarkerRightOffset;
        }
        return goal;
    }

    void Start()
    {
        startFinished = true;
        if (stage == null || !stage.Initialize()) return;
        HospitalPropColliders.Build(stage.transform);
        maxRefills = stage.Definition.refill != null ? 1 : 0;
        stage.UseExternalProgress = true;
        if (disturbance != null && overrideChallengeIntervals)
            disturbance.SetIntervals(challengeMinInterval, challengeMaxInterval, challengeGapAfter);
        if (showGoalMarker) CreateGoalMarker();
        if (runner != null) runner.forwardSpeed = walkSpeed;
        BindPlayerCollision();
        PlaceAtRouteStart();
        ApplyGuide("");
    }

    void CreateGoalMarker()
    {
        goalMarker = HospitalGoalMarker.Create(stage.transform, GoalMarkerLocalPosition(), goalMarkerScale, goalPillarHeight);
        var presenter = FindObjectOfType<GameResultPresenter>(true);
        if (goalMarker != null && presenter != null)
            presenter.ShowDelaySeconds = Mathf.Max(0f, goalCelebrationSeconds);
    }

    void BindPlayerCollision()
    {
        controller = player != null ? player.GetComponent<CharacterController>() : null;
        if (controller == null) return;

        var reporter = controller.GetComponent<HospitalBumpReporter>();
        if (reporter == null) reporter = controller.gameObject.AddComponent<HospitalBumpReporter>();
        reporter.onHit = HandleBump;
    }

    void PlaceAtRouteStart()
    {
        if (player == null) return;
        if (controller != null) controller.enabled = false;
        Vector3 local = stage.SampleLocalPosition(out Vector3 forward);
        Transform root = stage.transform;
        player.position = root.TransformPoint(local) + root.up * playerRootHeight;
        player.rotation = Quaternion.LookRotation(root.TransformDirection(forward), root.up);
        if (controller != null) controller.enabled = true;
        ResetWallGuard();
    }

    /// <summary>意図した位置変更の後に呼び、壁判定の基準位置を更新する。</summary>
    public void ResetWallGuard()
    {
        hasSafePosition = false;
    }

    // 台車の押し出しまで終えた後に、壁を通り抜けていれば元の位置に戻す。
    void LateUpdate()
    {
        if (!wallGuard || player == null || controller == null || !controller.enabled || refillPhase != RefillPhase.None)
        {
            hasSafePosition = false;
            return;
        }
        Vector3 now = player.position;
        if (hasSafePosition && PassesThroughWall(safePosition, now))
        {
            controller.enabled = false;
            player.position = safePosition;
            controller.enabled = true;
            Physics.SyncTransforms();
            WallGuardCorrections++;
            return;
        }
        safePosition = now;
        hasSafePosition = true;
    }

    // カプセルの中心が固定物を横切った場合だけ、壁抜けとみなす。
    bool PassesThroughWall(Vector3 from, Vector3 to)
    {
        Vector3 step = to - from;
        step.y = 0f;
        float length = step.magnitude;
        if (length < 0.0005f) return false;
        Vector3 origin = from + player.TransformVector(controller.center);
        RaycastHit[] hits = Physics.RaycastAll(origin, step / length, length, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || c == controller || c.transform.IsChildOf(player) || IsCart(c)) continue;
            return true;
        }
        return false;
    }

    bool IsCart(Collider c)
    {
        var carts = stage.ActorColliders;
        for (int i = 0; i < carts.Count; i++) if (carts[i] == c) return true;
        return false;
    }

    void Update()
    {
        if (stage == null || !stage.IsReady || gameStateManager == null) return;

        SyncRunState();

        if (IsPlaying)
        {
            UpdateProgress();
            UpdateRefill(Time.deltaTime);
            // 扉の時計を止めないよう、足を止めている間も通常の速度で更新する。
            stage.Tick(Time.deltaTime, walkSpeed);
            PushPlayerOutOfCarts();
            if (doorContactPenalty) ScoreDoorContacts();
            if (runner != null) runner.SetHeld(refillPhase != RefillPhase.None);
        }

        UpdateTilt(Time.deltaTime);
        UpdateChallengeSchedule();
        UpdateGuide();
    }

    // 台車がプレイヤーに食い込んだ分だけ水平に押し戻す。壁との衝突はコントローラーに任せる。
    void PushPlayerOutOfCarts()
    {
        if (controller == null || !controller.enabled || player == null) return;
        var carts = stage.ActorColliders;
        if (carts.Count == 0) return;
        Physics.SyncTransforms();

        Vector3 scale = player.lossyScale;
        float radius = controller.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z)) + controller.skinWidth;
        Vector3 centre = player.TransformPoint(controller.center);
        for (int i = 0; i < carts.Count; i++)
        {
            Collider cart = carts[i];
            if (cart == null || !cart.enabled || !cart.gameObject.activeInHierarchy) continue;
            Bounds bounds = cart.bounds;
            if (centre.y + controller.height * 0.5f < bounds.min.y || centre.y - controller.height * 0.5f > bounds.max.y) continue;

            Vector3 probe = new Vector3(centre.x, bounds.center.y, centre.z);
            Vector3 away = probe - cart.ClosestPoint(probe);
            away.y = 0f;
            float distance = away.magnitude;
            if (contactBasedCarts) ScoreCartContact(cart, distance, radius);
            if (distance >= radius) continue;
            if (distance < 0.0001f)
            {
                // 中心がすでに箱の中なら、近い方の側面へ抜ける。
                away = probe - bounds.center; away.y = 0f;
                if (away.sqrMagnitude < 0.0001f) away = -player.forward;
                Vector3 e = bounds.extents, d = away;
                float overX = e.x - Mathf.Abs(d.x), overZ = e.z - Mathf.Abs(d.z);
                away = overX < overZ ? new Vector3(Mathf.Sign(d.x) * (overX + radius), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(d.z) * (overZ + radius));
                controller.Move(away);
            }
            else controller.Move(away / distance * (radius - distance + 0.01f));
            centre = player.TransformPoint(controller.center);
        }
    }

    // 扉への接触と移動中の扉のすれ違いを、それぞれ一枚につき一度だけ数える。
    void ScoreDoorContacts()
    {
        if (controller == null || !controller.enabled || player == null || !IsPlaying) return;
        var leaves = stage.DoorLeafColliders;
        if (leaves.Count == 0) return;

        Vector3 scale = player.lossyScale;
        float radius = controller.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z)) + controller.skinWidth;
        Vector3 centre = player.TransformPoint(controller.center);
        for (int i = 0; i < leaves.Count; i++)
        {
            Collider leaf = leaves[i];
            string doorId; float openness; bool moving;
            if (leaf == null || !leaf.enabled || !stage.TryGetDoorLeaf(leaf, out doorId, out openness, out moving)) continue;
            if (openness >= 0.97f || doorsHit.Contains(doorId)) continue;

            Bounds bounds = leaf.bounds;
            Vector3 probe = new Vector3(centre.x, Mathf.Clamp(centre.y, bounds.min.y, bounds.max.y), centre.z);
            Vector3 away = probe - leaf.ClosestPoint(probe);
            away.y = 0f;
            float distance = away.magnitude;
            float sign = Vector3.Dot(away, player.right) >= 0f ? 1f : -1f;

            if (distance < radius + 0.05f)
            {
                doorsHit.Add(doorId);
                ApplyCartStimulus(sign * doorHitStrength);
                if (waterSystem != null && IsPlaying)
                    waterSystem.Decrease(waterSystem.PercentToUnits(doorHitSpillPercent), 0f);
            }
            else if (moving && distance < radius + doorNearMissMargin && doorsNearMissed.Add(doorId))
                ApplyCartStimulus(sign * doorNearMissStrength);
        }
    }

    // 壁に押しつけられている間は、最初に接触した時だけ水を減らす。
    void HandleBump(ControllerColliderHit hit)
    {
        if (!bumpPenalty || !IsPlaying || refillPhase != RefillPhase.None || hit.collider == null || player == null) return;
        if (hit.normal.y > 0.5f) return;
        if (Vector3.Dot(hit.moveDirection, -hit.normal) < bumpMinHeadOn) return;
        if (IsScoredElsewhere(hit.collider)) return;

        bool continuing = Time.time - lastBumpContactTime < 0.3f;
        lastBumpContactTime = Time.time;
        if (continuing || Time.time < nextBumpTime) return;
        nextBumpTime = Time.time + bumpCooldown;
        BumpCount++;

        float sign = Vector3.Dot(hit.normal, player.right) >= 0f ? 1f : -1f;
        ApplyCartStimulus(sign * bumpStrength);
        if (waterSystem != null && IsPlaying)
            waterSystem.Decrease(waterSystem.PercentToUnits(bumpSpillPercent), 0f);
    }

    bool IsScoredElsewhere(Collider c)
    {
        if (IsCart(c)) return true;
        string doorId; float openness; bool moving;
        return stage.TryGetDoorLeaf(c, out doorId, out openness, out moving);
    }

    // かすめたときは揺れだけを加え、その後にぶつかった場合は別に水を減らす。
    void ScoreCartContact(Collider cart, float distance, float radius)
    {
        if (!IsPlaying || distance >= radius + nearMissMargin) return;
        bool moving;
        HospitalEncounter encounter = stage.CartEncounterFor(cart, out moving);
        if (encounter == null || cartsHit.Contains(encounter.id)) return;
        float sign = encounter.direction < 0f ? -1f : 1f;

        if (distance < radius + 0.05f)
        {
            cartsHit.Add(encounter.id);
            ApplyCartStimulus(sign * Mathf.Min(1f, encounter.strength * hitStrengthScale));
            if (waterSystem != null && IsPlaying)
                waterSystem.Decrease(waterSystem.PercentToUnits(hitSpillPercent), 0f);
            return;
        }
        if (moving && cartsNearMissed.Add(encounter.id))
            ApplyCartStimulus(sign * Mathf.Min(1f, encounter.strength * nearMissStrengthScale));
    }

    void SyncRunState()
    {
        GamePlayState state = gameStateManager.State;

        if (state == GamePlayState.Playing && !begun)
        {
            begun = true;
            lastPaused = false;
            stage.BeginRun();
        }

        if (begun && (state == GamePlayState.Playing || state == GamePlayState.Paused))
        {
            bool paused = state == GamePlayState.Paused;
            if (paused != lastPaused)
            {
                lastPaused = paused;
                stage.SetPaused(paused);
            }
        }
        else if (begun && state == GamePlayState.GameOver && stage.HasStarted)
        {
            // 到着音を途中で止めないよう、クリア時はそのままにする。
            stage.StopRun();
        }
    }

    // 引き返してもイベントが二重に起きないよう、進行距離は戻さない。
    void UpdateProgress()
    {
        HospitalRoute route = stage.CurrentRoute;
        float length = route.Length;
        Vector3 local = stage.transform.InverseTransformPoint(player.position);
        stage.ExternalPosition = local;
        float target = stage.RouteDistance;
        if (TryProject(route, local, stage.RouteDistance, out float projected)) target = Mathf.Max(target, projected);

        HospitalDefinition definition = stage.Definition;
        int nextIndex = stage.SequenceIndex + 1;
        if (nextIndex >= definition.sequence.Length)
        {
            if (target >= length - goalTolerance) target = length;
        }
        else if (length - stage.RouteDistance <= nextRouteLookBack && EnteredNext(definition.sequence[nextIndex], local))
        {
            target = length;
        }
        else
        {
            target = Mathf.Min(target, length - 0.01f);  // 次の区間への移行は、実際にその区間に入ってから行う。
        }
        stage.ExternalDistance = target;
    }

    void UpdateRefill(float deltaTime)
    {
        HospitalRefill refill = stage.Definition.refill;
        if (refill == null || player == null) return;

        Transform root = stage.transform;
        Vector3 servicePoint = root.TransformPoint(stage.Definition.Route(refill.routeId).Sample(refill.distanceAlongRoute, out _)) + root.up * playerRootHeight;

        switch (refillPhase)
        {
            case RefillPhase.None:
                if (!ShouldApproach(servicePoint)) return;
                refillPhase = RefillPhase.Approach;
                refillReturnRotation = player.rotation;
                if (controller != null) controller.enabled = false;
                return;

            case RefillPhase.Approach:
                Vector3 toDispenser = root.TransformPoint(HospitalDefinition.Vector(refill.dispenserPosition)) - servicePoint;
                toDispenser.y = 0f;
                Quaternion face = Quaternion.LookRotation(toDispenser, root.up);
                player.position = Vector3.MoveTowards(player.position, servicePoint, walkSpeed * deltaTime);
                player.rotation = Quaternion.RotateTowards(player.rotation, face, refillTurnSpeed * deltaTime);
                if ((player.position - servicePoint).sqrMagnitude > 0.0001f || Quaternion.Angle(player.rotation, face) > 0.1f) return;
                player.rotation = face;
                stage.TryStartRefill();
                refillPhase = RefillPhase.Service;
                return;

            case RefillPhase.Service:
                if (stage.RefillRemaining <= 0f) refillPhase = RefillPhase.Return;
                return;

            case RefillPhase.Return:
                player.rotation = Quaternion.RotateTowards(player.rotation, refillReturnRotation, refillTurnSpeed * deltaTime);
                if (Quaternion.Angle(player.rotation, refillReturnRotation) > 0.1f) return;
                player.rotation = refillReturnRotation;
                if (controller != null) controller.enabled = true;
                refillPhase = RefillPhase.None;
                return;
        }
    }

    bool ShouldApproach(Vector3 servicePoint)
    {
        if (!stage.RefillAvailable || waterSystem == null || waterSystem.CurrentWater >= waterSystem.MaxWater) return false;
        if (runner != null && runner.IsTurning) return false;

        Vector3 path = servicePoint - player.position;
        path.y = 0f;
        float distance = path.magnitude;
        if (distance > refillRadius) return false;
        if (distance < 0.01f) return true;

        Vector3 feet = player.position - stage.transform.up * playerRootHeight;
        return !Physics.CapsuleCast(feet + Vector3.up * 0.35f, feet + Vector3.up * 1.7f, 0.22f, path / distance, distance, ~0, QueryTriggerInteraction.Ignore);
    }

    // 折り返した経路の先へ飛ばないよう、現在の進行位置周辺だけを探す。
    bool TryProject(HospitalRoute route, Vector3 local, float current, out float distance)
    {
        distance = current;
        float bestSqr = routeWidth * routeWidth;
        bool found = false;
        float start = 0f;
        HospitalPoint[] points = route.points;
        for (int i = 1; i < points.Length; i++)
        {
            Vector3 a = points[i - 1].Value, segment = points[i].Value - a;
            float length = segment.magnitude;
            if (start + length >= current - 2f && start <= current + 8f && length > 0.0001f)
            {
                Vector3 direction = segment / length;
                Vector3 offset = local - a;
                offset.y = 0f;
                float along = Mathf.Clamp(Vector3.Dot(offset, direction), 0f, length);
                float sqr = (offset - direction * along).sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    distance = start + along;
                    found = true;
                }
            }
            start += length;
        }
        return found;
    }

    bool EnteredNext(HospitalSequenceStep step, Vector3 local)
    {
        HospitalDefinition definition = stage.Definition;
        if (step.kind != "choice") return OnRouteStart(definition.Route(step.id), local);

        HospitalChoice choice = definition.Choice(step.id);
        if (OnRouteStart(definition.Route(choice.leftRoute), local)) return stage.TryChoose("left");
        if (OnRouteStart(definition.Route(choice.rightRoute), local)) return stage.TryChoose("right");
        return false;
    }

    bool OnRouteStart(HospitalRoute route, Vector3 local)
    {
        Vector3 a = route.points[0].Value, direction = (route.points[1].Value - a).normalized;
        Vector3 offset = local - a;
        offset.y = 0f;
        float along = Vector3.Dot(offset, direction);
        // 通路を少し外れただけで分岐を選んだと判定しないよう、向きも確かめる。
        Vector3 heading = stage.transform.InverseTransformDirection(player.forward);
        return along >= nextRouteEntry && (offset - direction * along).magnitude <= nextRouteHalfWidth &&
               Vector3.Dot(heading, direction) >= 0.7f;
    }

    // 加速度は右・前が正。慣性によるカップの傾きは加速方向と逆になる。
    void HandleMotion(Vector2 acceleration) => motionSample = acceleration;

    void UpdateTilt(float dt)
    {
        if (dt <= 0f) return;
        Vector2 target = new Vector2(-motionSample.y, motionSample.x) * accelerationToTiltDegrees;
        motionTilt = Vector2.Lerp(motionTilt, target, 1f - Mathf.Exp(-motionResponse * dt));
        cartTilt *= Mathf.Exp(-dt / Mathf.Max(0.01f, cartDecaySeconds));
    }

    void HandleWarning(string id)
    {
        if (!IsPlaying || string.IsNullOrEmpty(id) || haptics == null) return;
        haptics.PlayStageWarning(id.StartsWith("door:"));
    }

    // 台車から受け取る値は符号付きの刺激強度で、接触ごとに傾きを置き換える。
    void HandleDisturbance(float strength)
    {
        if (!IsPlaying) return;
        // 当たり判定のある台車は接触時に処理する。
        if (contactBasedCarts) return;
        ApplyCartStimulus(strength);
    }

    void ApplyCartStimulus(float strength)
    {
        if (!IsPlaying) return;
        float s = Mathf.Clamp(strength, -1f, 1f);
        cartTilt = new Vector2(0f, -s * cartTiltDegrees);

        float shake = Mathf.Abs(s) * (waterSystem != null ? waterSystem.ObstacleShakeAmount : 14f);
        if (cupController != null) cupController.AddShakePulse(shake);
        if (haptics != null) haptics.PlaySpillFeedback(shake);
    }

    // 補給量は満水に対する百分率。実際に増えた場合だけ回数に含める。
    void HandleRefill(float percent)
    {
        if (waterSystem == null || !IsPlaying) return;
        if (waterSystem.Increase(waterSystem.PercentToUnits(percent)) > 0f) RefillCount++;
    }

    void HandleGoal()
    {
        if (!IsPlaying) return;
        float ratio = waterSystem != null ? waterSystem.WaterRatio : 1f;
        if (ratio > minWaterRatioToClear)
        {
            if (goalMarker != null) goalMarker.PlayArrival();
            gameStateManager.TriggerClear(ratio);
        }
        else gameStateManager.TriggerGameOver(GameOverReason.NotEnoughWater);
    }

    void UpdateChallengeSchedule()
    {
        if (disturbance == null) return;
        disturbance.SetSuppressed(IsPlaying && StageEventNear());
    }

    bool StageEventNear()
    {
        if (stage.RefillRemaining > 0f || stage.ActiveEncounter != null) return true;

        string route = stage.CurrentRoute.id;
        float here = stage.RouteDistance;
        HospitalDefinition definition = stage.Definition;

        if (definition.doors != null)
            foreach (HospitalDoor door in definition.doors)
                if (door.routeId == route && here >= door.approachDistanceAlongRoute - challengeClearanceMetres && here <= door.clearDistanceAlongRoute) return true;

        if (definition.encounters != null)
            foreach (HospitalEncounter e in definition.encounters)
                if (e.routeId == route && Ahead(e.warningDistanceAlongRoute, here)) return true;

        return false;
    }

    bool Ahead(float point, float here) => point >= here && point - here <= challengeClearanceMetres;

    void UpdateGuide()
    {
        string message = "";
        if (showStageGuide)
        {
            if (IsPlaying) message = CurrentGuide();
            else if (gameStateManager.State == GamePlayState.Paused) message = guideShown;
        }

        if (message == guideShown) return;
        guideShown = message;
        ApplyGuide(message);
    }

    string CurrentGuide()
    {
        if (stage.RefillRemaining > 0f) return UIManager.HospitalRefillGuide;
        HospitalChoice choice = stage.PreviewChoice;
        if (choice != null) return UIManager.HospitalChoiceGuide(choice.leftRoute, choice.rightRoute);
        return stage.ActiveEncounter != null ? UIManager.HospitalCartGuide : "";
    }

    void ClearGuide()
    {
        guideShown = "";
        ApplyGuide("");
    }

    void ApplyGuide(string message)
    {
        if (uiManager != null) uiManager.SetStageGuide(guideText, message);
        else if (guideText != null) guideText.gameObject.SetActive(false);
    }
}
