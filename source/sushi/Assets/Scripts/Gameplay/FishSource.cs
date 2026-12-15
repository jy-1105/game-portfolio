using UnityEngine;
using Valve.VR.InteractionSystem;

/// <summary>
/// 置き場で掴むと、生成したネタだけを手に持たせる。
/// </summary>
[RequireComponent(typeof(Interactable))]
public class FishSource : MonoBehaviour
{
    [Header("ネタの設定")]
    [Tooltip("生成する魚ネタのPrefab")]
    public GameObject fishPrefab;

    [Tooltip("魚ネタの生成位置オフセット（手からの相対位置）")]
    public Vector3 fishSpawnOffset = new Vector3(0f, 0.1f, 0f);

    [Header("音声")]
    [Tooltip("魚ネタを掴んだときの効果音")]
    public AudioClip fishGrabSound;

    [Header("設定")]
    [Tooltip("連続生成のクールダウン時間（秒）")]
    public float cooldownTime = 0.5f;

    [Header("操作時の表示")]
    [Tooltip("この元が生成する魚の種類（表示用）")]
    public string fishTypeName = "Maguro";

    private Interactable interactable;
    private float lastSpawnTime = 0f;

    void Awake()
    {
        interactable = GetComponent<Interactable>();
        name = $"FishSource ({fishTypeName})";
    }

    void Update()
    {
        if (interactable != null && interactable.hoveringHand != null)
        {
            Hand hand = interactable.hoveringHand;
            GrabTypes startingGrabType = hand.GetGrabStarting();

            if (startingGrabType != GrabTypes.None)
            {
                SpawnFish(hand, startingGrabType);
            }
        }
    }

    private void SpawnFish(Hand hand, GrabTypes grabType)
    {
        if (Time.time - lastSpawnTime < cooldownTime) return;

        if (fishPrefab == null)
        {
            Debug.LogError($"[{name}] 魚ネタのPrefabが未設定です。", this);
            return;
        }

        Vector3 spawnPosition = hand.transform.position + hand.transform.TransformDirection(fishSpawnOffset);
        Quaternion spawnRotation = hand.transform.rotation;

        GameObject newFish = Instantiate(fishPrefab, spawnPosition, spawnRotation);

        Collider sourceCollider = GetComponent<Collider>();
        Collider fishCollider = newFish.GetComponent<Collider>();
        if (sourceCollider != null && fishCollider != null)
        {
            Physics.IgnoreCollision(sourceCollider, fishCollider);
        }

        if (fishGrabSound != null)
        {
            AudioSource.PlayClipAtPoint(fishGrabSound, spawnPosition);
        }

        hand.AttachObject(newFish, grabType);

        lastSpawnTime = Time.time;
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

        Gizmos.DrawWireCube(transform.position + Vector3.up * 0.5f, Vector3.one * 0.3f);
    }
}
