using System.Collections.Generic;
using CorridorHomeChoices;
using UnityEngine;

// 家の分岐を抜けたら、合流地点で両方の部屋の出入口を閉じる。
public class ChoiceRoomDoorCloser : MonoBehaviour
{
    public ChoiceRouteAssist assist;
    public Transform player;
    public CorridorStageProgress stage;

    [Tooltip("扉を閉じ始める合流点からの距離（m）。")]
    public float triggerRadius = 0.6f;
    [Tooltip("部屋の出口の扉面から合流側へこの距離（m）入ったら、すぐに閉じる。もう一方の部屋へ戻れないようにする。")]
    public float exitMargin = 0.7f;
    [Tooltip("扉が閉まる見た目の時間（秒）。当たり判定は閉じ始めた瞬間から有効。")]
    public float closeSeconds = 0.25f;
    public float doorThickness = 0.06f;
    [Tooltip("扉のマテリアル。未設定なら木目調の色を使う。")]
    public Material doorMaterial;
    public Color fallbackColor = new Color(0.36f, 0.25f, 0.17f);
    public AudioClip closeClip;
    [Range(0f, 1f)] public float closeVolume = 0.5f;

    class Door
    {
        public Transform leaf;
        public BoxCollider collider;
        public Vector3 closedLocal, openLocal;
        public bool atMerge;      // 合流側（部屋の出口）の扉
        public Vector2 dir;       // 合流点から扉へ向かう向き＝部屋の内側（space 座標）
        public Vector2 center;    // 扉の中心（space 座標）
    }

    class Section
    {
        public string name;
        public Vector2 merge, onward;
        public readonly List<Door> doors = new List<Door>();
        public bool closed;
        public float closeTime;
        public Door armedExit;  // 室内側で出口の直前にいた扉。そこを外へ抜けたら閉じる。
    }

    readonly List<Section> sections = new List<Section>();
    Material runtimeMaterial;
    Transform root;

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
    public string SectionName(int index) => sections[index].name;

    void Start()
    {
        if (assist == null) assist = FindObjectOfType<ChoiceRouteAssist>();
        if (stage == null) stage = FindObjectOfType<CorridorStageProgress>();
        if (player == null)
        {
            var contact = FindObjectOfType<CorridorContact>();
            if (contact != null) player = contact.transform;
        }
        if (assist == null || assist.space == null || player == null) { enabled = false; return; }
        if (stage != null) stage.onReset.AddListener(OpenAll);
        Build();
    }

    void OnDestroy()
    {
        if (stage != null) stage.onReset.RemoveListener(OpenAll);
        if (runtimeMaterial != null) Destroy(runtimeMaterial);
    }

    void Build()
    {
        Transform space = assist.space;
        root = new GameObject("Room doors (closed behind the player)").transform;
        root.SetParent(space, false);
        Material material = doorMaterial;
        if (material == null)
        {
            runtimeMaterial = new Material(Shader.Find("Standard")) { color = fallbackColor };
            material = runtimeMaterial;
        }

        var nodes = assist.nodes;
        foreach (var merge in nodes)
        {
            if (merge.name == null || !merge.name.EndsWith(" Merge")) continue;
            string prefix = merge.name.Substring(0, merge.name.Length - " Merge".Length);
            var section = new Section { name = prefix, merge = merge.position };
            foreach (var junction in nodes)
            {
                if (junction.name != prefix + " Junction") continue;
                foreach (Vector2 dir in Directions(junction.exits))
                    AddDoor(section, junction.position, dir, material);
            }
            var mergeExits = Directions(merge.exits);
            Vector2 onward = mergeExits.Count > 0 ? mergeExits[0] : Vector2.zero;
            section.onward = onward;
            foreach (Vector2 dir in new[] { Vector2.up, Vector2.right, Vector2.down, Vector2.left })
                if (Mathf.Abs(Vector2.Dot(dir, onward)) < 0.5f && AddDoor(section, merge.position, dir, material))
                {
                    Door exit = section.doors[section.doors.Count - 1];
                    exit.atMerge = true;
                    exit.dir = dir;
                    Vector3 closedInSpace = space.InverseTransformPoint(root.TransformPoint(exit.closedLocal));
                    exit.center = new Vector2(closedInSpace.x, closedInSpace.z);
                }
            if (section.doors.Count > 0) sections.Add(section);
        }
    }

    static List<Vector2> Directions(ChoiceRouteAssist.Exit exits)
    {
        var list = new List<Vector2>();
        if ((exits & ChoiceRouteAssist.Exit.North) != 0) list.Add(Vector2.up);
        if ((exits & ChoiceRouteAssist.Exit.East) != 0) list.Add(Vector2.right);
        if ((exits & ChoiceRouteAssist.Exit.South) != 0) list.Add(Vector2.down);
        if ((exits & ChoiceRouteAssist.Exit.West) != 0) list.Add(Vector2.left);
        return list;
    }

    bool AddDoor(Section section, Vector2 node, Vector2 dir, Material material)
    {
        Transform space = assist.space;
        Vector3 forward = space.TransformDirection(new Vector3(dir.x, 0f, dir.y));
        Vector3 side = Vector3.Cross(Vector3.up, forward);
        Vector3 origin = space.TransformPoint(new Vector3(node.x, 1.2f, node.y));

        // 開口部の両脇に光線を飛ばし、手前の壁面を基準にする。
        float wall = float.MaxValue;
        foreach (float s in new[] { -0.75f, 0.75f })
            if (Cast(origin + side * s, forward, 4f, out float d)) wall = Mathf.Min(wall, d);
        if (wall == float.MaxValue) return false;
        // 中央まで壁が続く場所には扉を作らない。
        if (Cast(origin, forward, wall + 0.4f, out float _)) return false;

        float right = MeasureOpeningFromCenter(origin, side, forward, wall);
        float left = MeasureOpeningFromCenter(origin, -side, forward, wall);
        float width = left + right + 0.1f;
        float center = (right - left) * 0.5f;

        Vector3 floor = space.TransformPoint(new Vector3(node.x, 0f, node.y)) + forward * (wall + 0.06f) + side * center;
        float height = 2.2f;
        if (Physics.Raycast(floor + Vector3.up * 0.5f, Vector3.up, out RaycastHit top, 4f, ~0, QueryTriggerInteraction.Ignore))
            height = Mathf.Clamp(0.5f + top.distance, 1.8f, 2.6f);

        var leaf = GameObject.CreatePrimitive(PrimitiveType.Cube);
        leaf.name = section.name + " door " + (dir.x > 0 ? "E" : dir.x < 0 ? "W" : dir.y > 0 ? "N" : "S");
        leaf.transform.SetParent(root, true);
        leaf.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
        leaf.transform.localScale = new Vector3(width, height, doorThickness);
        leaf.GetComponent<Renderer>().sharedMaterial = material;
        var collider = leaf.GetComponent<BoxCollider>();
        collider.enabled = false;

        var door = new Door { leaf = leaf.transform, collider = collider };
        door.closedLocal = root.InverseTransformPoint(floor + Vector3.up * (height * 0.5f));
        door.openLocal = root.InverseTransformPoint(floor + Vector3.up * (height * 0.5f) + side * (width + 0.05f));
        leaf.transform.localPosition = door.openLocal;
        leaf.SetActive(false);
        section.doors.Add(door);
        return true;
    }

    float MeasureOpeningFromCenter(Vector3 origin, Vector3 side, Vector3 forward, float wallDistance)
    {
        const float step = 0.05f;
        float lastOpenOffset = 0f;
        for (float offset = step; offset <= 1f; offset += step)
        {
            if (Cast(origin + side * offset, forward, wallDistance + step, out _)) break;
            lastOpenOffset = offset;
        }
        return lastOpenOffset;
    }

    bool Cast(Vector3 from, Vector3 dir, float length, out float distance)
    {
        distance = 0f;
        foreach (var hit in Physics.RaycastAll(from, dir, length, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.attachedRigidbody != null && !hit.collider.attachedRigidbody.isKinematic) continue;
            if (hit.collider.GetComponentInParent<CorridorChild>() != null) continue;
            if (player != null && hit.collider.transform.IsChildOf(player)) continue;
            if (root != null && hit.collider.transform.IsChildOf(root)) continue;
            if (distance == 0f || hit.distance < distance) distance = hit.distance;
        }
        return distance > 0f;
    }

    void Update()
    {
        if (player == null) return;
        Vector3 local = assist.space.InverseTransformPoint(player.position);
        Vector2 here = new Vector2(local.x, local.z);
        foreach (var section in sections)
        {
            if (!section.closed && ((here - section.merge).sqrMagnitude <= triggerRadius * triggerRadius || LeftRoom(section, here))) Close(section);
            if (!section.closed) continue;
            float t = Mathf.Clamp01((Time.time - section.closeTime) / Mathf.Max(0.01f, closeSeconds));
            float eased = 1f - (1f - t) * (1f - t);
            foreach (var door in section.doors)
            {
                door.leaf.localPosition = Vector3.Lerp(door.openLocal, door.closedLocal, eased);
                // 当たり判定は扉と一緒に動かさず、閉じた位置に置いたままにする。
                door.collider.center = door.leaf.InverseTransformPoint(root.TransformPoint(door.closedLocal));
            }
        }
    }

    // 室内側で出口の直前にいたあと、同じ出口を合流側へ exitMargin 以上抜けたか。
    // 位置だけで判定すると別の部屋の中を「外」と取り違えることがあるため順序で見る。
    bool LeftRoom(Section section, Vector2 here)
    {
        foreach (var door in section.doors)
        {
            if (!door.atMerge) continue;
            ExitFrame(door, here, out float depth, out float lateral);
            if (depth > 0f && depth < 3f && lateral < 1.5f) section.armedExit = door;
        }
        if (section.armedExit == null) return false;
        ExitFrame(section.armedExit, here, out float d, out float l);
        return d < -exitMargin && d > -4f && l < 2f;
    }

    static void ExitFrame(Door door, Vector2 here, out float depth, out float lateral)
    {
        Vector2 fromDoor = here - door.center;
        depth = Vector2.Dot(fromDoor, door.dir);
        lateral = Mathf.Abs(Vector2.Dot(fromDoor, new Vector2(-door.dir.y, door.dir.x)));
    }

    void Close(Section section)
    {
        section.closed = true;
        section.closeTime = Time.time;
        foreach (var door in section.doors)
        {
            door.leaf.gameObject.SetActive(true);
            door.leaf.localPosition = door.openLocal;
            // 見た目は滑らせるが、通り抜けは閉じ始めた瞬間から防ぐ。
            door.collider.center = door.leaf.InverseTransformPoint(root.TransformPoint(door.closedLocal));
            door.collider.enabled = true;
        }
        if (closeClip != null && section.doors.Count > 0)
        {
            // 複数の扉が同時に閉じても、音は最も近い扉から一度だけ鳴らす。
            Door nearest = section.doors[0];
            foreach (var door in section.doors)
                if ((door.leaf.position - player.position).sqrMagnitude < (nearest.leaf.position - player.position).sqrMagnitude) nearest = door;
            var go = new GameObject("Door close sound");
            go.transform.position = root.TransformPoint(nearest.closedLocal);
            var source = go.AddComponent<AudioSource>();
            source.clip = closeClip;
            source.volume = closeVolume;
            source.spatialBlend = 0.8f;
            source.minDistance = 2f;
            source.maxDistance = 15f;
            source.Play();
            Destroy(go, closeClip.length + 0.2f);
        }
    }

    public void OpenAll()
    {
        foreach (var section in sections)
        {
            section.closed = false;
            section.armedExit = null;
            foreach (var door in section.doors)
            {
                door.collider.enabled = false;
                door.collider.center = Vector3.zero;
                door.leaf.localPosition = door.openLocal;
                door.leaf.gameObject.SetActive(false);
            }
        }
    }
}
