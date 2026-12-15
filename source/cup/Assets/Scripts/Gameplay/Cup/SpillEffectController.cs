using UnityEngine;
using UnityEngine.UI;

// 水がこぼれる位置に粒子を出し、画面とデバイスに状態を知らせる。水量の更新は WaterSystem が担う。
public class SpillEffectController : MonoBehaviour
{
    [Header("参照")]
    public CupCorrectionJudge judge;
    public CupDisturbanceSystem disturbance;
    public GameStateManager gameStateManager;
    public UIManager uiManager;
    [Tooltip("流出時に水しぶきを発生させるための参照。")]
    public WaterSystem waterSystem;
    public Text spillNoticeText;
    [Tooltip("傾きや歩行時の揺れに追従する、カップの縁の中心位置。")]
    public Transform rimAnchor;
    public Transform cup;

    [Header("しずくの発生位置")]
    [Tooltip("カップの口の半径（ワールド座標）。低くなった側の縁からしずくが出る。")]
    public float rimRadius = 0.05f;
    [Tooltip("しずくが出始める傾斜角（度）。0以下ならゲーム判定のしきい値に合わせる。")]
    public float spillStartAngle = -1f;
    [Tooltip("しずくの発生頻度が最大になる傾斜角（度）。")]
    public float maxSpillAngle = 45f;

    [Header("水しぶきの発生")]
    public float minEmissionRate = 12f;
    public float maxEmissionRate = 70f;
    [Tooltip("立て直しに失敗した瞬間に出す粒子の数。")]
    public int failBurstCount = 60;
    [Tooltip("水しぶきの粒子数を求めるときに、揺れの角度に掛ける倍率。")]
    public float shakeBurstScale = 2.5f;

    [Header("警告表示")]
    [Tooltip("水がこぼれている間、警告文の表示と非表示を切り替える間隔（秒）。")]
    public float noticeBlinkInterval = 0.35f;

    static readonly Color DropletColor = new Color(0.35f, 0.62f, 1f, 0.9f);

    ParticleSystem spillParticles;
    ParticleSystem.EmissionModule emission;
    bool noticeVisible;
    float noticeShownTime;

    // 画面上の警告が点滅で消えている間も、実機の警告を更新する。
    const float LedWarningRefreshSeconds = .4f;
    const float LedVerdictSeconds = .85f;
    HapticFeedbackController feedback;
    AtomUdpBridge litBridge;
    float nextLedWarningAt;
    float ledVerdictUntil = float.NegativeInfinity;
    bool terminalFailLed;
    AtomUdpBridge.ChallengeLed ledVerdict;
    float ledVerdictRetryAt = float.PositiveInfinity;
    string ledVerdictPeer;

    WaterSystem boundWater;
    CupCorrectionJudge boundJudge;

    void OnEnable() => Rebind();
    void OnDisable() => Unbind();

    public void Rebind()
    {
        Unbind();
        feedback = GetComponent<HapticFeedbackController>();
        boundWater = waterSystem;
        boundJudge = judge;
        if (boundWater != null) boundWater.OnShakePulse += OnWaterShakePulse;
        if (boundJudge != null)
        {
            boundJudge.OnCorrectionFailed += PlayFailBurst;
            boundJudge.OnCorrectionFailed += ShowFailedLed;
            boundJudge.OnCorrectionSuccess += ShowSuccessLed;
        }
    }

    void Unbind()
    {
        if (boundWater != null) boundWater.OnShakePulse -= OnWaterShakePulse;
        if (boundJudge != null)
        {
            boundJudge.OnCorrectionFailed -= PlayFailBurst;
            boundJudge.OnCorrectionFailed -= ShowFailedLed;
            boundJudge.OnCorrectionSuccess -= ShowSuccessLed;
        }
        ClearChallengeLeds();
        feedback = null;
        boundWater = null;
        boundJudge = null;
    }

    void Start()
    {
        if (spillStartAngle <= 0f)
        {
            if (judge != null && judge.balance != null) spillStartAngle = judge.balance.strongTiltThreshold;
            else spillStartAngle = 20f;
        }

        BuildParticleSystem();
    }

    void LateUpdate()
    {
        if (spillParticles == null || judge == null || rimAnchor == null)
        {
            TickChallengeLeds(false);
            return;
        }

        bool playing = gameStateManager == null || gameStateManager.State == GamePlayState.Playing;
        float tiltMagnitude = judge.CurrentCupTilt.magnitude;
        bool spilling = playing && tiltMagnitude >= spillStartAngle;

        // 回転後の縁に粒子を合わせるため、カップの姿勢更新を待つ。
        PositionAtLowRimPoint();

        float rate = 0f;
        if (spilling)
        {
            float t = Mathf.InverseLerp(spillStartAngle, maxSpillAngle, tiltMagnitude);
            rate = Mathf.Lerp(minEmissionRate, maxEmissionRate, t);
        }
        emission.rateOverTime = rate;

        if (spilling != noticeVisible)
        {
            noticeVisible = spilling;
            noticeShownTime = Time.time;
            if (uiManager != null) uiManager.SetSpillNotice(spillNoticeText, spilling);
        }

        // 表示開始時を点滅の起点にして、最初の半周期は文字を見せる。
        if (noticeVisible && spillNoticeText != null)
        {
            float halfPeriod = Mathf.Max(0.05f, noticeBlinkInterval);
            spillNoticeText.enabled = Mathf.Repeat(Time.time - noticeShownTime, halfPeriod * 2f) < halfPeriod;
        }
        TickChallengeLeds(noticeVisible && spillNoticeText != null && spillNoticeText.gameObject.activeInHierarchy);
    }

    void ShowFailedLed() => ShowChallengeVerdict(false);
    void ShowSuccessLed() => ShowChallengeVerdict(true);

    void ShowChallengeVerdict(bool success)
    {
        if (!isActiveAndEnabled || disturbance == null || !disturbance.IsActive || gameStateManager == null)
            return;
        // 失敗通知の直前に、ペナルティの減算でゲームオーバーになる場合がある。
        bool terminalFail = !success && gameStateManager.State == GamePlayState.GameOver;
        if (!terminalFail && (gameStateManager.State != GamePlayState.Playing || Time.timeScale <= 0f)) return;
        var target = feedback != null ? feedback.atomBridge : null;
        if (target != litBridge) ClearChallengeLeds();
        if (target == null || !target.SupportsChallengeLeds) return;
        litBridge = target;
        ledVerdict = success ? AtomUdpBridge.ChallengeLed.Success : AtomUdpBridge.ChallengeLed.Fail;
        target.TrySendChallengeLed(ledVerdict);
        ledVerdictPeer = target.AtomIp;
        ledVerdictRetryAt = Time.unscaledTime + .10f;
        ledVerdictUntil = Time.unscaledTime + LedVerdictSeconds;
        terminalFailLed = terminalFail;
    }

    void TickChallengeLeds(bool warningVisible)
    {
        var target = feedback != null ? feedback.atomBridge : null;
        if (target != litBridge && litBridge != null) ClearChallengeLeds();
        if (target == null || !target.SupportsChallengeLeds) { ClearChallengeLeds(); return; }

        float now = Time.unscaledTime;
        bool playing = gameStateManager != null && gameStateManager.State == GamePlayState.Playing && Time.timeScale > 0f;
        bool holdTerminalFail = terminalFailLed && gameStateManager != null &&
            gameStateManager.State == GamePlayState.GameOver && now < ledVerdictUntil;
        if (!playing && !holdTerminalFail) { ClearChallengeLeds(); return; }
        // 判定通知の取りこぼしに備え、短時間に一度だけ再送する。
        if (now < ledVerdictUntil)
        {
            if (now >= ledVerdictRetryAt)
            {
                if (now <= ledVerdictRetryAt + .15f && target.AtomIp == ledVerdictPeer)
                    target.TrySendChallengeLed(ledVerdict);
                ledVerdictRetryAt = float.PositiveInfinity;
            }
            return;
        }
        if (!warningVisible || disturbance == null || !disturbance.IsActive) { ClearChallengeLeds(); return; }
        if (litBridge != null && now < nextLedWarningAt) return;
        if (target.TrySendChallengeLed(AtomUdpBridge.ChallengeLed.Warning))
        {
            litBridge = target;
            nextLedWarningAt = now + LedWarningRefreshSeconds;
        }
    }

    void ClearChallengeLeds()
    {
        if (litBridge != null) litBridge.TrySendChallengeLed(AtomUdpBridge.ChallengeLed.Off);
        litBridge = null;
        ledVerdictUntil = float.NegativeInfinity;
        nextLedWarningAt = 0f;
        terminalFailLed = false;
        ledVerdictRetryAt = float.PositiveInfinity;
        ledVerdictPeer = null;
    }

    public void OnWaterShakePulse(float pulseDegrees)
    {
        if (spillParticles == null) return;
        PositionAtLowRimPoint();
        spillParticles.Emit(Mathf.Clamp(Mathf.RoundToInt(pulseDegrees * shakeBurstScale), 4, 80));
    }

    public void PlayFailBurst()
    {
        if (spillParticles == null) return;
        PositionAtLowRimPoint();
        spillParticles.Emit(failBurstCount);
    }

    // カップの最も低い縁から放出する。水平時は前側を選ぶ。
    void PositionAtLowRimPoint()
    {
        Vector3 up = cup != null ? cup.up : Vector3.up;
        Vector3 lean = new Vector3(up.x, 0f, up.z);
        Vector3 lowDir = lean.sqrMagnitude > 0.0001f
            ? lean.normalized
            : (cup != null ? cup.forward : Vector3.forward);

        spillParticles.transform.position = rimAnchor.position + lowDir * rimRadius;
        // コーンの放出軸は前方なので、外向きかつ下向きに合わせる。
        spillParticles.transform.rotation = Quaternion.LookRotation((lowDir * 0.5f + Vector3.down).normalized);
    }

    void BuildParticleSystem()
    {
        GameObject go = new GameObject("SpillParticles");
        go.transform.SetParent(transform, false);
        spillParticles = go.AddComponent<ParticleSystem>();

        ParticleSystem.MainModule main = spillParticles.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World; // 放出した粒子をプレイヤーの移動に追従させない。
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.9f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.045f);
        main.startColor = DropletColor;
        main.gravityModifier = 1f;
        main.maxParticles = 500;

        emission = spillParticles.emission;
        emission.rateOverTime = 0f;

        ParticleSystem.ShapeModule shape = spillParticles.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 16f;
        shape.radius = 0.012f;

        spillParticles.GetComponent<ParticleSystemRenderer>().material = CreateDropletMaterial();
    }

    static Material CreateDropletMaterial()
    {
        bool srpActive = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null;
        Shader shader = srpActive
            ? Shader.Find("Universal Render Pipeline/Particles/Unlit")
            : Shader.Find("Particles/Standard Unlit");
        if (shader == null) shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
        if (shader == null) shader = Shader.Find("Sprites/Default");

        Material mat = new Material(shader);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", DropletColor);
        if (mat.HasProperty("_Color")) mat.color = DropletColor;
        return mat;
    }
}
