using UnityEngine;

[System.Flags]
public enum CupArrowKeys
{
    None = 0,
    Left = 1,
    Right = 2,
    Up = 4,
    Down = 8,
}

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

#if UNITY_EDITOR
    /// <summary>検証用。設定中はキーボードの代わりにこの値を読む。</summary>
    public static System.Func<CupArrowKeys> KeyOverride;
#endif

    float prevRoll, prevPitch;
    bool balancing, waitingForRelease;

    /// <summary>いま押されている方向キー。</summary>
    public static CupArrowKeys PressedKeys
    {
        get
        {
#if UNITY_EDITOR
            if (KeyOverride != null) return KeyOverride();
#endif
            CupArrowKeys keys = CupArrowKeys.None;
            if (Input.GetKey(KeyCode.LeftArrow)) keys |= CupArrowKeys.Left;
            if (Input.GetKey(KeyCode.RightArrow)) keys |= CupArrowKeys.Right;
            if (Input.GetKey(KeyCode.UpArrow)) keys |= CupArrowKeys.Up;
            if (Input.GetKey(KeyCode.DownArrow)) keys |= CupArrowKeys.Down;
            return keys;
        }
    }

    /// <summary>操作に使う方向キー。前の場面から押したままのキーは、すべて離すまで数えない。</summary>
    public CupArrowKeys ActiveKeys
    {
        get
        {
            CupArrowKeys keys = PressedKeys;
            if (keys == CupArrowKeys.None) waitingForRelease = false;
            return waitingForRelease ? CupArrowKeys.None : keys;
        }
    }

    public bool WaitingForRelease => ActiveKeys == CupArrowKeys.None && waitingForRelease;

    /// <summary>押したままの方向キーを、すべて離すまで無視する。</summary>
    public void RequireRelease() => waitingForRelease = PressedKeys != CupArrowKeys.None;

    /// <summary>チャレンジの立て直しにキーを使う間は、模擬センサーを水平のまま止める。</summary>
    public void SetBalancing(bool value)
    {
        balancing = value;
        RawRollDeg = RawPitchDeg = prevRoll = prevPitch = 0f;
        GyroMagnitude = 0f;
    }

    void Update()
    {
        CupArrowKeys keys = ActiveKeys;
        if (balancing) return;

        // 画面のカップが押した矢印の向きへ傾くよう、補正後の符号（ロールは左が正、ピッチは反転設定あり）に合わせる。
        float targetRoll = 0f;
        if ((keys & CupArrowKeys.Left) != 0) targetRoll += maxMockAngle;
        if ((keys & CupArrowKeys.Right) != 0) targetRoll -= maxMockAngle;

        float targetPitch = 0f;
        if ((keys & CupArrowKeys.Up) != 0) targetPitch -= maxMockAngle;
        if ((keys & CupArrowKeys.Down) != 0) targetPitch += maxMockAngle;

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
