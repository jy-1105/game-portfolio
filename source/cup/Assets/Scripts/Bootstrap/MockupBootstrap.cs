using UnityEngine;

// 試作用シーンにステージと操作系を生成する。
public class MockupBootstrap : MonoBehaviour
{
    [Header("カップのモデル")]
    [Tooltip("カップのプレハブ。未設定なら円柱を表示する。")]
    public GameObject cupPrefab;

    [Header("移動")]
    public float forwardSpeed = 4f;

    [Header("カメラを基準としたカップの位置")]
    public Vector3 cupHolderLocalPosition = new Vector3(0.3f, -0.14f, 1.0f);
    public Vector3 cupLocalRotationEuler = new Vector3(0f, 90f, 0f);
    [Tooltip("カップを握る一人称視点の手を自動生成する。")]
    public bool showHand = true;

    [Header("カップの寸法に対する水面の大きさ")]
    [Range(0.3f, 1f)] public float waterFillWidthRatio = 0.78f;
    [Range(0.05f, 0.9f)] public float waterRestHeightRatio = 0.38f;
    [Tooltip("水面にLiquid Shaderを使う。シェーダーが見つからない場合は円盤を表示する。")]
    public bool useLiquidShader = true;

    [Header("ゲームバランス")]
    [Tooltip("水量と判定の設定。未設定なら各コンポーネントの初期値を使う。")]
    public GameBalance balance;

    [Header("IMU入力")]
    [Tooltip("有効時はATOMのセンサー、無効時は矢印キーで傾きを入力する。")]
    public bool enableImuIntegration = true;

    [Header("ステージの内装")]
    [Tooltip("床のプレハブ（Int_apt_01_Floor_01）。")]
    public GameObject floorTilePrefab;
    [Tooltip("壁Aのプレハブ（Int_Apt_01_Wall_01）。")]
    public GameObject wallPrefabA;
    [Tooltip("壁Bのプレハブ（Int_Apt_01_Wall_02）。")]
    public GameObject wallPrefabB;

    const float CorridorHalfWidth = 2f;
    const float WallHeight = 3f;
    const float WallThickness = 0.3f;
    const float FloorThickness = 0.2f;

    const float CorridorStartZ = -4f;
    const float CorridorEndZ = 11f;
    const float RoomMinZ = 11f;
    const float RoomMaxZ = 19f;
    const float RoomEndX = 30f;

    static readonly Color FloorColor = new Color(0.78f, 0.72f, 0.6f);
    static readonly Color WallColor = new Color(0.86f, 0.86f, 0.85f);
    static readonly Color ObstacleColor = new Color(0.95f, 0.5f, 0.15f);
    static readonly Color GoalColor = new Color(0.3f, 0.85f, 0.4f);

    void Start()
    {
        EnsureLighting();

        // 配置済みの住宅ステージがあれば自動生成より優先する。
        CorridorHomeStage corridorStage = GetComponent<CorridorHomeStage>();
        if (corridorStage == null) corridorStage = FindObjectOfType<CorridorHomeStage>();
        Vector3 spawnPosition;
        if (corridorStage == null || !corridorStage.TryGetSpawn(out spawnPosition, out _))
        {
            corridorStage = null;
            PrototypeHouseStageBuilder houseBuilder = GetComponent<PrototypeHouseStageBuilder>();
            if (houseBuilder == null) houseBuilder = FindObjectOfType<PrototypeHouseStageBuilder>();
            spawnPosition = houseBuilder != null ? houseBuilder.BuildStage() : BuildStage();
        }

        GameObject player = CupGameFactory.BuildPlayer(spawnPosition, forwardSpeed);
        if (corridorStage != null) corridorStage.PlacePlayer(player);
        Camera cam = CupGameFactory.BuildCamera(player.transform);
        CupGameFactory.CupVisuals cup = CupGameFactory.BuildCup(cam.transform, RigSettings);
        HudController hud = CupGameFactory.BuildHud();

        CupGameFactory.SystemRefs systems = CupGameFactory.BuildSystems(player, cup, hud, enableImuIntegration, balance);
        if (corridorStage != null) corridorStage.Connect(player, cam, systems.manager, hud.refillPromptText);

        // 部屋を反射に映すため、ステージ生成後にプローブを描画する。
        CupGameFactory.BuildReflectionProbe(spawnPosition);
    }

    CupGameFactory.CupRigSettings RigSettings => new CupGameFactory.CupRigSettings
    {
        cupPrefab = cupPrefab,
        cupHolderLocalPosition = cupHolderLocalPosition,
        cupLocalRotationEuler = cupLocalRotationEuler,
        showHand = showHand,
        waterFillWidthRatio = waterFillWidthRatio,
        waterRestHeightRatio = waterRestHeightRatio,
        useLiquidShader = useLiquidShader
    };

    void EnsureLighting()
    {
        if (FindObjectOfType<Light>() != null) return;

        GameObject lightGO = new GameObject("Directional Light");
        Light light = lightGO.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.1f;
        lightGO.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        // 間接光のない試作用シーンで壁や水面が暗くなりすぎないよう、反対側から補助光を当てる。
        GameObject fillLightGO = new GameObject("Fill Light");
        Light fillLight = fillLightGO.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.45f;
        fillLight.color = new Color(0.85f, 0.9f, 1f);
        fillLightGO.transform.rotation = Quaternion.Euler(35f, 150f, 0f);

        RenderSettings.ambientIntensity = 1.6f;
    }

    Vector3 BuildStage()
    {
        Transform stage = new GameObject("Stage").transform;

        float corridorLength = CorridorEndZ - CorridorStartZ;
        float roomMidZ = (RoomMinZ + RoomMaxZ) * 0.5f;
        float roomDepth = RoomMaxZ - RoomMinZ;

        BuildFloor(stage, -CorridorHalfWidth, RoomEndX, CorridorStartZ, RoomMaxZ);

        BuildWallRun(stage, "Wall_Corridor_Left",
            new Vector3(-CorridorHalfWidth, 0f, CorridorStartZ), Vector3.forward, corridorLength,
            Quaternion.Euler(0f, 90f, 0f));
        BuildWallRun(stage, "Wall_Corridor_Right",
            new Vector3(CorridorHalfWidth, 0f, CorridorStartZ), Vector3.forward, corridorLength,
            Quaternion.Euler(0f, -90f, 0f));

        // 曲がり損ねたときに必ず当たるよう、行き止まりの壁を部屋の幅いっぱいに置く。
        BuildWallRun(stage, "Wall_DeadEnd",
            new Vector3(-CorridorHalfWidth, 0f, RoomMaxZ), Vector3.right, RoomEndX + CorridorHalfWidth,
            Quaternion.identity);

        BuildWallRun(stage, "Wall_Room_Far",
            new Vector3(RoomEndX, 0f, RoomMinZ), Vector3.forward, roomDepth,
            Quaternion.Euler(0f, -90f, 0f));

        CreateTrigger("Obstacle_Corridor",
            new Vector3(0f, 0.5f, 4f), new Vector3(1.4f, 1f, 1.2f),
            ObstacleColor, stage, typeof(ObstacleMarker));

        CreateTrigger("Obstacle_Room",
            new Vector3(16f, 1f, roomMidZ), new Vector3(2f, 2f, roomDepth + 1f),
            ObstacleColor, stage, typeof(ObstacleMarker));

        CreateTrigger("Goal",
            new Vector3(RoomEndX - 2f, 1f, roomMidZ), new Vector3(2f, 2f, 4f),
            GoalColor, stage, typeof(GoalMarker));

        return new Vector3(0f, 0f, CorridorStartZ + 2f);
    }

    static GameObject CreateWall(string name, Vector3 position, Vector3 scale, Transform parent)
    {
        GameObject go = CupGameFactory.CreateBox(name, position, scale, WallColor, parent);
        go.AddComponent<WallMarker>();
        return go;
    }

    static GameObject CreateTrigger(string name, Vector3 position, Vector3 scale, Color color, Transform parent, System.Type markerType)
    {
        GameObject go = CupGameFactory.CreateBox(name, position, scale, color, parent);
        go.GetComponent<BoxCollider>().isTrigger = true;
        go.AddComponent(markerType);
        return go;
    }

    void BuildFloor(Transform parent, float minX, float maxX, float minZ, float maxZ)
    {
        if (floorTilePrefab == null)
        {
            CupGameFactory.CreateBox("Floor",
                new Vector3((minX + maxX) * 0.5f, -FloorThickness * 0.5f, (minZ + maxZ) * 0.5f),
                new Vector3(maxX - minX, FloorThickness, maxZ - minZ),
                FloorColor, parent);
            return;
        }

        Transform floorParent = new GameObject("Floor").transform;
        floorParent.SetParent(parent, false);

        float z = minZ;
        int safety = 0;
        while (z < maxZ - 0.01f && safety < 600)
        {
            float rowDepth = 0f;
            float x = minX;
            while (x < maxX - 0.01f && safety < 600)
            {
                safety++;
                GameObject tile = Instantiate(floorTilePrefab, floorParent);
                tile.name = "FloorTile";
                tile.transform.rotation = Quaternion.identity;
                tile.transform.position = new Vector3(x, 0f, z);

                Bounds b = CupGameFactory.GetWorldBounds(tile);
                tile.transform.position += new Vector3(x - b.min.x, -b.min.y, z - b.min.z);

                b = CupGameFactory.GetWorldBounds(tile);
                rowDepth = b.size.z;
                x = b.max.x;
            }
            z += rowDepth > 0.01f ? rowDepth : (maxZ - z);
        }
    }

    void BuildWallRun(Transform parent, string name, Vector3 start, Vector3 axis, float length, Quaternion rotation)
    {
        if (wallPrefabA == null && wallPrefabB == null)
        {
            Vector3 center = start + axis * (length * 0.5f) + Vector3.up * (WallHeight * 0.5f);
            Vector3 size = (axis == Vector3.forward)
                ? new Vector3(WallThickness, WallHeight, length)
                : new Vector3(length, WallHeight, WallThickness);
            CreateWall(name, center, size, parent);
            return;
        }

        Transform runParent = new GameObject(name).transform;
        runParent.SetParent(parent, false);

        Vector3 perpAxis = new Vector3(axis.z, 0f, axis.x);
        float cursor = 0f;
        int index = 0;
        int safety = 0;
        while (cursor < length - 0.01f && safety < 100)
        {
            safety++;
            GameObject prefab = PickAlternating(wallPrefabA, wallPrefabB, index++);

            // Bの壁は元メッシュの向きが逆なので、表面をそろえるために反転する。
            Quaternion segRotation = (prefab == wallPrefabB) ? rotation * Quaternion.Euler(0f, 180f, 0f) : rotation;

            GameObject seg = Instantiate(prefab, runParent);
            seg.name = "WallSeg";
            seg.transform.rotation = segRotation;
            seg.transform.position = start + axis * cursor;

            // ピボットの違いに左右されないよう、描画境界を基準に壁をつなぐ。
            Bounds b = CupGameFactory.GetWorldBounds(seg);
            float axisMin = Vector3.Dot(b.min - start, axis);
            float perpOffset = Vector3.Dot(b.center - start, perpAxis);
            seg.transform.position += axis * (cursor - axisMin) - perpAxis * perpOffset + Vector3.up * (-b.min.y);

            // 実際に衝突を受ける子オブジェクトにも壁の印を付ける。
            foreach (Collider col in seg.GetComponentsInChildren<Collider>())
            {
                if (col.gameObject.GetComponent<WallMarker>() == null)
                {
                    col.gameObject.AddComponent<WallMarker>();
                }
            }

            b = CupGameFactory.GetWorldBounds(seg);
            float advanced = Vector3.Dot(b.max - start, axis);
            cursor = advanced > cursor + 0.01f ? advanced : length; // 幅がない部品で繰り返しが止まらなくなるのを防ぐ。
        }
    }

    static GameObject PickAlternating(GameObject a, GameObject b, int index)
    {
        if (a != null && b != null) return (index % 2 == 0) ? a : b;
        return a != null ? a : b;
    }
}
