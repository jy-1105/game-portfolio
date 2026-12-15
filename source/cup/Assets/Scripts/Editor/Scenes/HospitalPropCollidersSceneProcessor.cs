using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

// 静的バッチ処理でメッシュが結合される前に、病院の備品の当たり判定を生成する。
class HospitalPropCollidersSceneProcessor : IProcessSceneWithReport
{
    public int callbackOrder => 0;

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (HospitalGameBridge bridge in root.GetComponentsInChildren<HospitalGameBridge>(true))
            {
                if (bridge.stage != null)
                    HospitalPropColliders.Build(bridge.stage.transform);
            }
        }
    }
}
