using UnityEngine;

// 歩いた距離に合わせてカップの高さを変える。停止すると揺れの位相も止まる。
public class CupFootstepBob : MonoBehaviour
{
    [Header("参照")]
    public Transform cupHolder;
    public AutoRunner90TurnController runner;
    public GameStateManager gameStateManager;

    [Header("歩行に伴う上下動")]
    [Tooltip("上下動1周期あたりの移動距離（m）。")]
    public float strideLength = 1.0f;
    [Tooltip("上下動の振幅（ローカル座標）。")]
    public float bobAmount = 0.015f;

    float baseLocalY;
    bool initialized;

    void Start()
    {
        if (cupHolder != null)
        {
            baseLocalY = cupHolder.localPosition.y;
            initialized = true;
        }
    }

    void Update()
    {
        if (cupHolder == null || !initialized) return;

        bool playing = gameStateManager == null || gameStateManager.State == GamePlayState.Playing;

        float bob = 0f;
        if (playing && runner != null && strideLength > 0.001f)
        {
            float phase = runner.DistanceTraveled / strideLength;
            bob = Mathf.Sin(phase * Mathf.PI * 2f) * bobAmount;
        }

        Vector3 pos = cupHolder.localPosition;
        pos.y = baseLocalY + bob;
        cupHolder.localPosition = pos;
    }
}
