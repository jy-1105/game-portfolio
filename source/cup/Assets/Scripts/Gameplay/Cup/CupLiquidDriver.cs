using UnityEngine;

// 自動前進と歩行の上下動に合わせ、ワールド空間の加速度から水面の揺れを近似する。
[RequireComponent(typeof(MeshRenderer))]
public class CupLiquidDriver : MonoBehaviour
{
    [Header("水位")]
    [Tooltip("メッシュの高さに対する水面の位置。Yは−0.5で空、0.5で満水。")]
    public Vector3 planePosition = new Vector3(0f, 0.5f, 0f);

    [Header("水面の揺れ")]
    [Tooltip("ばねで表現する水面の揺れの周波数（Hz）。")]
    public float sloshFrequency = 2.8f;
    [Tooltip("表示用のばね運動の減衰。値を大きくすると振動が収まりやすくなる。")]
    [Range(0.01f, 1f)] public float sloshDamping = 0.12f;
    [Tooltip("加速度による見た目の傾きの強さ。a/g を近似的な目標値として使う。")]
    public float accelInfluence = 1.0f;
    [Tooltip("カップを素早く回転させたときに加える、演出用の揺れの強さ。")]
    public float rotationKick = 0.35f;
    [Tooltip("見た目の水面勾配の上限（高さの変化量／水平距離）。0.45 は約 24 度に相当する。")]
    public float maxSurfaceSlope = 0.45f;
    [Tooltip("測定した加速度の平滑化時定数（秒）。フレームごとのノイズがばね運動に入り込むのを抑える。")]
    public float accelSmoothingTime = 0.08f;

    [Header("自然な揺れの補助動作")]
    [Tooltip("見た目の揺れに変化を加える、速い第 2 のばね運動の合成比率。0 にするとその影響を表示に反映しない。")]
    [Range(0f, 1f)] public float secondModeMix = 0.35f;
    [Tooltip("第 2 の運動の周波数比。整数以外の値にすると、合成した振動に変化を付けやすい。")]
    public float secondModeRatio = 1.9f;
    [Tooltip("ヨー回転（その場での方向転換）に水面の揺れをどれだけ追従させるか。方向転換時に、一方向の往復運動だけでなく渦状の動きを加える。")]
    public float swirlGain = 0.6f;

    [Header("水面の細部表現")]
    [Tooltip("揺れの速度をシェーダーのさざ波・波の倍率に反映する強さ。")]
    public float waveGain = 1.2f;
    [Tooltip("揺れの激しさをシェーダーの泡の量に反映する強さ。")]
    public float foamGain = 0.6f;
    [Tooltip("シェーダーに渡す波テクスチャのスケール。")]
    public float meshScale = 0.6f;

    Material material;
    MeshRenderer meshRenderer;

    Vector2 slosh;      // 水平面に対する水面の勾配。成分はワールド座標の X、Z に対応する。
    Vector2 sloshVel;
    Vector2 slosh2;     // 高速に揺れる第2成分。
    Vector2 sloshVel2;
    Vector3 prevPosition;
    Vector3 prevVelocity;
    Vector3 smoothedAccel;
    Quaternion prevRotation;
    float foam;

    const float MaxSloshStep = 1f / 60f;

    void Start()
    {
        meshRenderer = GetComponent<MeshRenderer>();
        material = meshRenderer.material;
        prevPosition = transform.position;
        prevVelocity = Vector3.zero;
        prevRotation = transform.rotation;
    }

    void OnDestroy()
    {
        if (material != null) Destroy(material);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f || material == null) return;

        Vector3 velocity = (transform.position - prevPosition) / dt;
        Vector3 accel = (velocity - prevVelocity) / dt;
        prevPosition = transform.position;
        prevVelocity = velocity;

        float accelAlpha = accelSmoothingTime <= 0f ? 1f : 1f - Mathf.Exp(-dt / accelSmoothingTime);
        smoothedAccel = Vector3.Lerp(smoothedAccel, accel, accelAlpha);

        Quaternion rotDelta = transform.rotation * Quaternion.Inverse(prevRotation);
        prevRotation = transform.rotation;
        rotDelta.ToAngleAxis(out float rotAngle, out Vector3 rotAxis);
        if (rotAngle > 180f) rotAngle -= 360f;
        Vector3 angVel = rotAxis.normalized * (rotAngle * Mathf.Deg2Rad / dt);

        Vector2 target = new Vector2(-smoothedAccel.x, -smoothedAccel.z) * (accelInfluence / 9.81f);
        target = Vector2.ClampMagnitude(target, maxSurfaceSlope);

        // 長いフレームを分割し、両方のばねを同じ短い時間刻みで積分する。
        int stepCount = Mathf.Max(1, Mathf.CeilToInt(dt / MaxSloshStep));
        float stepDt = dt / stepCount;
        for (int i = 0; i < stepCount; i++) StepSlosh(target, angVel, stepDt);

        Vector2 combinedSlope = Vector2.ClampMagnitude(slosh + slosh2 * secondModeMix, maxSurfaceSlope * 1.5f);

        // 波の勾配をワールド座標の描画用平面に反映する。
        Bounds bounds = meshRenderer.bounds;
        float height = bounds.max.y - bounds.min.y;
        Vector3 surfaceNormal = new Vector3(combinedSlope.x, 1f, combinedSlope.y).normalized;
        Vector3 surfacePoint = bounds.center + new Vector3(planePosition.x, height * planePosition.y, planePosition.z);
        Plane plane = new Plane(surfaceNormal, surfacePoint);

        float agitation = (sloshVel + sloshVel2 * secondModeMix).magnitude + new Vector2(smoothedAccel.x, smoothedAccel.z).magnitude * 0.1f;
        float wavesMult = 1f + Mathf.Clamp(agitation * waveGain, 0f, 1.2f);
        foam = Mathf.Lerp(foam, Mathf.Clamp01(agitation * foamGain), dt * 2f);

        material.SetVector("_Plane", new Vector4(plane.normal.x, plane.normal.y, plane.normal.z, plane.distance));
        material.SetVector("_PlanePos", planePosition);
        material.SetFloat("_BoundsL", bounds.min.y);
        material.SetFloat("_BoundsH", bounds.max.y);
        material.SetFloat("_BoundsX", bounds.size.x);
        material.SetFloat("_BoundsZ", bounds.size.z);
        material.SetFloat("_WavesMult", wavesMult);
        material.SetFloat("_MeshScale", meshScale);
        material.SetFloat("_Foam", foam);
    }

    void StepSlosh(Vector2 target, Vector3 angVel, float dt)
    {
        float omega = 2f * Mathf.PI * Mathf.Max(0.1f, sloshFrequency);
        sloshVel += ((target - slosh) * (omega * omega) - 2f * sloshDamping * omega * sloshVel) * dt;

        sloshVel += new Vector2(angVel.z, -angVel.x) * (rotationKick * dt);
        slosh += sloshVel * dt;
        slosh = Vector2.ClampMagnitude(slosh, maxSurfaceSlope * 1.5f);

        float omega2 = omega * Mathf.Max(1.1f, secondModeRatio);
        sloshVel2 += ((target * 0.5f - slosh2) * (omega2 * omega2) - 2f * (sloshDamping * 0.8f) * omega2 * sloshVel2) * dt;
        sloshVel2 += new Vector2(angVel.z, -angVel.x) * (rotationKick * 0.6f * dt);
        slosh2 += sloshVel2 * dt;
        slosh2 = Vector2.ClampMagnitude(slosh2, maxSurfaceSlope);

        float swirlStep = -angVel.y * swirlGain * dt;
        slosh = Rotate(slosh, swirlStep);
        sloshVel = Rotate(sloshVel, swirlStep);
        slosh2 = Rotate(slosh2, swirlStep * 1.3f);
        sloshVel2 = Rotate(sloshVel2, swirlStep * 1.3f);
    }

    static Vector2 Rotate(Vector2 v, float radians)
    {
        float c = Mathf.Cos(radians);
        float s = Mathf.Sin(radians);
        return new Vector2(c * v.x - s * v.y, s * v.x + c * v.y);
    }
}
