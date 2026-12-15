using UnityEngine;

/// <summary>
/// ネタのプレハブに種類名を持たせ、握ったときの寿司を決める。
/// </summary>
public class FishType : MonoBehaviour
{
    [Header("魚の種類")]
    [Tooltip("魚の種類名（Maguro, Tamago, Salmon）")]
    public string fishTypeName = "Maguro";

    public string GetFishType()
    {
        return fishTypeName;
    }

    void OnDrawGizmos()
    {
        switch (fishTypeName)
        {
            case "Maguro": Gizmos.color = Color.red; break;
            case "Tamago": Gizmos.color = Color.yellow; break;
            case "Salmon": Gizmos.color = new Color(1f, 0.5f, 0.3f); break;
            default: Gizmos.color = Color.white; break;
        }
        Gizmos.DrawWireSphere(transform.position, 0.1f);
    }
}
