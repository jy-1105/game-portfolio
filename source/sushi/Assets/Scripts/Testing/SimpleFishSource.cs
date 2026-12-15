using UnityEngine;

/// <summary>
/// VR機器を使わず、クリックでネタの種類・生成位置・効果音を確認する。
/// </summary>
public class SimpleFishSource : MonoBehaviour
{
    [Header("ネタの設定")]
    [Tooltip("生成する魚ネタのPrefab")]
    public GameObject fishPrefab;

    [Tooltip("魚ネタの生成位置オフセット")]
    public Vector3 fishSpawnOffset = new Vector3(0f, 1f, 0f);

    [Header("音声")]
    [Tooltip("魚ネタを掴んだときの効果音")]
    public AudioClip fishGrabSound;

    [Header("設定")]
    [Tooltip("連続生成のクールダウン時間（秒）")]
    public float cooldownTime = 0.5f;

    [Header("操作時の表示")]
    [Tooltip("この元が生成する魚の種類（表示用）")]
    public string fishTypeName = "Maguro";

    [Header("デバッグ")]
    [Tooltip("デバッグモード")]
    public bool debugMode = true;

    private float lastSpawnTime = 0f;

    void Start()
    {
        name = $"SimpleFishSource ({fishTypeName})";

        if (debugMode)
        {
            Debug.Log($"SimpleFishSource ({fishTypeName}) が起動しました。クリックして魚ネタを生成できます。");
        }
    }

    void OnMouseDown()
    {
        if (Time.time - lastSpawnTime < cooldownTime)
        {
            if (debugMode)
            {
                Debug.Log("魚ネタ生成のクールダウン中です");
            }
            return;
        }

        if (fishPrefab == null)
        {
            Debug.LogError("魚ネタのPrefabが設定されていません！");
            return;
        }

        Vector3 spawnPosition = transform.position + fishSpawnOffset;
        Quaternion spawnRotation = Quaternion.identity;

        GameObject newFish = Instantiate(fishPrefab, spawnPosition, spawnRotation);

        if (debugMode)
        {
            Debug.Log($"{fishTypeName}ネタを生成しました at {spawnPosition}");
        }

        if (fishGrabSound != null)
        {
            AudioSource.PlayClipAtPoint(fishGrabSound, spawnPosition);
        }

        lastSpawnTime = Time.time;
    }

    void OnDrawGizmos()
    {
        switch (fishTypeName)
        {
            case "Maguro":
                Gizmos.color = Color.red;
                break;
            case "Tamago":
                Gizmos.color = Color.yellow;
                break;
            case "Salmon":
                Gizmos.color = new Color(1f, 0.5f, 0.3f);
                break;
            default:
                Gizmos.color = Color.white;
                break;
        }

        Vector3 spawnPos = transform.position + fishSpawnOffset;
        Gizmos.DrawWireCube(spawnPos, Vector3.one * 0.3f);
        Gizmos.DrawLine(transform.position, spawnPos);
    }
}
