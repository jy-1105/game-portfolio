using UnityEngine;

/// <summary>
/// 一つの注文で使う寿司の種類、アイコン、注文時の音声をまとめる。
/// </summary>
[System.Serializable]
public class SushiOrderData
{
    public SushiKind kind;

    [Tooltip("未設定なら寿司の名前をテキストで表示する")]
    public Sprite icon;

    public AudioClip voiceClip;
}
