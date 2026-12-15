using UnityEngine;

/// <summary>
/// VR機器を使わず、クリックでシャリの生成位置と効果音を確認する。
/// </summary>
public class SimpleRiceContainer : MonoBehaviour
{
    [Header("シャリの設定")]
    [Tooltip("生成する米のPrefab")]
    public GameObject ricePrefab;

    [Tooltip("米の生成位置オフセット")]
    public Vector3 riceSpawnOffset = new Vector3(0f, 1f, 0f);

    [Header("音声")]
    [Tooltip("米を掴んだときの効果音")]
    public AudioClip riceGrabSound;

    [Header("設定")]
    [Tooltip("連続生成のクールダウン時間（秒）")]
    public float cooldownTime = 0.5f;

    [Header("デバッグ")]
    [Tooltip("デバッグモード")]
    public bool debugMode = true;

    private float lastSpawnTime = 0f;

    void Start()
    {
        if (debugMode)
        {
            Debug.Log($"SimpleRiceContainer が起動しました。クリックして米を生成できます。");
        }
    }

    void OnMouseDown()
    {
        if (Time.time - lastSpawnTime < cooldownTime)
        {
            if (debugMode)
            {
                Debug.Log("米生成のクールダウン中です");
            }
            return;
        }

        if (ricePrefab == null)
        {
            Debug.LogError("米のPrefabが設定されていません！");
            return;
        }

        Vector3 spawnPosition = transform.position + riceSpawnOffset;
        Quaternion spawnRotation = Quaternion.identity;

        GameObject newRice = Instantiate(ricePrefab, spawnPosition, spawnRotation);

        if (debugMode)
        {
            Debug.Log($"米を生成しました at {spawnPosition}");
        }

        if (riceGrabSound != null)
        {
            AudioSource.PlayClipAtPoint(riceGrabSound, spawnPosition);
        }

        lastSpawnTime = Time.time;
    }

    void OnDrawGizmos()
    {
        Gizmos.color = Color.white;
        Vector3 spawnPos = transform.position + riceSpawnOffset;
        Gizmos.DrawWireCube(spawnPos, Vector3.one * 0.3f);
        Gizmos.DrawLine(transform.position, spawnPos);
    }
}
