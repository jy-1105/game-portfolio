using System.Collections.Generic;
using CorridorHospital;
using UnityEngine;
using UnityEngine.Audio;

// 分岐先の部屋に入ったら両室の入口を、合流地点を抜けたら出口を閉じる。
public class HospitalChoiceDoorCloser : MonoBehaviour
{
    public HospitalStage stage;
    public Transform player;

    [Header("出入口")]
    [Tooltip("分岐点または合流点から、廊下側の出入口までの距離（m）。")]
    public float doorwayOffset = 1.5f;
    public float doorWidth = 1.8f;
    public float doorHeight = 2.3f;
    public float doorThickness = 0.08f;

    [Header("扉を閉じる条件")]
    [Tooltip("合流点を過ぎた後、各出入口からこの距離（m）以上離れると扉を閉じる。")]
    public float clearance = 1.3f;
    [Tooltip("出口から合流側へこの距離（m）出たら、すぐに出口を閉じる。もう一方の部屋へ戻れないようにする。")]
    public float exitMargin = 0.7f;
    [Tooltip("扉が閉まる見た目の時間（秒）。当たり判定は閉じ始めた瞬間から有効。")]
    public float closeSeconds = 0.25f;
    [Tooltip("扉のマテリアル。未設定なら淡い灰緑色を使う。")]
    public Material doorMaterial;
    public Color fallbackColor = new Color(0.60f, 0.70f, 0.68f);
    public AudioClip closeClip;
    [Range(0f, 1f)] public float closeVolume = 0.5f;

    class Door
    {
        public Transform leaf;
        public BoxCollider collider;
        public Vector3 closedLocal, openLocal;
        public Vector3 intoRoom;  // 通路から室内へ向かうステージ内の方向
        public bool entrance;  // 入口は分岐側、出口は合流側
        public bool closed;
        public float closeTime;
    }

    class Section
    {
        public string choiceId;
        public int stepIndex;
        public readonly List<Door> doors = new List<Door>();
        public bool entrancesClosed, closed;
        public Door armedExit;  // 室内側で出口の直前にいた扉。そこを外へ抜けたら閉じる。
    }

    readonly List<Section> sections = new List<Section>();
    Material runtimeMaterial;
    Transform root;
    AudioMixerGroup sfxGroup;

    public int SectionCount => sections.Count;
    public int DoorCount
    {
        get
        {
            int count = 0;
            foreach (var section in sections)
                count += section.doors.Count;
            return count;
        }
    }
    public bool IsClosed(int index) => index >= 0 && index < sections.Count && sections[index].closed;
    public bool EntrancesClosed(int index) => index >= 0 && index < sections.Count && sections[index].entrancesClosed;
    public string SectionName(int index) => sections[index].choiceId;
    /// <summary>閉じた扉の中心をワールド座標で返す。</summary>
    public Vector3 DoorCenter(int section, int door) => root.TransformPoint(sections[section].doors[door].closedLocal);
    public int DoorsIn(int section) => sections[section].doors.Count;

    void Start()
    {
        if (stage == null) stage = FindObjectOfType<HospitalStage>();
        if (player == null)
        {
            var bridge = FindObjectOfType<HospitalGameBridge>();
            if (bridge != null) player = bridge.player;
        }
        if (stage == null || player == null || stage.Definition == null) { enabled = false; return; }
        stage.onReset.AddListener(OpenAll);
        var mixer = Resources.Load<AudioMixer>("CupCaperAudioMixer");
        var groups = mixer != null ? mixer.FindMatchingGroups("SFX") : null;
        if (groups != null && groups.Length > 0) sfxGroup = groups[0];
        Build();
    }

    void OnDestroy()
    {
        if (stage != null) stage.onReset.RemoveListener(OpenAll);
        if (runtimeMaterial != null) Destroy(runtimeMaterial);
    }

    void Build()
    {
        root = new GameObject("Choice room doors (closed behind the player)").transform;
        root.SetParent(stage.transform, false);
        Material material = doorMaterial;
        if (material == null)
        {
            runtimeMaterial = new Material(Shader.Find("Standard")) { color = fallbackColor };
            runtimeMaterial.SetFloat("_Glossiness", 0.35f);
            material = runtimeMaterial;
        }

        HospitalDefinition definition = stage.Definition;
        if (definition.sequence == null) return;
        for (int i = 0; i < definition.sequence.Length; i++)
        {
            HospitalSequenceStep step = definition.sequence[i];
            if (step == null || step.kind != "choice") continue;
            HospitalChoice choice = definition.Choice(step.id);
            if (choice == null) continue;
            var section = new Section { choiceId = choice.id, stepIndex = i };
            foreach (string routeId in new[] { choice.leftRoute, choice.rightRoute })
            {
                HospitalRoute route = definition.Route(routeId);
                if (route == null || route.points == null || route.points.Length < 2) continue;
                int last = route.points.Length - 1;
                // 入口は分岐から最初の区間へ、出口は合流から最後の区間へさかのぼる。
                AddDoor(section, route.points[0].Value, route.points[1].Value - route.points[0].Value, material, true);
                AddDoor(section, route.points[last].Value, route.points[last - 1].Value - route.points[last].Value, material, false);
            }
            if (section.doors.Count > 0) sections.Add(section);
        }
    }

    void AddDoor(Section section, Vector3 node, Vector3 toward, Material material, bool entrance)
    {
        toward.y = 0f;
        if (toward.sqrMagnitude < 0.0001f) return;
        toward.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, toward);
        Vector3 center = node + toward * doorwayOffset + Vector3.up * (doorHeight * 0.5f);

        var leaf = GameObject.CreatePrimitive(PrimitiveType.Cube);
        leaf.name = section.choiceId + " door " + (toward.x > 0.5f ? "E" : toward.x < -0.5f ? "W" : toward.z > 0f ? "N" : "S") + " @" + node.x.ToString("0") + "," + node.z.ToString("0");
        leaf.transform.SetParent(root, false);
        leaf.transform.localRotation = Quaternion.LookRotation(toward, Vector3.up);
        leaf.transform.localScale = new Vector3(doorWidth + 0.1f, doorHeight, doorThickness);
        var renderer = leaf.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var collider = leaf.GetComponent<BoxCollider>();
        collider.enabled = false;

        var door = new Door { leaf = leaf.transform, collider = collider, intoRoom = toward, entrance = entrance };
        door.closedLocal = center;
        door.openLocal = center + side * (doorWidth + 0.15f);
        leaf.transform.localPosition = door.openLocal;
        leaf.SetActive(false);
        section.doors.Add(door);
    }

    void Update()
    {
        if (player == null || stage == null || !stage.IsReady) return;
        Vector3 local = root.InverseTransformPoint(player.position);
        foreach (var section in sections)
        {
            if (!section.entrancesClosed && stage.SequenceIndex >= section.stepIndex && InsideRoom(section, local))
            {
                section.entrancesClosed = true;
                CloseDoors(section, true);
            }
            // 部屋から出口を抜けた瞬間、または（念のため）合流点を過ぎて出入口から離れたときに閉じる。
            bool leftRoom = section.entrancesClosed && LeftRoomThroughExit(section, local);
            if (!section.closed && (leftRoom || (stage.SequenceIndex > section.stepIndex && PlayerClear(section, local))))
            {
                section.closed = true;
                if (!section.entrancesClosed) { section.entrancesClosed = true; CloseDoors(section, true); }
                CloseDoors(section, false);
            }
            foreach (var door in section.doors)
            {
                if (!door.closed) continue;
                float t = Mathf.Clamp01((Time.time - door.closeTime) / Mathf.Max(0.01f, closeSeconds));
                float eased = 1f - (1f - t) * (1f - t);
                door.leaf.localPosition = Vector3.Lerp(door.openLocal, door.closedLocal, eased);
                // 当たり判定は扉と一緒に動かさず、閉じた位置に置いたままにする。
                door.collider.center = door.leaf.InverseTransformPoint(root.TransformPoint(door.closedLocal));
            }
        }
    }

    // プレイヤーが扉を完全に抜けるまで閉めない。
    bool InsideRoom(Section section, Vector3 local)
    {
        foreach (var door in section.doors)
        {
            if (!door.entrance) continue;
            Vector3 fromDoor = local - door.closedLocal; fromDoor.y = 0f;
            float depth = Vector3.Dot(fromDoor, door.intoRoom);
            Vector3 side = Vector3.Cross(Vector3.up, door.intoRoom);
            float lateral = Mathf.Abs(Vector3.Dot(fromDoor, side));
            if (depth > clearance && depth < 8f && lateral < 4f) return true;
        }
        return false;
    }

    // 室内側で出口の直前にいたあと、同じ出口を合流側へ exitMargin 以上抜けたか。
    // 位置だけで判定すると、反対側の部屋の中も「出口の外」に見えてしまうため順序で見る。
    bool LeftRoomThroughExit(Section section, Vector3 local)
    {
        foreach (var door in section.doors)
        {
            if (door.entrance) continue;
            ExitFrame(door, local, out float depth, out float lateral);
            if (depth > 0f && depth < 3f && lateral < 1.5f) section.armedExit = door;
        }
        if (section.armedExit == null) return false;
        ExitFrame(section.armedExit, local, out float d, out float l);
        return d < -exitMargin && d > -4f && l < 2f;
    }

    static void ExitFrame(Door door, Vector3 local, out float depth, out float lateral)
    {
        Vector3 fromDoor = local - door.closedLocal; fromDoor.y = 0f;
        depth = Vector3.Dot(fromDoor, door.intoRoom);
        lateral = Mathf.Abs(Vector3.Dot(fromDoor, Vector3.Cross(Vector3.up, door.intoRoom)));
    }

    bool PlayerClear(Section section, Vector3 local)
    {
        foreach (var door in section.doors)
        {
            if (door.closed) continue;
            Vector3 d = local - door.closedLocal;
            d.y = 0f;
            if (d.sqrMagnitude < clearance * clearance) return false;
        }
        return true;
    }

    void CloseDoors(Section section, bool entrances)
    {
        Door nearest = null;
        foreach (var door in section.doors)
        {
            if (door.entrance != entrances || door.closed) continue;
            door.closed = true;
            door.closeTime = Time.time;
            door.leaf.gameObject.SetActive(true);
            door.leaf.localPosition = door.openLocal;
            // 見た目は滑らせるが、通り抜けは閉じ始めた瞬間から防ぐ。
            door.collider.center = door.leaf.InverseTransformPoint(root.TransformPoint(door.closedLocal));
            door.collider.enabled = true;
            if (nearest == null || (door.leaf.position - player.position).sqrMagnitude < (nearest.leaf.position - player.position).sqrMagnitude) nearest = door;
        }
        if (closeClip == null || nearest == null) return;
        // 閉じた扉のうち最も近い一枚から音を鳴らす。
        var go = new GameObject("Door close sound");
        go.transform.position = root.TransformPoint(nearest.closedLocal);
        var source = go.AddComponent<AudioSource>();
        source.clip = closeClip; source.volume = closeVolume; source.spatialBlend = 0.8f; source.minDistance = 2f; source.maxDistance = 15f;
        if (sfxGroup != null) source.outputAudioMixerGroup = sfxGroup;
        source.Play();
        Destroy(go, closeClip.length + 0.2f);
    }

    public void OpenAll()
    {
        foreach (var section in sections)
        {
            section.closed = section.entrancesClosed = false;
            section.armedExit = null;
            foreach (var door in section.doors)
            {
                door.closed = false;
                door.collider.enabled = false;
                door.collider.center = Vector3.zero;
                door.leaf.localPosition = door.openLocal;
                door.leaf.gameObject.SetActive(false);
            }
        }
    }
}
