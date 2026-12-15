using System.Text;
using UnityEngine;
using UnityEngine.UI;

// 入力角度と補正結果を表示し、傾きイベントの動作を確認する。
public class ImuDebugDisplay : MonoBehaviour
{
    [Header("参照")]
    public ImuCalibration calibration;
    public CupDisturbanceSystem disturbance;
    public CupCorrectionJudge judge;
    public Text debugText;

    readonly StringBuilder sb = new StringBuilder(256);

    void Update()
    {
        if (disturbance != null && Input.GetKeyDown(KeyCode.Space))
            disturbance.ForceTrigger();

        if (debugText == null) return;

        sb.Clear();

        if (calibration != null)
        {
            sb.Append(calibration.IsMock ? "MOCK INPUT" : "ATOM UDP");
            sb.Append(calibration.IsConnected ? " [CONNECTED]\n" : " [NO SIGNAL]\n");
            sb.Append($"raw  roll={calibration.RawRollDeg:F1} pitch={calibration.RawPitchDeg:F1}\n");
            sb.Append($"calibrated tilt={calibration.CalibratedTilt.x:F1}, {calibration.CalibratedTilt.y:F1}  gyro={calibration.GyroMagnitude:F1}\n");
        }

        if (disturbance != null)
        {
            sb.Append(disturbance.IsActive
                ? $"disturbance={disturbance.DisturbanceTilt.x:F1}, {disturbance.DisturbanceTilt.y:F1}\n"
                : "disturbance=(none)\n");
        }

        if (judge != null)
        {
            sb.Append($"currentCupTilt={judge.CurrentCupTilt.x:F1}, {judge.CurrentCupTilt.y:F1} |{judge.CurrentCupTilt.magnitude:F1}|\n");
            sb.Append($"time remaining={judge.TimeRemaining:F1}s\n");
        }

        sb.Append("[Space]=force disturbance [C]=calibrate [P]=pause [R]=restart");

        debugText.text = sb.ToString();
    }
}
