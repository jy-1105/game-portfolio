using UnityEngine;

// 試作住宅の床・壁・目標を生成する。順路は前進、右折、左折の順。
public class PrototypeHouseStageBuilder : MonoBehaviour
{
    [Header("通路")]
    [Tooltip("通行できる通路の幅（m）。")]
    public float corridorWidth = 4f;
    public float corridor1Length = 16f;
    public float corridor2Length = 16f;
    public float finalCorridorLength = 12f;
    [Tooltip("曲がり角から横の開口部までの通路の長さ（m）。")]
    public float turnApproachLength = 2f;

    [Header("部屋")]
    public float roomWidth = 8f;
    public float roomDepth = 8f;
    public float goalRoomWidth = 10f;
    public float goalRoomDepth = 8f;

    [Header("壁と扉")]
    public float wallHeight = 3f;
    public float wallThickness = 0.3f;
    public float floorThickness = 0.2f;
    public float doorWidth = 3f;
    public float doorHeight = 2.2f;

    [Header("シーン単体での起動")]
    [Tooltip("起動時にステージを自動生成する。MockupBootstrapから生成するときは無効にする。")]
    public bool buildOnStart = false;

    static readonly Color CorridorFloorColor = new Color(0.72f, 0.62f, 0.48f);
    static readonly Color RoomFloorColor = new Color(0.63f, 0.52f, 0.4f);
    static readonly Color WallColor = new Color(0.88f, 0.86f, 0.82f);
    static readonly Color DoorFrameColor = new Color(0.45f, 0.32f, 0.2f);
    static readonly Color ObstacleColor = new Color(0.95f, 0.5f, 0.15f);
    static readonly Color GoalColor = new Color(0.3f, 0.85f, 0.4f);

    Transform root;

    void Start()
    {
        if (buildOnStart && root == null) BuildStage();
    }

    // 初期位置を返す。プレイヤーは +Z 方向を向いて開始する。
    public Vector3 BuildStage()
    {
        if (root != null) Destroy(root.gameObject);
        root = new GameObject("HouseStage").transform;

        float hallHalfWidth = corridorWidth * 0.5f;
        float roomHalfWidth = roomWidth * 0.5f;
        float turnZoneDepth = turnApproachLength + corridorWidth;

        // 最初の廊下は +Z に進む。
        float firstHallEndZ = corridor1Length;
        float firstRoomEndZ = firstHallEndZ + roomDepth;
        float firstTurnEndZ = firstRoomEndZ + turnZoneDepth;

        // 右折後の廊下は +X に進む。
        float leg2Z = firstTurnEndZ - hallHalfWidth;
        float secondHallStartX = hallHalfWidth;
        float secondHallEndX = secondHallStartX + corridor2Length;
        float secondRoomEndX = secondHallEndX + roomWidth;
        float secondTurnEndX = secondRoomEndX + turnZoneDepth;

        // 左折すると再び +Z に進む。
        float leg3X = secondTurnEndX - hallHalfWidth;
        float lastHallStartZ = leg2Z + hallHalfWidth;
        float lastHallEndZ = lastHallStartZ + finalCorridorLength;
        float goalRoomEndZ = lastHallEndZ + goalRoomDepth;
        float goalHalfWidth = goalRoomWidth * 0.5f;

        // 床が重なってちらつかないよう、区間ごとに辺をそろえる。
        Floor("Floor_StartRoom", -roomHalfWidth, roomHalfWidth, -roomDepth, 0f, RoomFloorColor);
        Floor("Floor_Corridor1", -hallHalfWidth, hallHalfWidth, 0f, firstHallEndZ, CorridorFloorColor);
        Floor("Floor_SmallRoom1", -roomHalfWidth, roomHalfWidth, firstHallEndZ, firstRoomEndZ, RoomFloorColor);
        Floor("Floor_TurnCorridor1", -hallHalfWidth, hallHalfWidth, firstRoomEndZ, firstTurnEndZ, CorridorFloorColor);
        Floor("Floor_Corridor2", secondHallStartX, secondHallEndX, leg2Z - hallHalfWidth, leg2Z + hallHalfWidth, CorridorFloorColor);
        Floor("Floor_SmallRoom2", secondHallEndX, secondRoomEndX, leg2Z - roomDepth * 0.5f, leg2Z + roomDepth * 0.5f, RoomFloorColor);
        Floor("Floor_TurnCorridor2", secondRoomEndX, secondTurnEndX, leg2Z - hallHalfWidth, leg2Z + hallHalfWidth, CorridorFloorColor);
        Floor("Floor_FinalCorridor", leg3X - hallHalfWidth, leg3X + hallHalfWidth, lastHallStartZ, lastHallEndZ, CorridorFloorColor);
        Floor("Floor_GoalRoom", leg3X - goalHalfWidth, leg3X + goalHalfWidth, lastHallEndZ, goalRoomEndZ, RoomFloorColor);

        WallX("StartRoom_S", -roomDepth, -roomHalfWidth, roomHalfWidth);
        WallZ("StartRoom_W", -roomHalfWidth, -roomDepth, 0f);
        WallZ("StartRoom_E", roomHalfWidth, -roomDepth, 0f);
        WallXWithDoor("StartRoom_N", 0f, -roomHalfWidth, roomHalfWidth, 0f);

        WallZ("Corridor1_W", -hallHalfWidth, 0f, firstHallEndZ);
        WallZ("Corridor1_E", hallHalfWidth, 0f, firstHallEndZ);

        WallXWithDoor("SmallRoom1_S", firstHallEndZ, -roomHalfWidth, roomHalfWidth, 0f);
        WallZ("SmallRoom1_W", -roomHalfWidth, firstHallEndZ, firstRoomEndZ);
        WallZ("SmallRoom1_E", roomHalfWidth, firstHallEndZ, firstRoomEndZ);
        WallXWithDoor("SmallRoom1_N", firstRoomEndZ, -roomHalfWidth, roomHalfWidth, 0f);

        // 右折用の開口を東側に取り、北側を行き止まりにする。
        WallZ("TurnCorridor1_W", -hallHalfWidth, firstRoomEndZ, firstTurnEndZ);
        WallZ("TurnCorridor1_E", hallHalfWidth, firstRoomEndZ, firstTurnEndZ - corridorWidth);
        WallX("TurnCorridor1_DeadEnd", firstTurnEndZ, -hallHalfWidth, hallHalfWidth);

        WallX("Corridor2_S", leg2Z - hallHalfWidth, secondHallStartX, secondHallEndX);
        WallX("Corridor2_N", leg2Z + hallHalfWidth, secondHallStartX, secondHallEndX);

        WallZWithDoor("SmallRoom2_W", secondHallEndX, leg2Z - roomDepth * 0.5f, leg2Z + roomDepth * 0.5f, leg2Z);
        WallX("SmallRoom2_S", leg2Z - roomDepth * 0.5f, secondHallEndX, secondRoomEndX);
        WallX("SmallRoom2_N", leg2Z + roomDepth * 0.5f, secondHallEndX, secondRoomEndX);
        WallZWithDoor("SmallRoom2_E", secondRoomEndX, leg2Z - roomDepth * 0.5f, leg2Z + roomDepth * 0.5f, leg2Z);

        // 左折用の開口を北側に取り、東側を行き止まりにする。
        WallX("TurnCorridor2_S", leg2Z - hallHalfWidth, secondRoomEndX, secondTurnEndX);
        WallX("TurnCorridor2_N", leg2Z + hallHalfWidth, secondRoomEndX, secondTurnEndX - corridorWidth);
        WallZ("TurnCorridor2_DeadEnd", secondTurnEndX, leg2Z - hallHalfWidth, leg2Z + hallHalfWidth);

        WallZ("FinalCorridor_W", leg3X - hallHalfWidth, lastHallStartZ, lastHallEndZ);
        WallZ("FinalCorridor_E", leg3X + hallHalfWidth, lastHallStartZ, lastHallEndZ);

        WallXWithDoor("GoalRoom_S", lastHallEndZ, leg3X - goalHalfWidth, leg3X + goalHalfWidth, leg3X);
        WallZ("GoalRoom_W", leg3X - goalHalfWidth, lastHallEndZ, goalRoomEndZ);
        WallZ("GoalRoom_E", leg3X + goalHalfWidth, lastHallEndZ, goalRoomEndZ);
        WallX("GoalRoom_N", goalRoomEndZ, leg3X - goalHalfWidth, leg3X + goalHalfWidth);

        // 障害物を通路の中央に置き、通過時に水を消費させる。
        Obstacle("Obstacle_Box", new Vector3(0f, 0.5f, firstHallEndZ * 0.5f), new Vector3(1.2f, 1f, 1.2f));
        Obstacle("Obstacle_Chair", new Vector3((secondHallStartX + secondHallEndX) * 0.5f, 0.45f, leg2Z), new Vector3(1f, 0.9f, 1f));
        Obstacle("Obstacle_LowTable", new Vector3(leg3X, 0.35f, (lastHallStartZ + lastHallEndZ) * 0.5f), new Vector3(1.6f, 0.7f, 1.2f));

        // 装飾は進路から外し、当たり判定を持たせない。
        Decoration("Deco_Table", new Vector3(-roomHalfWidth + 1.4f, 0.4f, -roomDepth * 0.5f), new Vector3(1.4f, 0.8f, 0.9f), new Color(0.42f, 0.3f, 0.2f));
        Decoration("Deco_Plant", new Vector3(roomHalfWidth - 1f, 0.5f, -1.5f), new Vector3(0.5f, 1f, 0.5f), new Color(0.3f, 0.55f, 0.3f));
        Decoration("Deco_Shelf", new Vector3(roomHalfWidth - 0.7f, 0.75f, firstHallEndZ + roomDepth * 0.5f), new Vector3(0.9f, 1.5f, 1.8f), new Color(0.35f, 0.28f, 0.22f));
        Decoration("Deco_Sofa", new Vector3((secondHallEndX + secondRoomEndX) * 0.5f, 0.4f, leg2Z + roomDepth * 0.5f - 0.6f), new Vector3(2.4f, 0.8f, 1f), new Color(0.35f, 0.4f, 0.55f));
        Decoration("Deco_Sideboard", new Vector3(leg3X + goalHalfWidth - 0.55f, 0.45f, lastHallEndZ + goalRoomDepth * 0.5f), new Vector3(0.9f, 0.9f, 2.2f), new Color(0.4f, 0.3f, 0.22f));

        GoalTrigger(new Vector3(leg3X, 1f, goalRoomEndZ - 2f), new Vector3(corridorWidth, 2f, 2f));

        return new Vector3(0f, 0f, -roomDepth + 2f);
    }

    void Floor(string name, float xMin, float xMax, float zMin, float zMax, Color color)
    {
        CreateBox(name,
            new Vector3((xMin + xMax) * 0.5f, -floorThickness * 0.5f, (zMin + zMax) * 0.5f),
            new Vector3(xMax - xMin, floorThickness, zMax - zMin),
            color);
    }

    void WallX(string name, float z, float xMin, float xMax)
    {
        if (xMax - xMin < 0.01f) return;
        Solid(name,
            new Vector3((xMin + xMax) * 0.5f, wallHeight * 0.5f, z),
            new Vector3(xMax - xMin, wallHeight, wallThickness));
    }

    void WallZ(string name, float x, float zMin, float zMax)
    {
        if (zMax - zMin < 0.01f) return;
        Solid(name,
            new Vector3(x, wallHeight * 0.5f, (zMin + zMax) * 0.5f),
            new Vector3(wallThickness, wallHeight, zMax - zMin));
    }

    void WallXWithDoor(string name, float z, float xMin, float xMax, float doorCenterX)
    {
        float doorHalf = doorWidth * 0.5f;
        WallX(name + "_L", z, xMin, doorCenterX - doorHalf);
        WallX(name + "_R", z, doorCenterX + doorHalf, xMax);
        Solid(name + "_Lintel",
            new Vector3(doorCenterX, (doorHeight + wallHeight) * 0.5f, z),
            new Vector3(doorWidth, wallHeight - doorHeight, wallThickness));
        DoorFrame(name + "_Frame",
            new Vector3(doorCenterX - doorHalf + 0.11f, 0f, z),
            new Vector3(doorCenterX + doorHalf - 0.11f, 0f, z),
            alongX: true);
    }

    void WallZWithDoor(string name, float x, float zMin, float zMax, float doorCenterZ)
    {
        float doorHalf = doorWidth * 0.5f;
        WallZ(name + "_L", x, zMin, doorCenterZ - doorHalf);
        WallZ(name + "_R", x, doorCenterZ + doorHalf, zMax);
        Solid(name + "_Lintel",
            new Vector3(x, (doorHeight + wallHeight) * 0.5f, doorCenterZ),
            new Vector3(wallThickness, wallHeight - doorHeight, doorWidth));
        DoorFrame(name + "_Frame",
            new Vector3(x, 0f, doorCenterZ - doorHalf + 0.11f),
            new Vector3(x, 0f, doorCenterZ + doorHalf - 0.11f),
            alongX: false);
    }

    // ドア枠にも壁判定を付ける。
    void DoorFrame(string name, Vector3 postA, Vector3 postB, bool alongX)
    {
        Vector3 postSize = alongX
            ? new Vector3(0.22f, doorHeight + 0.08f, wallThickness + 0.12f)
            : new Vector3(wallThickness + 0.12f, doorHeight + 0.08f, 0.22f);

        GameObject post0 = Solid(name + "_Post0", postA + Vector3.up * (postSize.y * 0.5f), postSize);
        post0.GetComponent<Renderer>().material = CreateColoredMaterial(DoorFrameColor);
        GameObject post1 = Solid(name + "_Post1", postB + Vector3.up * (postSize.y * 0.5f), postSize);
        post1.GetComponent<Renderer>().material = CreateColoredMaterial(DoorFrameColor);

        Vector3 headerCenter = (postA + postB) * 0.5f + Vector3.up * (doorHeight + 0.11f);
        Vector3 headerSize = alongX
            ? new Vector3(Mathf.Abs(postB.x - postA.x) + 0.22f, 0.22f, wallThickness + 0.12f)
            : new Vector3(wallThickness + 0.12f, 0.22f, Mathf.Abs(postB.z - postA.z) + 0.22f);
        GameObject header = Solid(name + "_Header", headerCenter, headerSize);
        header.GetComponent<Renderer>().material = CreateColoredMaterial(DoorFrameColor);
    }

    void Obstacle(string name, Vector3 center, Vector3 size)
    {
        GameObject go = CreateBox(name, center, size, ObstacleColor);
        go.GetComponent<BoxCollider>().isTrigger = true;
        go.AddComponent<ObstacleMarker>();
        TrySetTag(go, "Obstacle");
    }

    void Decoration(string name, Vector3 center, Vector3 size, Color color)
    {
        GameObject go = CreateBox(name, center, size, color);
        Destroy(go.GetComponent<Collider>());
    }

    void GoalTrigger(Vector3 center, Vector3 size)
    {
        GameObject go = CreateBox("Goal", center, size, GoalColor);
        go.GetComponent<BoxCollider>().isTrigger = true;
        go.AddComponent<GoalMarker>();
        TrySetTag(go, "Goal");
    }

    GameObject Solid(string name, Vector3 center, Vector3 size)
    {
        GameObject go = CreateBox(name, center, size, WallColor);
        go.AddComponent<WallMarker>();
        TrySetTag(go, "Wall");
        return go;
    }

    GameObject CreateBox(string name, Vector3 center, Vector3 size, Color color)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(root, false);
        go.transform.position = center;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().material = CreateColoredMaterial(color);
        return go;
    }

    // 有効な描画パイプラインに対応するシェーダーを使う。
    static Material CreateColoredMaterial(Color color)
    {
        bool srpActive = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null;
        Shader shader = srpActive
            ? Shader.Find("Universal Render Pipeline/Lit")
            : Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Legacy Shaders/Diffuse");

        Material mat = new Material(shader);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.color = color;
        return mat;
    }

    // タグは補助情報。タグ未登録でもマーカーによる判定は機能する。
    static void TrySetTag(GameObject go, string tag)
    {
        try { go.tag = tag; }
        catch (UnityException) { }
    }
}
