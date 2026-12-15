using UnityEngine;
using UnityEngine.UI;
using CorridorHome;

// 配置済みの住宅マップから開始位置を取得し、障害物・補給・ゴールをゲームに接続する。
public class CorridorHomeStage : MonoBehaviour
{
    [Header("住宅マップ")]
    [Tooltip("シーンに配置した住宅マップのインスタンス。")]
    public Transform corridorRoot;
    [Tooltip("シーンに住宅マップがないとき、原点に生成するプレハブ。")]
    public GameObject corridorPrefab;
    public string playerStartPath = "GameplayMarkers/PlayerStart";

    [Header("障害物との接触")]
    [Tooltip("連続した接触を1回の流出として扱う時間（秒）。")]
    public float contactCooldown = 1.2f;

    [Header("住宅ステージの操作設定")]
    public KeyCode refillKey = KeyCode.F;
    [Range(0f, 1f)] public float minWaterRatioToClear = 0f;
    public bool stopAtRefill = true;
    public float refillResumeDelay = 0.6f;
    [Tooltip("給水台の周囲を接近判定に含める水平距離（m）。")]
    public float refillApproachMargin = 1.6f;
    [Tooltip("給水台へ向かうときと経路へ戻るときの速度（m/s）。")]
    public float refillGlideSpeed = 2.5f;

    [Header("給水台の照明")]
    [Tooltip("給水台を照らすシーン内のライト。指定するとこのライトを優先する。")]
    public Light refillSpotlight;
    [Tooltip("ライトが未設定のとき、給水台の照明を生成する。")]
    public bool highlightRefillTable = true;
    [Tooltip("給水台の位置と照明の向きを決めるコライダーのパス。")]
    public string refillTableColliderPath = "Colliders/Kitchen_Refill table";
    [Tooltip("床面からライトまでの高さ（m）。")]
    public float spotHeight = 2.6f;
    [Tooltip("給水台を照らすスポットライトの照射角（度）。")]
    public float spotAngle = 70f;
    public float spotInnerAngle = 40f;
    [Tooltip("給水台を照らすライトの色。")]
    public Color spotColor = new Color(0.72f, 0.88f, 1f);
    [Tooltip("給水台を照らすライトの強さ。")]
    public float spotIntensity = 8f;
    public float spotRange = 5f;
    public LightShadows spotShadows = LightShadows.Soft;

    Transform playerStart;

    // デモ用カメラが選ばれる前に停止する。
    void Awake()
    {
        DisableDemoObjects();
    }

    // マップが見つからない場合は、呼び出し元が予備のステージを使う。
    public bool TryGetSpawn(out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;

        if (!ResolveRoot())
        {
            Debug.LogError("CorridorHomeStage: no CorridorHome instance in the scene and no corridorPrefab assigned.");
            return false;
        }

        playerStart = corridorRoot.Find(playerStartPath);
        if (playerStart == null)
        {
            Debug.LogError($"CorridorHomeStage: '{playerStartPath}' not found under {corridorRoot.name}.");
            return false;
        }

        position = playerStart.position;
        rotation = Quaternion.Euler(0f, playerStart.eulerAngles.y, 0f);
        return true;
    }

    // 開始点は足元なので、カプセルの中心と床とのすき間を補正する。
    public void PlacePlayer(GameObject player)
    {
        if (playerStart == null || player == null) return;

        CharacterController controller = player.GetComponent<CharacterController>();
        Vector3 position = playerStart.position;
        if (controller != null)
        {
            float scaleY = player.transform.lossyScale.y;
            float bottomOffset = (controller.center.y - controller.height * 0.5f) * scaleY;
            position += Vector3.up * (controller.skinWidth - bottomOffset);
            controller.enabled = false;
        }

        player.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, playerStart.eulerAngles.y, 0f));

        if (controller != null) controller.enabled = true;
    }

    public void Connect(GameObject player, Camera cam, GameObject manager, Text refillPromptText)
    {
        if (corridorRoot == null || player == null || manager == null) return;

        // 衝突通知は CharacterController と同じオブジェクトで受ける。
        CorridorContact contact = player.GetComponent<CorridorContact>();
        if (contact == null) contact = player.AddComponent<CorridorContact>();
        contact.cooldown = contactCooldown;
        if (player.GetComponent<CharacterController>() == null)
            Debug.LogWarning("CorridorHomeStage: player has no CharacterController - static hazard hits will not be reported.");

        CorridorLightBudget lightBudget = corridorRoot.GetComponentInChildren<CorridorLightBudget>(true);
        if (lightBudget != null && cam != null) lightBudget.viewer = cam.transform;

        CorridorGameBridge bridge = manager.GetComponent<CorridorGameBridge>();
        if (bridge == null) bridge = manager.AddComponent<CorridorGameBridge>();
        bridge.waterSystem = manager.GetComponent<WaterSystem>();
        if (bridge.waterSystem != null) bridge.balance = bridge.waterSystem.balance;
        bridge.gameStateManager = manager.GetComponent<GameStateManager>();
        bridge.uiManager = manager.GetComponent<UIManager>();
        bridge.contact = contact;
        bridge.refill = corridorRoot.GetComponentInChildren<CorridorRefill>(true);
        bridge.goal = corridorRoot.GetComponentInChildren<CorridorGoal>(true);
        bridge.player = player.transform;
        bridge.refillPromptText = refillPromptText;
        bridge.refillKey = refillKey;
        bridge.minWaterRatioToClear = minWaterRatioToClear;
        bridge.runner = player.GetComponent<AutoRunner90TurnController>();
        bridge.stopAtRefill = stopAtRefill;
        bridge.resumeDelay = refillResumeDelay;
        bridge.approachMargin = refillApproachMargin;
        bridge.glideSpeed = refillGlideSpeed;
        bridge.hasTableBounds = TryGetTableBounds(out bridge.tableBounds);
        if (!bridge.hasTableBounds)
            Debug.LogWarning($"CorridorHomeStage: '{refillTableColliderPath}' not found; the forced move to the table is off.");
        bridge.Bind();

        if (bridge.refill == null) Debug.LogWarning("CorridorHomeStage: no CorridorRefill under the map.");
        if (bridge.goal == null) Debug.LogWarning("CorridorHomeStage: no CorridorGoal under the map.");

        if (refillSpotlight != null) refillSpotlight.enabled = true;
        else if (highlightRefillTable) BuildRefillSpotlight(bridge.refill);
    }

    // 補給場所が遠くからも見えるよう、補助灯を距離による消灯の対象外にする。
    void BuildRefillSpotlight(CorridorRefill refill)
    {
        Vector3 target;
        if (TryGetTableBounds(out Bounds b))
        {
            target = new Vector3(b.center.x, b.max.y, b.center.z);
        }
        else if (refill != null)
        {
            Debug.LogWarning($"CorridorHomeStage: '{refillTableColliderPath}' not found; aiming the spotlight at the refill point.");
            target = refill.transform.position;
        }
        else return;

        GameObject go = new GameObject("RefillTableSpotlight");
        go.transform.SetParent(corridorRoot, true);
        go.transform.position = new Vector3(target.x, corridorRoot.position.y + spotHeight, target.z);
        go.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);

        Light refillSpot = go.AddComponent<Light>();
        refillSpot.type = LightType.Spot;
        refillSpot.spotAngle = spotAngle;
        refillSpot.innerSpotAngle = Mathf.Min(spotInnerAngle, spotAngle);
        refillSpot.color = spotColor;
        refillSpot.intensity = spotIntensity;
        refillSpot.range = spotRange;
        refillSpot.shadows = spotShadows;
        // 周囲の照明が多くても補給用の光を優先する。
        refillSpot.renderMode = LightRenderMode.ForcePixel;
    }

    bool TryGetTableBounds(out Bounds bounds)
    {
        Transform tableTransform = corridorRoot.Find(refillTableColliderPath);
        Collider tableCollider = tableTransform != null ? tableTransform.GetComponent<Collider>() : null;
        bounds = tableCollider != null ? tableCollider.bounds : default;
        return tableCollider != null;
    }

    bool ResolveRoot()
    {
        if (corridorRoot != null) return true;

        CorridorGoal existing = FindObjectOfType<CorridorGoal>();
        if (existing != null)
        {
            corridorRoot = existing.transform.parent != null ? existing.transform.parent : existing.transform;
            return true;
        }

        if (corridorPrefab != null)
        {
            corridorRoot = Instantiate(corridorPrefab).transform;
            corridorRoot.name = corridorPrefab.name;
            return true;
        }
        return false;
    }

    static void DisableDemoObjects()
    {
        foreach (CorridorWalkthrough walk in FindObjectsOfType<CorridorWalkthrough>(true))
        {
            Debug.LogWarning($"CorridorHomeStage: disabling demo player '{walk.name}'.");
            walk.gameObject.SetActive(false);
        }
        foreach (CorridorDemoWater demoWater in FindObjectsOfType<CorridorDemoWater>(true))
        {
            demoWater.enabled = false;
        }
    }
}
