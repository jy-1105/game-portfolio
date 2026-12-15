using UnityEngine;

// 開始前は実機の傾きをプレビューし、開始後はゲーム側に描画を引き継ぐ。
public class CupPreviewController : MonoBehaviour
{
    [Header("参照")]
    public GameStateManager gameStateManager;
    public ImuCalibration calibration;
    public Transform cup;
    public Transform waterSurface;

    [Tooltip("プレビューに表示する最大傾斜角（度）。")]
    public float maxPreviewTilt = 45f;

    [HideInInspector] public Quaternion cupBaseRotation = Quaternion.identity;
    [HideInInspector] public Quaternion waterSurfaceBaseRotation = Quaternion.identity;

    void Update()
    {
        bool previewing = gameStateManager == null || gameStateManager.State == GamePlayState.WaitingToStart;
        if (!previewing || cup == null) return;

        Vector2 tilt = calibration != null ? calibration.CalibratedTilt : Vector2.zero;
        if (tilt.magnitude > maxPreviewTilt) tilt = tilt.normalized * maxPreviewTilt;

        cup.localRotation = cupBaseRotation * Quaternion.Euler(tilt.x, 0f, tilt.y);

        // 円盤で描く水面だけを直接回転させる。
        if (waterSurface != null)
        {
            waterSurface.localRotation = waterSurfaceBaseRotation * Quaternion.Euler(tilt.x * 1.6f, 0f, tilt.y * 1.8f);
        }
    }
}
