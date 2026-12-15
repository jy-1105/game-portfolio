using UnityEngine;
using Valve.VR.InteractionSystem;

/// <summary>
/// 米びつを掴むと、生成したシャリだけを手に持たせる。
/// </summary>
[RequireComponent(typeof(Interactable))]
public class RiceContainer : MonoBehaviour
{
    [Header("シャリの設定")]
    [Tooltip("生成する米のPrefab")]
    public GameObject ricePrefab;

    [Tooltip("米の生成位置オフセット（手からの相対位置）")]
    public Vector3 riceSpawnOffset = new Vector3(0f, 0.1f, 0f);

    [Header("音声")]
    [Tooltip("米を掴んだときの効果音")]
    public AudioClip riceGrabSound;

    [Header("設定")]
    [Tooltip("連続生成のクールダウン時間（秒）")]
    public float cooldownTime = 0.5f;

    private Interactable interactable;
    private float lastSpawnTime = 0f;

    void Awake()
    {
        interactable = GetComponent<Interactable>();
    }

    /// <summary>
    /// 米びつ自体が手に付かないよう、手が触れている間の握り始めを検出する。
    /// </summary>
    void Update()
    {
        if (interactable != null && interactable.hoveringHand != null)
        {
            Hand hand = interactable.hoveringHand;
            GrabTypes startingGrabType = hand.GetGrabStarting();

            if (startingGrabType != GrabTypes.None)
            {
                SpawnRice(hand, startingGrabType);
            }
        }
    }

    private void SpawnRice(Hand hand, GrabTypes grabType)
    {
        if (Time.time - lastSpawnTime < cooldownTime) return;

        if (ricePrefab == null)
        {
            Debug.LogError("[RiceContainer] Rice Prefab が未設定です。", this);
            return;
        }

        Vector3 spawnPosition = hand.transform.position + hand.transform.TransformDirection(riceSpawnOffset);
        Quaternion spawnRotation = hand.transform.rotation;

        GameObject newRice = Instantiate(ricePrefab, spawnPosition, spawnRotation);

        // 取り出した直後のシャリが米びつに弾かれないようにする。
        Collider containerCollider = GetComponent<Collider>();
        Collider riceCollider = newRice.GetComponent<Collider>();
        if (containerCollider != null && riceCollider != null)
        {
            Physics.IgnoreCollision(containerCollider, riceCollider);
        }

        if (riceGrabSound != null)
        {
            AudioSource.PlayClipAtPoint(riceGrabSound, spawnPosition);
        }

        hand.AttachObject(newRice, grabType);

        lastSpawnTime = Time.time;
    }
}
