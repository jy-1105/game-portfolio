using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// 客の頭上に注文と残り時間を表示する。ネタのアイコンが未設定のときは種類名を表示する。
/// </summary>
public class CustomerOrderView : MonoBehaviour
{
    [Header("注文表示")]
    [SerializeField] private GameObject orderCanvas;
    [SerializeField] private TMP_Text orderText;
    [SerializeField] private Image orderImage;

    [Header("タイムゲージ")]
    [SerializeField] private Slider timeSlider;
    [SerializeField] private Image timeSliderFill;
    [SerializeField] private Color greenColor = Color.green;
    [SerializeField] private Color yellowColor = Color.yellow;
    [SerializeField] private Color redColor = Color.red;
    [Tooltip("残り時間の割合がこの値以下で黄色")]
    [Range(0f, 1f)] [SerializeField] private float yellowThreshold = 0.6f;
    [Tooltip("残り時間の割合がこの値以下で赤")]
    [Range(0f, 1f)] [SerializeField] private float redThreshold = 0.3f;

    private void Awake()
    {
        Hide();
    }

    public void Show(SushiOrderData order)
    {
        orderCanvas.SetActive(true);

        bool hasIcon = orderImage != null && order.icon != null;
        if (orderImage != null)
        {
            orderImage.sprite = order.icon;
            orderImage.enabled = hasIcon;
        }
        if (orderText != null)
        {
            orderText.enabled = !hasIcon;
            if (!hasIcon) orderText.text = GetOrderName(order.kind);
        }
    }

    private static string GetOrderName(SushiKind kind)
    {
        switch (kind)
        {
            case SushiKind.Maguro: return "マグロ";
            case SushiKind.Tamago: return "たまご";
            case SushiKind.Salmon: return "サーモン";
            default: return kind.ToString();
        }
    }

    public void Hide()
    {
        orderCanvas.SetActive(false);
    }

    public void SetRemainingTime(float remaining, float limit)
    {
        float ratio = limit > 0f ? Mathf.Clamp01(remaining / limit) : 0f;
        timeSlider.value = ratio;
        timeSliderFill.color = GetGaugeColor(ratio);
    }

    private Color GetGaugeColor(float ratio)
    {
        if (ratio <= redThreshold) return redColor;
        if (ratio <= yellowThreshold) return yellowColor;
        return greenColor;
    }
}
