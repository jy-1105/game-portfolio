using UnityEngine;

// 判定に使った傾きと衝撃の揺れをカップの回転に反映する。歩行時の上下動は別に扱う。
public class CupController : MonoBehaviour
{
    [Header("参照")]
    public Transform cup;
    public Transform waterSurface;
    public CupCorrectionJudge judge;
    public GameStateManager gameStateManager;
    [Tooltip("旋回・衝突・立て直し失敗時の揺れを通知する水量コンポーネント。")]
    public WaterSystem waterSystem;

    [Header("表示上の傾きの上限")]
    [Tooltip("画面に表示するカップの最大傾斜角（度）。")]
    public float maxCupTilt = 60f;

    [Header("衝突・旋回・失敗による揺れ")]
    public float shakeDecaySpeed = 2.5f;
    [Tooltip("画面上の揺れ幅に掛ける倍率。")]
    [Min(0f)] public float shakeStrengthMultiplier = 1.5f;

    [Header("傾き表示の平滑化")]
    [Tooltip("画面上でカップを傾ける最高速度（度/秒）。")]
    public float maxTiltSpeed = 220f;

    // モデルの初期姿勢を基準に傾ける。
    [HideInInspector] public Quaternion cupBaseRotation = Quaternion.identity;
    [HideInInspector] public Quaternion waterSurfaceBaseRotation = Quaternion.identity;

    float shakeIntensity;
    float wobbleTimer;
    Vector2 renderedTilt;

    WaterSystem boundWater;

    // 参照を後から設定した場合も、購読が重複しないようにする。
    void OnEnable() => Rebind();
    void OnDisable() => Unbind();

    public void Rebind()
    {
        Unbind();
        boundWater = waterSystem;
        if (boundWater != null) boundWater.OnShakePulse += AddShakePulse;
    }

    void Unbind()
    {
        if (boundWater != null) boundWater.OnShakePulse -= AddShakePulse;
        boundWater = null;
    }

    /// <summary>衝撃による揺れの振幅（度）。プレイヤーの傾きは含まない。</summary>
    public float ShakeAmplitude => shakeIntensity > 0.01f ? shakeIntensity * shakeStrengthMultiplier : 0f;

    public void AddShakePulse(float amount)
    {
        shakeIntensity = Mathf.Max(shakeIntensity, amount);
    }

    void Update()
    {
        wobbleTimer += Time.deltaTime;
        shakeIntensity = Mathf.Max(0f, shakeIntensity - shakeDecaySpeed * Time.deltaTime);
        ApplyRotation();
    }

    void ApplyRotation()
    {
        if (cup == null) return;

        // 開始待ちの間はプレビュー側がカップを回転させる。
        if (gameStateManager != null &&
            ((gameStateManager.State != GamePlayState.Playing &&
              gameStateManager.State != GamePlayState.Paused) ||
             gameStateManager.IsPausedBeforeStart))
            return;

        Vector2 tilt = judge != null ? judge.CurrentCupTilt : Vector2.zero;
        if (tilt.magnitude > maxCupTilt) tilt = tilt.normalized * maxCupTilt;

        renderedTilt = Vector2.MoveTowards(renderedTilt, tilt, maxTiltSpeed * Time.deltaTime);

        float shakeX = 0f, shakeZ = 0f;
        if (shakeIntensity > 0.01f)
        {
            float amplitude = shakeIntensity * shakeStrengthMultiplier;
            shakeX = Mathf.Sin(wobbleTimer * 22f) * amplitude;
            shakeZ = Mathf.Sin(wobbleTimer * 27f + 1.7f) * amplitude;
        }

        float xAngle = renderedTilt.x + shakeX;
        float zAngle = renderedTilt.y + shakeZ;

        cup.localRotation = cupBaseRotation * Quaternion.Euler(xAngle, 0f, zAngle);

        // 簡易表示の円盤だけを回す。シェーダーを使う水面はカップの回転を継承する。
        if (waterSurface != null)
        {
            waterSurface.localRotation = waterSurfaceBaseRotation * Quaternion.Euler(xAngle * 1.6f, 0f, zAngle * 1.8f);
        }
    }
}
