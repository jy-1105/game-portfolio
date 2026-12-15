using UnityEngine;

// 水量・傾き判定の調整値をステージ間で共有する。
[CreateAssetMenu(fileName = "GameBalance", menuName = "Cup Game/Game Balance")]
public class GameBalance : ScriptableObject
{
    [Header("水量")]
    [Tooltip("満杯時の水量。割合指定（%）以外の減少・補充量はこの値と同じ単位。")]
    public float maxWater = 150f;
    [Tooltip("こぼれ音や水しぶきの強さを決める基準水量。0以下なら最大水量を使う。")]
    public float feedbackReferenceWater = 150f;
    [Tooltip("A・Dキーで90度曲がるたびに減る水量。")]
    public float turnCost = 4f;
    [Tooltip("ObstacleMarkerに触れたときに減る水量。")]
    public float obstacleCost = 20f;

    [Header("傾きの判定")]
    [Tooltip("水がこぼれ始める合成傾斜角（度）。")]
    public float strongTiltThreshold = 12f;
    [Tooltip("水がこぼれている間に1秒あたりに減る水量。")]
    public float strongTiltDrainPerSecond = 5f;
    [Tooltip("チャレンジやステージ由来の傾きがないとき、水がこぼれ始める角度（度）。0以下で無効。")]
    public float freeTiltSpillThreshold = 25f;
    [Tooltip("立て直しに失敗したときに減る水量。")]
    public float failPenalty = 15f;
    [Tooltip("カップを立て直すまでの制限時間（秒）。")]
    public float correctionTimeLimit = 6f;
    [Tooltip("立て直しに成功するまで、こぼれ始める角度を下回って保つ時間（秒）。")]
    public float successHoldTime = 2f;

    [Header("カップの水面表示")]
    [Tooltip("表示する水面の高さ。0は底、1は縁。残量にかかわらず一定。")]
    [Range(0f, 1f)] public float fillHeightFraction = 0.8f;

    [Header("住宅ステージ")]
    [Tooltip("障害物に1回触れたときに減る水量（満水量に対する％）。")]
    public float hazardSpillPercent = 8f;
    [Tooltip("キッチンで1回補充する水量（満水量に対する％）。")]
    public float refillPercent = 30f;
    [Tooltip("1プレイで給水できる回数。")]
    public int maxRefills = 1;

    public event System.Action Changed;

    void OnValidate()
    {
        Changed?.Invoke();
    }
}
