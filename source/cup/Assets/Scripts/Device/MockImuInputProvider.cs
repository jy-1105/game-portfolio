using UnityEngine;

// 方向キーでカップのピッチ・ロールを直接操作する模擬入力。
public class MockImuInputProvider : MonoBehaviour, IImuInputProvider
{
    [Header("模擬入力の傾き")]
    public float maxMockAngle = 30f;
    [Tooltip("キーを押している間に目標角度へ近づく速さ（度/秒）。")]
    public float rampSpeed = 120f;

    public bool IsConnected => true;
    public float RawRollDeg { get; private set; }
    public float RawPitchDeg { get; private set; }
    public float RawYawDeg => 0f;
    public float GyroMagnitude { get; private set; }

    float prevRoll, prevPitch;

    void Update()
    {
        // 画面のカップが押した矢印の向きへ傾くよう、補正後の符号（ロールは左が正、ピッチは反転設定あり）に合わせる。
        float targetRoll = 0f;
        if (Input.GetKey(KeyCode.LeftArrow)) targetRoll += maxMockAngle;
        if (Input.GetKey(KeyCode.RightArrow)) targetRoll -= maxMockAngle;

        float targetPitch = 0f;
        if (Input.GetKey(KeyCode.UpArrow)) targetPitch -= maxMockAngle;
        if (Input.GetKey(KeyCode.DownArrow)) targetPitch += maxMockAngle;

        RawRollDeg = Mathf.MoveTowards(RawRollDeg, targetRoll, rampSpeed * Time.deltaTime);
        RawPitchDeg = Mathf.MoveTowards(RawPitchDeg, targetPitch, rampSpeed * Time.deltaTime);

        if (Time.deltaTime > 0f)
        {
            float rollSpeed = (RawRollDeg - prevRoll) / Time.deltaTime;
            float pitchSpeed = (RawPitchDeg - prevPitch) / Time.deltaTime;
            GyroMagnitude = new Vector2(rollSpeed, pitchSpeed).magnitude;
        }
        prevRoll = RawRollDeg;
        prevPitch = RawPitchDeg;
    }
}
