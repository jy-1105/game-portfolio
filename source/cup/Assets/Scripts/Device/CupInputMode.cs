using System;
using UnityEngine;

/// <summary>
/// プレイヤーが選んだ操作方法。持ち方の調整画面で「キーボード操作」を選ぶと、
/// このアプリの実行中はどのステージでも方向キーでカップを傾ける。
/// 持ち方の調整を最後まで終えると、カップ操作に戻る。
/// </summary>
public static class CupInputMode
{
    public static bool Keyboard { get; private set; }

    /// <summary>キーボード操作中でも、持ち方の調整画面を開いている間はカップの受信を有効にする。</summary>
    public static bool ProbingDevice { get; private set; }

    /// <summary>操作方法が切り替わったときに通知する。</summary>
    public static event Action Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSession()
    {
        // ドメインリロードなしで再生した場合も、前回の選択を持ち越さない。
        Keyboard = false;
        ProbingDevice = false;
        Changed = null;
    }

    public static void UseKeyboard() => Set(true, ProbingDevice);
    public static void UseCup() => Set(false, ProbingDevice);
    public static void BeginDeviceProbe() => Set(Keyboard, true);
    public static void EndDeviceProbe() => Set(Keyboard, false);

    static void Set(bool keyboard, bool probing)
    {
        if (Keyboard == keyboard && ProbingDevice == probing) return;
        Keyboard = keyboard;
        ProbingDevice = probing;
        // 読み込み済みのシーンの入力元も、その場で切り替える。
        foreach (var selector in UnityEngine.Object.FindObjectsOfType<ImuInputSelector>())
            selector.Apply();
        Changed?.Invoke();
    }
}
