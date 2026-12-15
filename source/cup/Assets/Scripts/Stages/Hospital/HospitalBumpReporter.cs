using UnityEngine;

// CharacterController と同じオブジェクトで受けた衝突を病院ステージへ渡す。
public class HospitalBumpReporter : MonoBehaviour
{
    public System.Action<ControllerColliderHit> onHit;

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (onHit != null) onHit(hit);
    }
}
