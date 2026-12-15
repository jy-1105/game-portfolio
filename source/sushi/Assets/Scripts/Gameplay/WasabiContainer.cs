using UnityEngine;
using Valve.VR.InteractionSystem;

/// <summary>
/// 容器を掴むと、生成したわさびだけを手に持たせる。
/// </summary>
[RequireComponent(typeof(Interactable))]
public class WasabiContainer : MonoBehaviour
{
    [Header("わさびの設定")]
    [Tooltip("生成するわさびのPrefab")]
    public GameObject wasabiPrefab;

    [Tooltip("わさびの生成位置オフセット（手からの相対位置）")]
    public Vector3 spawnOffset = new Vector3(0f, 0.05f, 0f);

    [Header("音声")]
    [Tooltip("わさびを掴んだときの効果音")]
    public AudioClip grabSound;

    [Header("設定")]
    [Tooltip("連続生成のクールダウン時間（秒）")]
    public float cooldownTime = 0.5f;

    private Interactable interactable;
    private float lastSpawnTime = 0f;

    void Awake()
    {
        interactable = GetComponent<Interactable>();
    }

    void Update()
    {
        if (interactable != null && interactable.hoveringHand != null)
        {
            Hand hand = interactable.hoveringHand;
            GrabTypes startingGrabType = hand.GetGrabStarting();

            if (startingGrabType != GrabTypes.None)
            {
                SpawnWasabi(hand, startingGrabType);
            }
        }
    }

    private void SpawnWasabi(Hand hand, GrabTypes grabType)
    {
        if (Time.time - lastSpawnTime < cooldownTime) return;

        if (wasabiPrefab == null)
        {
            Debug.LogError("[WasabiContainer] Wasabi Prefab が未設定です。", this);
            return;
        }

        Vector3 spawnPosition = hand.transform.position + hand.transform.TransformDirection(spawnOffset);
        Quaternion spawnRotation = hand.transform.rotation;

        GameObject newWasabi = Instantiate(wasabiPrefab, spawnPosition, spawnRotation);

        // 取り出した直後のわさびが容器に弾かれないようにする。
        Collider containerCollider = GetComponent<Collider>();
        Collider wasabiCollider = newWasabi.GetComponent<Collider>();
        if (containerCollider != null && wasabiCollider != null)
        {
            Physics.IgnoreCollision(containerCollider, wasabiCollider);
        }

        if (grabSound != null)
        {
            AudioSource.PlayClipAtPoint(grabSound, spawnPosition);
        }

        hand.AttachObject(newWasabi, grabType);

        lastSpawnTime = Time.time;
    }
}
