using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// プレイ中、空席があれば一定間隔で客を案内する。
/// 到達できなかった席を候補から外し、次の客が同じ席を目指すのを防ぐ。
/// </summary>
public class CustomerSpawner : MonoBehaviour
{
    [Header("客")]
    [Tooltip("登録した順に生成する")]
    [SerializeField] private CustomerSitting[] customerPrefabs;
    [Tooltip("客の生成間隔（秒）")]
    [Min(1f)] [SerializeField] private float spawnInterval = 30f;
    [SerializeField] private AudioClip spawnSound;

    [Header("場所")]
    [Tooltip("入口など、客が現れる位置")]
    [SerializeField] private Transform spawnPoint;
    [Tooltip("spawnPointの近くでNavMeshを探す半径（m）")]
    [SerializeField] private float spawnNavMeshSearchRadius = 20f;
    [SerializeField] private SeatPoint[] seats;

    private readonly HashSet<SeatPoint> unreachableSeats = new HashSet<SeatPoint>();
    private int nextPrefabIndex;

    private IEnumerator Start()
    {
        if (customerPrefabs.Length == 0)
        {
            Debug.LogError($"[{nameof(CustomerSpawner)}] 客のプレハブが登録されていません。", this);
            yield break;
        }

        var wait = new WaitForSeconds(spawnInterval);
        while (GameTimer.Instance.IsPlaying)
        {
            TrySpawn();
            yield return wait;
        }
    }

    private void TrySpawn()
    {
        SeatPoint seat = FindFreeSeat();
        if (seat == null) return;

        if (!NavMesh.SamplePosition(spawnPoint.position, out NavMeshHit hit, spawnNavMeshSearchRadius, NavMesh.AllAreas))
        {
            Debug.LogError($"[{nameof(CustomerSpawner)}] spawnPointの近くにNavMeshがありません。", this);
            return;
        }

        CustomerSitting customer = Instantiate(NextPrefab(), hit.position, spawnPoint.rotation);
        if (!customer.GetComponent<NavMeshAgent>().isOnNavMesh)
        {
            Debug.LogError($"[{nameof(CustomerSpawner)}] 生成した客がNavMeshに乗っていません。客のAgent TypeとNavMeshの設定を確認してください。", customer);
            Destroy(customer.gameObject);
            return;
        }

        customer.SeatUnreachable += ExcludeSeat;

        while (!customer.GoToSeat(seat))
        {
            ExcludeSeat(seat);
            seat = FindFreeSeat();
            if (seat == null)
            {
                Destroy(customer.gameObject);
                return;
            }
        }

        GameFx.PlaySound(spawnSound, hit.position);
    }

    private CustomerSitting NextPrefab()
    {
        CustomerSitting prefab = customerPrefabs[nextPrefabIndex];
        nextPrefabIndex = (nextPrefabIndex + 1) % customerPrefabs.Length;
        return prefab;
    }

    private SeatPoint FindFreeSeat()
    {
        foreach (SeatPoint seat in seats)
        {
            if (!seat.IsOccupied && !unreachableSeats.Contains(seat)) return seat;
        }
        return null;
    }

    private void ExcludeSeat(SeatPoint seat)
    {
        if (unreachableSeats.Add(seat))
        {
            Debug.LogError($"[{nameof(CustomerSpawner)}] 席「{seat.name}」には歩いて行けません。以後この席には案内しません。", seat);
        }
    }
}
