using CupCaper.MenuUI;
using UnityEngine;

// 設定画面に実機の接続状態と補正後の傾きを渡す。
public class AtomCupDeviceSource : CupDeviceSource
{
    public AtomUdpBridge bridge;
    public ImuCalibration calibration;

    public override bool IsConnected => bridge != null && bridge.isActiveAndEnabled && bridge.IsConnected;

    public override bool SupportsGripCalibration => calibration != null && calibration.UsesRealGrip;
    public override bool GripReady => SupportsGripCalibration && calibration.GripReady;
    public override bool BlocksMenuInput => CupGripCalibrationView.BlocksInput;

    public override void OpenGripCalibration()
    {
        if (SupportsGripCalibration && !BlocksMenuInput)
            CupGripCalibrationView.Show(calibration, null, null);
    }

    void OnEnable()
    {
        if (calibration != null) calibration.OnGripCalibrationRequested += OpenFromLegacyRequest;
    }

    void OnDisable()
    {
        if (calibration != null) calibration.OnGripCalibrationRequested -= OpenFromLegacyRequest;
    }

    void OpenFromLegacyRequest()
    {
        // プレイ中の一時停止と復帰は GameStateManager に任せる。
        var menu = FindObjectOfType<CupMenuController>();
        if (menu != null && menu.gameObject.scene == gameObject.scene) OpenGripCalibration();
    }

    public override bool TryGetSample(out CupDeviceSample sample)
    {
        sample = default(CupDeviceSample);
        if (!IsConnected || bridge.ReceivedPackets == 0) return false;
        sample = new CupDeviceSample(bridge.ReceivedPackets, bridge.LastPacketRealtime, bridge.RawPitchDeg, bridge.RawRollDeg);
        return true;
    }

    public override bool TryGetDisplayTilt(out float pitchDegrees, out float rollDegrees)
    {
        pitchDegrees = rollDegrees = 0f;
        if (!IsConnected || calibration == null || (SupportsGripCalibration && !calibration.CanUseGrip)) return false;
        pitchDegrees = calibration.CalibratedTilt.x;
        rollDegrees = calibration.CalibratedTilt.y;
        return true;
    }

    public override bool TryCommitCalibration(float pitchDegrees, float rollDegrees, out string error)
    {
        error = "";
        if (calibration != null && calibration.TryApplyZero(pitchDegrees, rollDegrees)) return true;
        error = "calibration unavailable";
        return false;
    }
}
