using UnityEngine;

// カップ内の見た目の水位は固定し、実際の残量はゲージで示す。
public class CupWaterVisualController : MonoBehaviour
{
    [Header("参照")]
    [Tooltip("液面表示用のコンポーネント。平らな円盤を使うときは未設定。")]
    public CupLiquidDriver liquid;

    [Header("表示上の水面位置")]
    [Tooltip("表示する水面の高さ。0は底、1は縁。")]
    [Range(0f, 1f)] public float fillHeightFraction = 0.8f;
    [Tooltip("表示する水面の高さを指定するバランス設定。")]
    public GameBalance balance;

    // プレイ中のインスペクター変更も反映する。
    void Update()
    {
        if (balance != null) fillHeightFraction = balance.fillHeightFraction;
        if (liquid == null) return;
        // 描画用平面は、空で −0.5、満杯で +0.5。
        liquid.planePosition = new Vector3(0f, Mathf.Lerp(-0.5f, 0.5f, fillHeightFraction), 0f);
    }
}
