using CupCaper.GameplaySFX;
using UnityEngine;

// 接地中に実際に進んだ水平距離から足音を鳴らす。ワープは歩数に含めない。
public class FootstepSfxDriver : MonoBehaviour
{
    [Header("参照")]
    public FootstepSfxPlayer sfx;
    [Tooltip("足音のもとになる移動を測る対象。未設定なら親、親がなければ自身。")]
    public Transform body;
    public GameStateManager gameStateManager;
    [Tooltip("足元の材質を検出するコンポーネント。未設定なら既定の材質を使う。")]
    public FootstepSurfaceResolver surfaces;
    public FootstepSfxPlayer.Surface fallbackSurface = FootstepSfxPlayer.Surface.Wood;

    [Header("水平移動速度と歩幅")]
    public float walkSpeed = 1.5f;
    public float runSpeed = 4f;
    [Tooltip("歩行時の一歩の長さ（m）。")]
    public float walkStride = 0.7f;
    [Tooltip("走行時の一歩の長さ（m）。")]
    public float runStride = 1.0f;
    [Range(0f, 1f)] public float walkStrength = 0.6f;
    [Range(0f, 1f)] public float runStrength = 0.9f;
    [Tooltip("足音を鳴らし始める最低移動速度（m/s）。")]
    public float minMoveSpeed = 0.3f;
    [Tooltip("動き出してから最初の足音までに進む距離（歩幅に対する割合）。")]
    [Range(0f, 1f)] public float firstStepFraction = 0.5f;
    [Tooltip("測定した移動速度を滑らかにする時間（秒）。")]
    public float speedSmoothing = 0.1f;

    [Header("接地判定")]
    [Tooltip("接地判定のレイを出す高さ（足元からのm）。")]
    public float groundProbeHeight = 0.3f;
    [Tooltip("接地とみなす足元から地面までの距離（m）。")]
    public float groundProbeDepth = 0.25f;
    public LayerMask groundMask = Physics.DefaultRaycastLayers;

    [Header("足音を抑える条件")]
    [Tooltip("1フレームの移動を瞬間移動とみなし、足音を抑える距離（m）。")]
    public float teleportDistance = 0.75f;
    [Tooltip("足音が届くAudioListenerからの最大距離（m）。0なら距離制限なし。")]
    public float maxAudibleDistance = 0f;

    Vector3 lastPosition;
    bool hasLast;
    bool wasPlaying;
    bool moving;
    float travelled;
    float smoothSpeed;
    AudioListener listener;

    bool IsPlaying => gameStateManager == null || gameStateManager.State == GamePlayState.Playing;

    Transform Body => body != null ? body : (transform.parent != null ? transform.parent : transform);

    void OnDisable()
    {
        if (sfx != null) sfx.StopAll();
        ResetStride();
        wasPlaying = false;
    }

    // リスポーンなどで位置を直接変えた際にも呼ぶ。
    public void ResetStride()
    {
        hasLast = false;
        moving = false;
        travelled = 0f;
        smoothSpeed = 0f;
    }

    void LateUpdate()
    {
        if (!IsPlaying)
        {
            if (wasPlaying && sfx != null) sfx.StopAll();
            wasPlaying = false;
            ResetStride();
            return;
        }
        if (!wasPlaying)
        {
            wasPlaying = true;
            ResetStride();
        }

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        Vector3 position = Body.position;
        if (!hasLast)
        {
            lastPosition = position;
            hasLast = true;
            return;
        }
        Vector3 delta = position - lastPosition;
        lastPosition = position;
        float distance = new Vector2(delta.x, delta.z).magnitude;
        if (distance > teleportDistance)
        {
            ResetStride();
            lastPosition = position;
            hasLast = true;
            return;
        }

        float alpha = speedSmoothing <= 0f ? 1f : 1f - Mathf.Exp(-dt / speedSmoothing);
        smoothSpeed = Mathf.Lerp(smoothSpeed, distance / dt, alpha);

        bool grounded = Physics.Raycast(position + Vector3.up * groundProbeHeight, Vector3.down, out RaycastHit hit,
            groundProbeHeight + groundProbeDepth, groundMask, QueryTriggerInteraction.Ignore);

        float t = runSpeed > walkSpeed ? Mathf.Clamp01((smoothSpeed - walkSpeed) / (runSpeed - walkSpeed)) : 1f;
        float stride = Mathf.Max(0.05f, Mathf.Lerp(walkStride, runStride, t));

        if (!grounded || smoothSpeed < minMoveSpeed)
        {
            moving = false;
            travelled = 0f;
            return;
        }
        if (!moving)
        {
            moving = true;
            travelled = stride * (1f - firstStepFraction);
        }

        travelled += distance;
        if (travelled < stride) return;
        travelled = Mathf.Min(travelled - stride, stride * 0.5f);

        if (sfx == null || !InEarshot(position)) return;
        FootstepSfxPlayer.Surface surface = surfaces != null ? surfaces.Resolve(hit.point, hit.collider) : fallbackSurface;
        sfx.PlayStep(surface, Mathf.Lerp(walkStrength, runStrength, t));
    }

    bool InEarshot(Vector3 position)
    {
        if (maxAudibleDistance <= 0f) return true;
        if (listener == null || !listener.isActiveAndEnabled) listener = FindObjectOfType<AudioListener>();
        return listener == null ||
            (listener.transform.position - position).sqrMagnitude <= maxAudibleDistance * maxAudibleDistance;
    }
}
