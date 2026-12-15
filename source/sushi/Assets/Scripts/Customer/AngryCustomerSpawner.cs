using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// クレーマー（AngryCustomer）を一定間隔で生成し、居座る場所を候補からランダムに割り当てる。
/// </summary>
public class AngryCustomerSpawner : MonoBehaviour
{
    private const float SpawnNavMeshSearchRadius = 5f;

    [Header("クレーマー")]
    [SerializeField] private GameObject angryCustomerPrefab;
    [SerializeField] private AudioClip spawnSound;

    [Header("場所")]
    [Tooltip("クレーマーが現れる位置（通常の客とは別）")]
    [SerializeField] private Transform angrySpawnPoint;
    [Tooltip("居座る場所の候補。生成するたびにランダムで1つ選ぶ")]
    [SerializeField] private Transform[] angrySpots;

    [Header("間隔（秒）")]
    [Tooltip("開始から最初に生成するまでの秒数")]
    [Min(0f)] [SerializeField] private float firstSpawnDelay = 25f;
    [Tooltip("2人目以降の生成間隔")]
    [Min(1f)] [SerializeField] private float spawnInterval = 25f;

    private float timer;
    private bool hasSpawnedOnce;

    private void Update()
    {
        if (!GameTimer.Instance.IsPlaying) return;

        timer += Time.deltaTime;

        float waitTime = hasSpawnedOnce ? spawnInterval : firstSpawnDelay;
        if (timer < waitTime) return;

        timer = 0f;
        hasSpawnedOnce = true;
        Spawn();
    }

    private void Spawn()
    {
        Vector3 spawnPosition = angrySpawnPoint.position;
        if (NavMesh.SamplePosition(spawnPosition, out NavMeshHit hit, SpawnNavMeshSearchRadius, NavMesh.AllAreas))
        {
            spawnPosition = hit.position;
        }

        GameObject customer = Instantiate(angryCustomerPrefab, spawnPosition, angrySpawnPoint.rotation);
        customer.GetComponent<NavMeshAgent>().Warp(spawnPosition);
        customer.GetComponent<AngryCustomer>().SetAngrySpot(angrySpots[Random.Range(0, angrySpots.Length)]);

        GameFx.PlaySound(spawnSound, spawnPosition);
    }
}
