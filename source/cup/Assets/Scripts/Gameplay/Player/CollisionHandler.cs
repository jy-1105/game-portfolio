using UnityEngine;

// 壁との衝突、障害物、ゴールへの接触をゲーム進行に反映する。
public class CollisionHandler : MonoBehaviour
{
    public WaterSystem waterSystem;
    public GameStateManager gameStateManager;

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (hit.gameObject.GetComponent<WallMarker>() != null)
        {
            if (gameStateManager != null)
            {
                gameStateManager.TriggerGameOver(GameOverReason.WallCollision);
            }
        }
    }

    void OnTriggerEnter(Collider other)
    {
        if (other.GetComponent<ObstacleMarker>() != null)
        {
            if (waterSystem != null)
            {
                waterSystem.OnObstacleHit();
            }

            // 同じ障害物との接触による二重減算を防ぐ。
            other.enabled = false;
            return;
        }

        if (other.GetComponent<GoalMarker>() != null)
        {
            if (gameStateManager != null)
            {
                gameStateManager.TriggerClear();
            }
        }
    }
}
