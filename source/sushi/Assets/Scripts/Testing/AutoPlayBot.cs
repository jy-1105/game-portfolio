#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Valve.VR;
using Random = UnityEngine.Random;

/// <summary>
/// 録画用に、VR機器を使わずタイトルからリザルトまでの操作を再現する。
/// エディターで録画用のセッション設定が有効なときだけ起動する。
/// </summary>
public class AutoPlayBot : MonoBehaviour
{
    public const string SessionKey = "ShinSushi.AutoPlayBot.Active";

    const string LeftGlovePath = "Assets/SteamVR/Prefabs/vr_glove_left_model_slim.prefab";
    const string RightGlovePath = "Assets/SteamVR/Prefabs/vr_glove_right_model_slim.prefab";
    const string RelaxedPosePath = "Assets/SteamVR/InteractionSystem/Poses/fallback_relaxed.asset";
    const string FistPosePath = "Assets/SteamVR/InteractionSystem/Poses/fallback_fist.asset";

    [Header("動作のタイミング")]
    [Tooltip("タイトルのチュートリアル画像1枚あたりの表示時間（秒）")]
    public float tutorialPageSeconds = 3f;
    [Tooltip("注文が出てから作り始めるまでの反応時間（秒）")]
    public Vector2 reactionDelay = new Vector2(0.6f, 1.4f);
    [Tooltip("リザルト画面を映し続ける時間（秒）")]
    public float resultHoldSeconds = 14f;

    [Header("Hands（見た目がずれる場合はPlay中にここを調整）")]
    [Tooltip("待機時の右手位置（頭基準、左手はXを反転）")]
    public Vector3 restOffset = new Vector3(0.2f, -0.38f, 0.38f);
    [Tooltip("手モデルの回転補正（右手基準、左手はY/Zを反転）")]
    public Vector3 handEulerOffset = Vector3.zero;
    [Tooltip("左手モデルの位置補正（手ローカル、Zマイナスで手前）")]
    public Vector3 leftHandOffset = new Vector3(0f, 0f, -0.1f);
    [Tooltip("右手モデルの位置補正（手ローカル、Xプラスで右）")]
    public Vector3 rightHandOffset = new Vector3(0.08f, 0f, 0f);
    [Tooltip("掴んだ物を保持する位置（手ローカル）")]
    public Vector3 gripOffset = new Vector3(0f, -0.03f, 0.06f);
    [Tooltip("掴みに行ける最大距離（頭から）")]
    public float maxReach = 0.95f;
    [Tooltip("肩の位置（頭基準、右肩。左肩はXを反転）")]
    public Vector3 shoulderOffset = new Vector3(0.17f, -0.2f, -0.03f);

    [Header("腕の物理設定")]
    [Tooltip("手が目標に追従するばねの強さ（小さいほど重く遅れる）")]
    public float armStiffness = 28f;
    [Tooltip("手の減衰比（1未満で止まるときに少し揺れる）")]
    public float armDamping = 0.72f;

    [Header("頭の動き")]
    [Tooltip("首振りの速さ倍率（大きいほど素早い）")]
    public float headSpeed = 1f;
    [Tooltip("狙いのブレ（度）")]
    public float aimError = 2.0f;
    [Tooltip("頭の揺れ（度）")]
    public float headSway = 0.8f;


    BotHand leftHand, rightHand;
    readonly Dictionary<int, float> orderSeenAt = new Dictionary<int, float>();
    readonly Dictionary<int, float> angrySeenAt = new Dictionary<int, float>();
    bool mistakeDone;

    Camera headCam;
    bool driveHead;
    float yaw, pitch, yawVel;
    // 視線を移すたびに始点と終点を記録し、動き出しと停止を滑らかにする。
    float shiftFromYaw, shiftFromPitch, shiftToYaw, shiftToPitch;
    float shiftStart, shiftDuration = 1f;
    Quaternion homeLocalRot;
    Vector3 homeLocalPos;
    float noiseSeed;
    // 投げるときの体重移動（ワールド座標のずれ）
    Vector3 leanTarget, leanCurrent, leanVel;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        if (!SessionState.GetBool(SessionKey, false)) return;

        var go = new GameObject("~AutoPlayBot");
        DontDestroyOnLoad(go);
        go.AddComponent<AutoPlayBot>();
    }

    void Awake()
    {
        noiseSeed = Random.value * 100f;
        var relaxed = AssetDatabase.LoadAssetAtPath<SteamVR_Skeleton_Pose>(RelaxedPosePath);
        var fist = AssetDatabase.LoadAssetAtPath<SteamVR_Skeleton_Pose>(FistPosePath);
        leftHand = BotHand.Create(this, LeftGlovePath, true, relaxed, fist);
        rightHand = BotHand.Create(this, RightGlovePath, false, relaxed, fist);
    }

    IEnumerator Start()
    {
        TitleManager title = null;
        while ((title = FindObjectOfType<TitleManager>()) == null) yield return null;
        Debug.Log("[AutoPlay] タイトル画面");
        yield return null;
        yield return PlayTitle(title);

        while (FindObjectOfType<GameTimer>() == null) yield return null;
        Debug.Log("[AutoPlay] メインゲーム開始");
        yield return null;
        BeginHead();
        yield return PlayMain();

        Debug.Log("[AutoPlay] リザルト画面");
        EndHead();
        yield return null;
        BeginHead();
        yield return PlayResult();

        Debug.Log("[AutoPlay] 完了。Playモードを終了します");
        EditorApplication.isPlaying = false;
    }

    // カメラを先に動かし、その姿勢を基準に両手と手に持った物の位置を更新する。

    void LateUpdate()
    {
        bool hasPlayer = FindAnyObjectByType<Valve.VR.InteractionSystem.Player>() != null && Camera.main != null;
        leftHand.SetVisible(hasPlayer);
        rightHand.SetVisible(hasPlayer);
        if (!hasPlayer) return;

        UpdateHead();
        leftHand.Tick();
        rightHand.Tick();
    }

    void BeginHead()
    {
        headCam = Camera.main;
        if (headCam == null) return;

        Transform t = headCam.transform;
        homeLocalRot = t.localRotation;
        homeLocalPos = t.localPosition;
        Vector3 e = t.eulerAngles;
        yaw = shiftFromYaw = shiftToYaw = e.y;
        pitch = shiftFromPitch = shiftToPitch = NormalizePitch(e.x);
        yawVel = 0f;
        shiftStart = Time.time - 10f;
        leanTarget = leanCurrent = leanVel = Vector3.zero;
        driveHead = true;
    }

    void EndHead()
    {
        driveHead = false;
        if (headCam != null)
        {
            headCam.transform.localRotation = homeLocalRot;
            headCam.transform.localPosition = homeLocalPos;
        }
        headCam = null;
    }

    /// <summary>
    /// 視線の移動と呼吸に合わせて録画用カメラを動かす。
    /// </summary>
    void UpdateHead()
    {
        if (!driveHead || headCam == null || headCam != Camera.main) return;

        float dt = Mathf.Max(Time.deltaTime, 0.0001f);
        float prevYaw = yaw;

        float shiftT = Mathf.Clamp01((Time.time - shiftStart) / shiftDuration);
        float s = Ease(shiftT);
        yaw = shiftFromYaw + Mathf.DeltaAngle(shiftFromYaw, shiftToYaw) * s;
        pitch = Mathf.Lerp(shiftFromPitch, shiftToPitch, s);
        yawVel = Mathf.Lerp(yawVel, Mathf.DeltaAngle(prevYaw, yaw) / dt, 0.5f);

        float tm = Time.time;
        float swayYaw = (Mathf.PerlinNoise(noiseSeed, tm * 0.35f) - 0.5f) * 2f * headSway;
        float swayPitch = (Mathf.PerlinNoise(noiseSeed + 7f, tm * 0.3f) - 0.5f) * 2f * headSway
                          + Mathf.Sin(tm * 1.6f) * 0.25f; // 呼吸
        float roll = (Mathf.PerlinNoise(noiseSeed + 13f, tm * 0.25f) - 0.5f) * 2f * headSway * 0.6f
                     - Mathf.Clamp(yawVel * 0.012f, -2.5f, 2.5f); // 首を振るとわずかに傾く

        Transform t = headCam.transform;
        t.rotation = Quaternion.Euler(pitch + swayPitch, yaw + swayYaw, roll);
        t.localPosition = homeLocalPos + new Vector3(
            (Mathf.PerlinNoise(noiseSeed + 21f, tm * 0.2f) - 0.5f) * 0.03f,
            Mathf.Sin(tm * 1.6f) * 0.004f,
            (Mathf.PerlinNoise(noiseSeed + 31f, tm * 0.2f) - 0.5f) * 0.03f);

        leanCurrent = Vector3.SmoothDamp(leanCurrent, leanTarget, ref leanVel, 0.12f, Mathf.Infinity, dt);
        t.position += leanCurrent;
    }

    /// <summary>注視点に小さなばらつきを加え、視線の移動量に応じて頭を回す。</summary>
    void LookAt(Vector3 point, float error = -1f)
    {
        if (headCam == null) return;
        if (error < 0f) error = aimError;

        Vector3 dir = point - headCam.transform.position;
        if (dir.sqrMagnitude < 0.0001f) return;

        Vector3 e = Quaternion.LookRotation(dir).eulerAngles;
        float goalYaw = e.y + Random.Range(-error, error);
        float goalPitch = Mathf.Clamp(NormalizePitch(e.x) + Random.Range(-error, error) * 0.6f, -60f, 70f);

        float dYaw = Mathf.DeltaAngle(yaw, goalYaw);
        float dPitch = goalPitch - pitch;
        float amplitude = new Vector2(dYaw, dPitch).magnitude;
        if (amplitude < 1.5f) return; // 目だけで見られる範囲なので頭は動かさない

        // 目だけで追える小さな移動では、頭の回転を抑える。
        float headShare = Mathf.Lerp(0.45f, 0.92f, Mathf.InverseLerp(4f, 35f, amplitude));

        shiftFromYaw = yaw;
        shiftFromPitch = pitch;
        shiftToYaw = yaw + dYaw * headShare;
        shiftToPitch = pitch + dPitch * headShare;
        // 頭が目線に遅れて動くよう、回転開始まで短い間を置く。
        shiftDuration = (0.24f + amplitude * 0.0058f) * Random.Range(0.9f, 1.12f) / Mathf.Max(0.1f, headSpeed);
        shiftStart = Time.time + Random.Range(0.03f, 0.07f);
    }

    static float NormalizePitch(float x) => x > 180f ? x - 360f : x;


    IEnumerator PlayTitle(TitleManager title)
    {
        BeginHead();

        TutorialSushi nextButton = null;
        foreach (var s in FindObjectsOfType<TutorialSushi>())
        {
            if (s.actionType == TutorialSushi.ActionType.Next) nextButton = s;
        }

        int pages = title.tutorialImages != null ? title.tutorialImages.Count : 1;
        for (int i = 0; i < pages && title != null; i++)
        {
            if (title.displayImage != null) LookAt(title.displayImage.transform.position, 3f);
            yield return Wait(tutorialPageSeconds * 0.5f);
            if (title.displayImage != null) LookAt(title.displayImage.transform.position + Random.insideUnitSphere * 0.3f, 1f);
            yield return Wait(tutorialPageSeconds * 0.5f);
            if (title == null) break;

            // 録画では寿司のボタンを掴む動きを再現してからページを送る。
            if (nextButton != null)
            {
                Vector3 p = nextButton.transform.position;
                LookAt(p);
                yield return Wait(0.3f);
                yield return GrabAt(rightHand, p);
                if (nextButton.grabSound != null)
                    AudioSource.PlayClipAtPoint(nextButton.grabSound, p);
                title.NextPage();
                yield return Wait(0.15f);
                rightHand.curlTarget = 0f;
                yield return rightHand.ReturnToRest(0.65f);
            }
            else
            {
                title.NextPage();
            }
        }

        EndHead();
    }


    IEnumerator PlayMain()
    {
        yield return Wait(1.2f);
        float nextGlance = Time.time + 1f;

        while (FindObjectOfType<ResultManager>() == null)
        {
            if (TryPickAngryTarget(out AngryCustomer angry))
            {
                yield return RunAction(ThrowWasabiAt(angry));
                yield return Wait(Random.Range(0.2f, 0.45f));
                continue;
            }

            if (TryPickOrderTarget(out CustomerOrderWithTimer customer, out SushiKind wanted))
            {
                // 最初の一皿だけ注文と違う寿司を投げ、配膳ミスの反応も映す。
                SushiKind kind = wanted;
                if (!mistakeDone)
                {
                    mistakeDone = true;
                    kind = PickOtherKind(wanted);
                }

                yield return RunAction(MakeAndThrowSushi(customer, kind));
                orderSeenAt[customer.GetInstanceID()] = Time.time + 1.0f - reactionDelay.x;
                yield return Wait(Random.Range(0.18f, 0.5f));
                continue;
            }

            // 手が空いているときは客席を見回す
            if (Time.time >= nextGlance)
            {
                var customers = FindObjectsOfType<CustomerOrderWithTimer>();
                if (customers.Length > 0)
                    LookAt(TargetPoint(customers[Random.Range(0, customers.Length)].gameObject), 4f);
                nextGlance = Time.time + Random.Range(1.2f, 2.8f);
            }
            yield return null;
        }
    }

    /// <summary>
    /// 制限時間を超えた場合やシーンが切り替わる場合は、進行中の動作を中断して手を戻す。
    /// </summary>
    IEnumerator RunAction(IEnumerator action)
    {
        bool done = false;
        IEnumerator Wrapped()
        {
            yield return action;
            done = true;
        }

        Coroutine running = StartCoroutine(Wrapped());
        float timeout = Time.time + 12f;
        while (!done && Time.time < timeout && FindObjectOfType<ResultManager>() == null && Camera.main != null)
            yield return null;

        if (!done)
        {
            StopCoroutine(running);
            leanTarget = Vector3.zero;
            foreach (var hand in new[] { leftHand, rightHand })
            {
                GameObject held = hand.held;
                hand.Release();
                if (held != null) Destroy(held);
                hand.curlTarget = 0f;
                StartCoroutine(hand.ReturnToRest(0.5f));
            }
        }
    }

    SushiKind PickOtherKind(SushiKind wanted)
    {
        var candidates = new List<SushiKind>();
        foreach (var source in FindObjectsOfType<FishSource>())
        {
            SushiKind? k = FishKindOf(source);
            if (k.HasValue && k.Value != wanted && !candidates.Contains(k.Value)) candidates.Add(k.Value);
        }
        return candidates.Count > 0 ? candidates[Random.Range(0, candidates.Count)] : wanted;
    }

    /// <summary>
    /// 手を開きながら目標の上から近づき、掴む直前に指を軽く曲げ、到着で握る。
    /// </summary>
    IEnumerator GrabAt(BotHand hand, Vector3 point)
    {
        hand.curlTarget = 0f;
        yield return hand.ReachTo(ReachPoint(point, hand), Random.Range(0.44f, 0.55f), fromAbove: true, lift: 0.05f,
            onProgress: s => { if (s > 0.7f) hand.curlTarget = 0.35f; });
        hand.curlTarget = 1f;
        yield return Wait(0.07f);
    }

    /// <summary>
    /// 左手で米、右手でネタを取り、両手で握って寿司にしてから客へ投げる。
    /// </summary>
    IEnumerator MakeAndThrowSushi(CustomerOrderWithTimer customer, SushiKind kind)
    {
        RiceContainer riceSource = Nearest(FindObjectsOfType<RiceContainer>());
        FishSource fishSource = null;
        foreach (var s in FindObjectsOfType<FishSource>())
        {
            if (FishKindOf(s) == kind) fishSource = s;
        }
        if (riceSource == null || riceSource.ricePrefab == null || fishSource == null || fishSource.fishPrefab == null)
        {
            Debug.LogWarning($"[AutoPlay] {kind} の材料が見つかりません");
            yield return Wait(1f);
            yield break;
        }

        LookAt(TargetPoint(customer.gameObject));
        yield return Wait(Random.Range(0.24f, 0.38f));

        Vector3 ricePos = SourcePoint(riceSource.gameObject);
        LookAt(ricePos);
        yield return Wait(0.1f);
        yield return GrabAt(leftHand, ricePos);
        GameObject rice = Instantiate(riceSource.ricePrefab, leftHand.GripPosition, leftHand.root.rotation);
        IgnoreCollisions(rice, riceSource.gameObject);
        if (riceSource.riceGrabSound != null) AudioSource.PlayClipAtPoint(riceSource.riceGrabSound, ricePos);
        leftHand.Hold(rice);
        StartCoroutine(leftHand.ReachTo(() => HoldPoint(true), 0.48f, lift: 0.06f));

        // 左手が戻り始めてから右手を伸ばす。
        yield return Wait(0.08f);
        Vector3 fishPos = SourcePoint(fishSource.gameObject);
        LookAt(fishPos);
        yield return Wait(0.08f);
        yield return GrabAt(rightHand, fishPos);
        GameObject fish = Instantiate(fishSource.fishPrefab, rightHand.GripPosition, rightHand.root.rotation);
        IgnoreCollisions(fish, fishSource.gameObject);
        if (fishSource.fishGrabSound != null) AudioSource.PlayClipAtPoint(fishSource.fishGrabSound, fishPos);
        rightHand.Hold(fish);

        LookAt(HoldPoint(false).Item1 - Camera.main.transform.right * 0.1f, 1f);
        StartCoroutine(leftHand.ReachTo(() => CombinePoint(true), 0.42f, lift: 0.02f));
        yield return rightHand.ReachTo(() => CombinePoint(false), 0.46f, lift: 0.06f);

        var riceComp = rice != null ? rice.GetComponent<GrabbableRice>() : null;
        var fishComp = fish != null ? fish.GetComponent<GrabbableFish>() : null;
        GameObject sushi = null;
        if (riceComp != null && fishComp != null)
        {
            var before = new HashSet<SushiThrowable>(FindObjectsOfType<SushiThrowable>());
            Vector3 mid = (leftHand.GripPosition + rightHand.GripPosition) * 0.5f;
            // 握ったときの演出と音を揃えるため、実際のゲームと同じ生成処理を呼ぶ。
            riceComp.MakeSushi(fishComp, mid);
            foreach (var s in FindObjectsOfType<SushiThrowable>())
            {
                if (!before.Contains(s)) sushi = s.gameObject;
            }
        }
        leftHand.Release();
        rightHand.Release();
        if (sushi == null)
        {
            if (rice != null) Destroy(rice);
            if (fish != null) Destroy(fish);
            leftHand.curlTarget = rightHand.curlTarget = 0f;
            StartCoroutine(leftHand.ReturnToRest(0.6f));
            yield return rightHand.ReturnToRest(0.6f);
            yield break;
        }

        // 投げる直前に寿司がプレイヤーと衝突して失速するのを防ぐ。
        IgnoreCollisions(sushi, null);
        rightHand.Hold(sushi);
        leftHand.curlTarget = 0f;
        StartCoroutine(leftHand.ReturnToRest(0.58f));
        yield return Wait(0.12f);

        yield return ThrowHeld(rightHand, () => customer != null ? TargetPoint(customer.gameObject) : (Vector3?)null, true);
    }

    IEnumerator ThrowWasabiAt(AngryCustomer angry)
    {
        WasabiContainer container = Nearest(FindObjectsOfType<WasabiContainer>());
        if (container == null || container.wasabiPrefab == null) yield break;

        LookAt(TargetPoint(angry.gameObject));
        yield return Wait(0.28f);

        Vector3 pos = SourcePoint(container.gameObject);
        LookAt(pos);
        yield return Wait(0.13f);
        yield return GrabAt(rightHand, pos);
        GameObject wasabi = Instantiate(container.wasabiPrefab, rightHand.GripPosition, rightHand.root.rotation);
        IgnoreCollisions(wasabi, container.gameObject);
        if (container.grabSound != null) AudioSource.PlayClipAtPoint(container.grabSound, pos);
        rightHand.Hold(wasabi);
        yield return rightHand.ReachTo(() => HoldPoint(false), 0.4f, lift: 0.055f);

        yield return ThrowHeld(rightHand, () => angry != null ? TargetPoint(angry.gameObject) : (Vector3?)null, false);
    }

    /// <summary>
    /// 肩を支点に振りかぶり、腕を振り下ろす途中で投げる。
    /// 手を離した後は、ゲーム本体の衝突処理で着弾を判定する。
    /// </summary>
    IEnumerator ThrowHeld(BotHand hand, Func<Vector3?> getTarget, bool isSushi)
    {
        Vector3? first = getTarget();
        if (first == null)
        {
            GameObject held = hand.held;
            hand.Release();
            if (held != null) Destroy(held);
            hand.curlTarget = 0f;
            yield return hand.ReturnToRest(0.6f);
            yield break;
        }

        LookAt(first.Value);
        yield return Wait(Random.Range(0.16f, 0.27f));

        Transform head = Camera.main.transform;
        Vector3 aim = getTarget() ?? first.Value;
        Vector3 f = aim - head.position;
        f.y = 0f;
        f = f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
        Vector3 r = Vector3.Cross(Vector3.up, f);
        float sideSign = hand.IsLeft ? -1f : 1f;

        Vector3 Shoulder() => head.position + r * (0.17f * sideSign) - Vector3.up * 0.2f;

        // 肩を中心に腕を回す。正面を0度、真上を90度とする。
        (Vector3, Quaternion) Arm(float deg, float radius, float side)
        {
            float a = deg * Mathf.Deg2Rad;
            Vector3 radial = f * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a);
            Vector3 tangent = -f * Mathf.Sin(a) + Vector3.up * Mathf.Cos(a);
            Vector3 p = Shoulder() + radial * radius + r * side;
            return (p, Quaternion.LookRotation(radial, tangent) * Quaternion.Euler(hand.EulerOffset));
        }

        // 今の手の位置を腕の角度・長さに換算して、そこから振りかぶる
        Vector3 v = hand.KinematicPosition - Shoulder();
        float th0 = Mathf.Atan2(Vector3.Dot(v, Vector3.up), Vector3.Dot(v, f)) * Mathf.Rad2Deg;
        float r0 = new Vector2(Vector3.Dot(v, f), Vector3.Dot(v, Vector3.up)).magnitude;
        float side0 = Vector3.Dot(v, r);
        Quaternion rot0 = hand.KinematicRotation;

        const float cockDeg = 145f, cockRadius = 0.28f, cockSide = 0.04f;
        const float endDeg = -55f, endRadius = 0.48f, endSide = -0.16f;

        // 振りかぶりに合わせて体重を後ろに移す。
        leanTarget = -f * 0.04f + Vector3.up * 0.01f;
        yield return hand.Play(s =>
        {
            (Vector3 p, Quaternion q) = Arm(Mathf.Lerp(th0, cockDeg, s), Mathf.Lerp(r0, cockRadius, s), Mathf.Lerp(side0, cockSide * sideSign, s));
            return (p, Quaternion.Slerp(rot0, q, Ease(Mathf.Min(1f, s * 1.3f))));
        }, Random.Range(0.29f, 0.35f), () => Arm(cockDeg, cockRadius, cockSide * sideSign));

        yield return Wait(Random.Range(0.035f, 0.075f));

        // 腕を伸ばしながら振り下ろし、頭より少し前で手を離す。
        leanTarget = f * 0.07f - Vector3.up * 0.02f;
        bool released = false;
        yield return hand.Play(s =>
        {
            float radius = Mathf.Lerp(cockRadius, endRadius, s) + 0.12f * Mathf.Sin(s * Mathf.PI);
            float side = Mathf.Lerp(cockSide, endSide, s * s) * sideSign;
            return Arm(Mathf.Lerp(cockDeg, endDeg, s), radius, side);
        }, Random.Range(0.24f, 0.29f), () => Arm(endDeg, endRadius, endSide * sideSign),
        ease: t => Ease(Mathf.Pow(t, 1.4f)),
        onProgress: s =>
        {
            if (released || s < 0.62f) return;
            released = true;
            Launch(hand, getTarget() ?? aim, isSushi);
        });
        if (!released) Launch(hand, getTarget() ?? aim, isSushi);

        // 投げた物を目で追い、手を待機位置に戻す。
        LookAt(aim, 1.5f);
        hand.curlTarget = 0f;
        yield return Wait(0.1f);
        leanTarget = Vector3.zero;
        yield return hand.ReturnToRest(0.55f);
    }

    void Launch(BotHand hand, Vector3 target, bool isSushi)
    {
        GameObject obj = hand.held;
        hand.Release();
        hand.curlTarget = 0.15f;
        if (obj == null) return;

        var rb = obj.GetComponent<Rigidbody>();
        if (rb == null) return;
        rb.isKinematic = false;

        // 寿司は直線に近い軌道、わさびは山なりの軌道になるよう飛行時間を変える。
        Vector3 start = obj.transform.position;
        float dist = Vector3.Distance(start, target);
        float flight = isSushi
            ? Mathf.Clamp(dist / 7.5f, 0.3f, 0.65f)
            : Mathf.Clamp(dist / 4.5f, 0.5f, 1.05f);
        Vector3 velocity = (target - start) / flight - 0.5f * Physics.gravity * flight;
        Vector3 angularVelocity = Random.insideUnitSphere * 5f;

        var sushi = isSushi ? obj.GetComponent<SushiThrowable>() : null;
        if (sushi != null)
        {
            sushi.Launch(velocity, angularVelocity);
        }
        else
        {
            rb.velocity = velocity;
            rb.angularVelocity = angularVelocity;
        }

        Destroy(obj, 8f);
    }

    bool TryPickAngryTarget(out AngryCustomer target)
    {
        target = null;
        foreach (var a in FindObjectsOfType<AngryCustomer>())
        {
            int id = a.GetInstanceID();
            if (!angrySeenAt.TryGetValue(id, out float seen))
            {
                // クレーマーの登場と撃退を両方映すため、登場直後は待つ。
                angrySeenAt[id] = Time.time;
                continue;
            }
            if (Time.time - seen >= 4f)
            {
                angrySeenAt[id] = Time.time; // 外れた場合は数秒後に再挑戦
                target = a;
                return true;
            }
        }
        return false;
    }

    bool TryPickOrderTarget(out CustomerOrderWithTimer target, out SushiKind wanted)
    {
        target = null;
        wanted = default;
        float oldest = float.MaxValue;

        foreach (var c in FindObjectsOfType<CustomerOrderWithTimer>())
        {
            int id = c.GetInstanceID();
            if (!TryGetWantedKind(c, out SushiKind kind))
            {
                orderSeenAt.Remove(id);
                continue;
            }

            if (!orderSeenAt.TryGetValue(id, out float seen))
            {
                orderSeenAt[id] = seen = Time.time + Random.Range(0f, reactionDelay.y - reactionDelay.x);
            }

            if (Time.time - seen >= reactionDelay.x && seen < oldest)
            {
                oldest = seen;
                target = c;
                wanted = kind;
            }
        }
        return target != null;
    }


    IEnumerator PlayResult()
    {
        float end = Time.time + resultHoldSeconds;
        while (Time.time < end)
        {
            // スコア・ランク・統計・リプレイなど、画面に出ているUIを順不同で眺める
            List<Transform> spots = FindVisibleUi();
            if (spots.Count > 0) LookAt(spots[Random.Range(0, spots.Count)].position, 1.5f);
            yield return Wait(Random.Range(1.2f, 2.5f));
        }
        EndHead();
    }


    static IEnumerator Wait(float seconds)
    {
        yield return new WaitForSeconds(seconds * Random.Range(0.9f, 1.12f));
    }

    // 始点と終点で速度・加速度がゼロになる曲線で手を動かす。
    static float Ease(float t) => t * t * t * (10f + t * (-15f + 6f * t));

    static SushiKind? FishKindOf(FishSource source)
    {
        string name = source.fishTypeName;
        if (source.fishPrefab != null)
        {
            var ft = source.fishPrefab.GetComponent<FishType>();
            var gf = source.fishPrefab.GetComponent<GrabbableFish>();
            if (ft != null) name = ft.GetFishType();
            else if (gf != null) name = gf.fishType;
        }
        return Enum.TryParse(name, out SushiKind k) ? k : (SushiKind?)null;
    }

    static bool TryGetWantedKind(CustomerOrderWithTimer customer, out SushiKind kind)
    {
        kind = customer.IsOrdering ? customer.OrderedKind : default;
        return customer.IsOrdering;
    }

    static List<Transform> FindVisibleUi()
    {
        var spots = new List<Transform>();
        foreach (var text in FindObjectsOfType<TMPro.TMP_Text>()) spots.Add(text.transform);
        foreach (var image in FindObjectsOfType<UnityEngine.UI.RawImage>()) spots.Add(image.transform);
        foreach (var image in FindObjectsOfType<UnityEngine.UI.Image>()) spots.Add(image.transform);
        return spots;
    }

    static T Nearest<T>(T[] items) where T : Component
    {
        Camera cam = Camera.main;
        T best = null;
        float bestDist = float.MaxValue;
        foreach (var item in items)
        {
            float d = cam != null ? Vector3.Distance(cam.transform.position, item.transform.position) : 0f;
            if (d < bestDist) { bestDist = d; best = item; }
        }
        return best;
    }

    static Vector3 TargetPoint(GameObject target)
    {
        var col = target.GetComponentInChildren<Collider>();
        return col != null ? col.bounds.center : target.transform.position + Vector3.up * 1.0f;
    }

    /// <summary>材料置き場のうち、プレイヤーから最も近い表面の点（手を伸ばす先）。</summary>
    static Vector3 SourcePoint(GameObject source)
    {
        var col = source.GetComponentInChildren<Collider>();
        Camera cam = Camera.main;
        if (col == null || cam == null) return source.transform.position;
        return col.ClosestPoint(cam.transform.position) + Vector3.up * 0.02f;
    }

    /// <summary>届かない位置は腕の長さで止め、上から掴みに行く手の向きを返す。</summary>
    Func<(Vector3, Quaternion)> ReachPoint(Vector3 point, BotHand hand)
    {
        return () =>
        {
            Transform head = Camera.main.transform;
            Vector3 d = point - head.position;
            Vector3 p = d.magnitude > maxReach ? head.position + d.normalized * maxReach : point;
            Vector3 flat = new Vector3(d.x, 0f, d.z);
            if (flat.sqrMagnitude < 0.0001f) flat = head.forward;
            Quaternion rot = Quaternion.LookRotation(flat.normalized - Vector3.up * 0.8f, Vector3.up);
            return (p, rot * Quaternion.Euler(hand.EulerOffset));
        };
    }

    /// <summary>材料を持って胸の前で構える位置。</summary>
    (Vector3, Quaternion) HoldPoint(bool left)
    {
        Transform head = Camera.main.transform;
        Quaternion body = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
        Vector3 p = head.position + body * new Vector3(left ? -0.14f : 0.14f, -0.3f, 0.35f);
        BotHand h = left ? leftHand : rightHand;
        return (p, body * Quaternion.Euler(20f, left ? 15f : -15f, 0f) * Quaternion.Euler(h.EulerOffset));
    }

    /// <summary>両手を合わせて寿司を握る位置。</summary>
    (Vector3, Quaternion) CombinePoint(bool left)
    {
        Transform head = Camera.main.transform;
        Quaternion body = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
        Vector3 p = head.position + body * new Vector3(left ? -0.035f : 0.035f, left ? -0.3f : -0.26f, 0.36f);
        BotHand h = left ? leftHand : rightHand;
        return (p, body * Quaternion.Euler(left ? 5f : 25f, left ? 40f : -40f, 0f) * Quaternion.Euler(h.EulerOffset));
    }

    static void IgnoreCollisions(GameObject obj, GameObject other)
    {
        var own = obj.GetComponentsInChildren<Collider>();
        if (other != null)
        {
            foreach (var oc in other.GetComponentsInChildren<Collider>())
            {
                foreach (var c in own) Physics.IgnoreCollision(c, oc);
            }
        }

        var player = FindAnyObjectByType<Valve.VR.InteractionSystem.Player>();
        if (player == null) return;
        foreach (var pc in player.GetComponentsInChildren<Collider>())
        {
            foreach (var c in own) Physics.IgnoreCollision(c, pc);
        }
    }


    /// <summary>
    /// 肩を基準に決めた目標姿勢にばねで追従させ、停止時に腕の慣性を残す。
    /// </summary>
    class BotHand
    {
        public Transform root;
        public GameObject held;
        public float curlTarget;

        AutoPlayBot bot;
        bool isLeft;
        Transform model;
        Transform[] bones;
        SteamVR_Skeleton_Pose_Hand relaxed, fist;
        float curl;
        Renderer[] renderers;
        bool visible = true;

        // 軌道（再生中の動作）と、動作終了後に留まる姿勢
        Func<float, (Vector3, Quaternion)> path;
        Func<float, float> pathEase;
        Action<float> pathProgress;
        float pathT, pathDuration;
        int moveId;
        Func<(Vector3, Quaternion)> anchor;

        // ばね追従の状態
        Vector3 kinPos, springPos, springVel;
        Quaternion kinRot = Quaternion.identity, springRot = Quaternion.identity;
        bool springReady;
        Quaternion heldLocalRot;

        public bool IsLeft => isLeft;
        public Vector3 KinematicPosition => kinPos;
        public Quaternion KinematicRotation => kinRot;

        public Vector3 EulerOffset => isLeft
            ? new Vector3(bot.handEulerOffset.x, -bot.handEulerOffset.y, -bot.handEulerOffset.z)
            : bot.handEulerOffset;

        public Vector3 GripPosition => (model != null ? model : root).TransformPoint(isLeft
            ? new Vector3(-bot.gripOffset.x, bot.gripOffset.y, bot.gripOffset.z)
            : bot.gripOffset);

        public static BotHand Create(AutoPlayBot bot, string prefabPath, bool isLeft,
            SteamVR_Skeleton_Pose relaxedPose, SteamVR_Skeleton_Pose fistPose)
        {
            var hand = new BotHand { bot = bot, isLeft = isLeft };

            // 実機入力が届かないので、骨格の自動更新を止め、録画用の手の姿勢を適用する。
            var holder = new GameObject(isLeft ? "~BotHand L" : "~BotHand R");
            holder.transform.SetParent(bot.transform, false);
            holder.SetActive(false);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab != null)
            {
                GameObject model = Instantiate(prefab, holder.transform);
                hand.model = model.transform;
                var skeleton = model.GetComponentInChildren<SteamVR_Behaviour_Skeleton>(true);
                Transform skeletonRoot = skeleton != null && skeleton.skeletonRoot != null ? skeleton.skeletonRoot : model.transform;
                hand.bones = skeletonRoot.GetComponentsInChildren<Transform>(true);
                foreach (var s in model.GetComponentsInChildren<SteamVR_Behaviour_Skeleton>(true)) DestroyImmediate(s);
                foreach (var p in model.GetComponentsInChildren<SteamVR_Skeleton_Poser>(true)) DestroyImmediate(p);
                hand.renderers = model.GetComponentsInChildren<Renderer>(true);
            }
            else
            {
                Debug.LogWarning($"[AutoPlay] 手モデルが見つかりません: {prefabPath}");
                hand.renderers = new Renderer[0];
            }

            var source = isLeft ? SteamVR_Input_Sources.LeftHand : SteamVR_Input_Sources.RightHand;
            hand.relaxed = relaxedPose != null ? relaxedPose.GetHand(source) : null;
            hand.fist = fistPose != null ? fistPose.GetHand(source) : null;

            hand.root = holder.transform;
            hand.anchor = hand.RestPose;
            holder.SetActive(true);
            return hand;
        }

        public void SetVisible(bool state)
        {
            if (visible == state) return;
            visible = state;
            foreach (var r in renderers) if (r != null) r.enabled = state;
            if (state) springReady = false; // 再表示時は目標位置へ即座に合わせる
        }

        Vector3 Shoulder()
        {
            Transform head = Camera.main.transform;
            Quaternion body = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
            Vector3 o = bot.shoulderOffset;
            if (isLeft) o.x = -o.x;
            return head.position + body * o;
        }

        public (Vector3, Quaternion) RestPose()
        {
            Transform head = Camera.main.transform;
            Quaternion body = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
            Vector3 o = bot.restOffset;
            if (isLeft) o.x = -o.x;

            // 待機中も手が完全には静止しないよう、わずかに揺らす
            float t = Time.time * 0.5f + (isLeft ? 10f : 0f);
            Vector3 sway = new Vector3(Mathf.PerlinNoise(t, 1f) - 0.5f, Mathf.PerlinNoise(t, 2f) - 0.5f, Mathf.PerlinNoise(t, 3f) - 0.5f) * 0.03f;
            return (head.position + body * (o + sway), body * Quaternion.Euler(25f, isLeft ? 10f : -10f, 0f) * Quaternion.Euler(EulerOffset));
        }

        /// <summary>進捗に応じた位置と回転を返す関数で、一連の動作を再生する。</summary>
        public IEnumerator Play(Func<float, (Vector3, Quaternion)> newPath, float duration,
            Func<(Vector3, Quaternion)> endAnchor, Func<float, float> ease = null, Action<float> onProgress = null)
        {
            int id = ++moveId;
            path = newPath;
            pathEase = ease ?? (Func<float, float>)Ease;
            pathProgress = onProgress;
            pathT = 0f;
            pathDuration = Mathf.Max(0.01f, duration);
            anchor = endAnchor;

            while (path != null && id == moveId) yield return null;
        }

        /// <summary>
        /// 肩を中心に弧を描いて手を伸ばす。上から掴む場合は到着前に手を下ろす。
        /// 手首を少し先に回して、掴む前に向きを合わせる。
        /// </summary>
        public IEnumerator ReachTo(Func<(Vector3, Quaternion)> target, float duration,
            bool fromAbove = false, float lift = 0.05f, Action<float> onProgress = null)
        {
            Vector3 startPos = kinPos;
            Quaternion startRot = kinRot;
            float dur = duration * Random.Range(0.92f, 1.1f);

            return Play(s =>
            {
                (Vector3 endPos, Quaternion endRot) = target();
                Vector3 shoulder = Shoulder();

                // 肩からの方向と距離を補間して、腕が円弧を描くようにする。
                Vector3 p = shoulder + Vector3.Slerp(startPos - shoulder, endPos - shoulder, s);
                p += Vector3.up * lift * Mathf.Sin(s * Mathf.PI);
                if (fromAbove)
                {
                    float approach = s < 0.7f ? Mathf.SmoothStep(0f, 1f, s / 0.7f) : 1f - Mathf.SmoothStep(0f, 1f, (s - 0.7f) / 0.3f);
                    p += Vector3.up * 0.07f * approach;
                }

                Quaternion q = Quaternion.Slerp(startRot, endRot, Ease(Mathf.Min(1f, s * 1.25f)));
                return (p, q);
            }, dur, target, null, onProgress);
        }

        public IEnumerator ReturnToRest(float duration) => ReachTo(RestPose, duration, lift: 0.03f);

        public void Hold(GameObject obj)
        {
            held = obj;
            if (obj == null) return;

            var rb = obj.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.interpolation = RigidbodyInterpolation.None;
            }
            heldLocalRot = Quaternion.Inverse(root.rotation) * obj.transform.rotation;
            obj.transform.position = GripPosition;
        }

        public void Release() => held = null;

        public void Tick()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);

            if (path != null)
            {
                pathT = Mathf.Min(1f, pathT + dt / pathDuration);
                float s = pathEase(pathT);
                (kinPos, kinRot) = path(s);
                pathProgress?.Invoke(s);
                if (pathT >= 1f) path = null;
            }
            else
            {
                (kinPos, kinRot) = anchor();
            }

            if (!springReady)
            {
                springPos = kinPos;
                springRot = kinRot;
                springVel = Vector3.zero;
                springReady = true;
            }
            // フレーム間隔が変わってもばねの計算が安定するよう、速度を陰的に積分する。
            float w = bot.armStiffness;
            float c = 2f * bot.armDamping * w;
            springVel = (springVel + dt * w * w * (kinPos - springPos)) / (1f + dt * c + dt * dt * w * w);
            springPos += springVel * dt;
            if (float.IsNaN(springPos.x) || float.IsNaN(springVel.x))
            {
                springPos = kinPos;
                springVel = Vector3.zero;
            }
            springRot = Quaternion.Slerp(springRot, kinRot, 1f - Mathf.Exp(-18f * dt));

            root.position = springPos;
            root.rotation = springRot;

            // 再生中に調整した手モデルの位置を、次のフレームで反映する。
            if (model != null) model.localPosition = isLeft ? bot.leftHandOffset : bot.rightHandOffset;

            curl = Mathf.MoveTowards(curl, curlTarget, dt * 6f);
            ApplyPose();

            if (held != null)
            {
                held.transform.position = GripPosition;
                held.transform.rotation = root.rotation * heldLocalRot;
            }
        }

        void ApplyPose()
        {
            if (bones == null || relaxed == null || fist == null) return;
            int n = Mathf.Min(bones.Length, relaxed.bonePositions.Length, fist.bonePositions.Length);
            for (int i = 0; i < n; i++)
            {
                bones[i].localPosition = Vector3.Lerp(relaxed.bonePositions[i], fist.bonePositions[i], curl);
                bones[i].localRotation = Quaternion.Slerp(relaxed.boneRotations[i], fist.boneRotations[i], curl);
            }
        }
    }
}
#endif
