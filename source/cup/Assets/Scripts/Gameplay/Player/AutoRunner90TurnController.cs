using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class AutoRunner90TurnController : MonoBehaviour
{
    [Header("移動設定")]
    public float forwardSpeed = 4.0f;

    [Header("旋回設定")]
    public float turnAngle = 90f;
    public float turnDuration = 0.25f;
    [Tooltip("旋回を開始してから次のA/D入力を受け付けるまでの時間（秒）。この間の入力は捨て、待ち時間も延長しない")]
    public float turnCooldown = 0.5f;

    [Header("参照")]
    public WaterSystem waterSystem;
    [Tooltip("旋回位置を合わせる経路。設定すると交差点で、未設定なら任意の位置で旋回できる。")]
    public ChoiceRouteAssist routeAssist;

    private bool isTurning = false;
    private Quaternion targetRotation;
    private float remainingYaw;
    private Coroutine turnRoutine;
    private bool isActive = false;
    private CharacterController controller;
    // クールダウンは入力時ではなく、実際に旋回を始めた時点から数える。
    private float lastTurnStartTime = float.NegativeInfinity;

    // 足音とカップの上下動に使う、水平面での実移動距離（m）。
    public float DistanceTraveled { get; private set; }

    // 給水時の一時停止。解除しても終了済みのゲームは再開しない。
    private bool isHeld = false;
    public bool IsHeld => isHeld;
    // 給水で止まっている間の A/D を受け取る。未設定なら従来どおり捨てる。
    [System.NonSerialized] public System.Action<float> heldTurnInput;

    // 人やカートに押し当たって横滑りするのを防ぐ。停止中も旋回はできる。
    public System.Func<bool> forwardBlocker;
    public bool ForwardBlocked => forwardBlocker != null && forwardBlocker();
    public bool IsTurning => isTurning;
    public float TurnCooldownRemaining => Mathf.Max(0f, lastTurnStartTime + turnCooldown - Time.time);

    public Vector3 TargetForward => isTurning ? targetRotation * Vector3.forward : transform.forward;

    public void ReportExternalDistance(float meters)
    {
        if (meters > 0f) DistanceTraveled += meters;
    }

    void Start()
    {
        controller = GetComponent<CharacterController>();
        if (routeAssist != null) routeAssist.Bind(this, controller);
    }

    void Update()
    {
        // 旋回が中断されても、制限時間後に目標方向で前進を再開する。
        if (isTurning && Time.time - lastTurnStartTime > turnDuration + 0.5f)
        {
            if (turnRoutine != null) StopCoroutine(turnRoutine);
            transform.rotation = targetRotation;
            remainingYaw = 0f;
            isTurning = false;
            turnRoutine = null;
        }
        if (!isActive || Time.timeScale <= 0f || controller == null) return;
        if (isHeld)
        {
            if (heldTurnInput != null) CheckTurnInput();
            return;
        }

        if (!ForwardBlocked && (routeAssist == null || routeAssist.CanAdvance(isTurning))) MoveForward();

        // 衝突によって終了したフレームは旋回を受け付けない。
        if (!isActive || isHeld) return;
        if (routeAssist != null)
        {
            routeAssist.Tick();
            if (!isActive || isHeld) return;
        }
        CheckTurnInput();
    }

    void MoveForward()
    {
        // 1フレームの時間が長くても、必ず止まる交点を通り越さない。
        float distance = forwardSpeed * Time.deltaTime;
        if (routeAssist != null) distance = routeAssist.LimitAdvance(distance);

        // 床との接触を保つため、前進に下向きの速度を加える。
        Vector3 before = transform.position;
        controller.Move(transform.forward * distance + Vector3.down * (2f * Time.deltaTime));

        Vector3 displacement = transform.position - before;
        displacement.y = 0f;
        DistanceTraveled += displacement.magnitude;
    }

    void CheckTurnInput()
    {
        if (Input.GetKeyDown(KeyCode.A))
        {
            RequestTurn(-turnAngle);
        }
        else if (Input.GetKeyDown(KeyCode.D))
        {
            RequestTurn(turnAngle);
        }
    }

    public void RequestTurn(float angle)
    {
        if (!isActive) return;
        if (isHeld)
        {
            heldTurnInput?.Invoke(angle);
            return;
        }
        if (TurnCooldownRemaining > 0f) return;
        if (routeAssist != null) routeAssist.RequestTurn(angle);
        else StartTurn(angle);
    }

    public void BeginRouteTurn(float angle)
    {
        if (!isActive || isHeld) return;
        StartTurn(angle);
    }

    void StartTurn(float angle)
    {
        if (waterSystem != null)
        {
            waterSystem.OnTurn();
        }

        // 旋回コストで水が尽きた場合は回転しない。
        if (!isActive || isHeld) return;

        lastTurnStartTime = Time.time;

        if (!isTurning)
        {
            targetRotation = transform.rotation;
            remainingYaw = 0f;
        }
        targetRotation *= Quaternion.Euler(0f, angle, 0f);
        remainingYaw += angle;

        if (turnRoutine != null) StopCoroutine(turnRoutine);
        turnRoutine = StartCoroutine(Turn());
    }

    IEnumerator Turn()
    {
        isTurning = true;

        Quaternion startRotation = transform.rotation;
        float totalYaw = remainingYaw;

        float timer = 0f;

        while (timer < turnDuration)
        {
            timer += Time.deltaTime;
            float t = Mathf.Min(timer / turnDuration, 1f);

            // 連続入力で合計が180度になっても、入力した向きに回す。
            transform.rotation = startRotation * Quaternion.Euler(0f, totalYaw * t, 0f);
            remainingYaw = totalYaw * (1f - t);

            yield return null;
        }

        transform.rotation = targetRotation;
        isTurning = false;
        turnRoutine = null;
    }

    public void SetActive(bool active)
    {
        isActive = active;
        if (!active)
        {
            StopAllCoroutines();
            turnRoutine = null;
            isTurning = false;
            lastTurnStartTime = float.NegativeInfinity;
            if (routeAssist != null) routeAssist.ClearState();
        }
    }

    // 給水中も、開始済みの旋回は最後まで続ける。
    public void SetHeld(bool held)
    {
        isHeld = held;
    }
}
