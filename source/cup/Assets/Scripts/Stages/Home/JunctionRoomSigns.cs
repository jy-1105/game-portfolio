using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

// 家と病院の分岐で、正面の壁に左右の行き先を表示する。
public class JunctionRoomSigns : MonoBehaviour
{
    [Serializable]
    public class Entry
    {
        public string id;
        [Tooltip("通路が分岐する位置（ワールド座標）。")]
        public Vector3 junction;
        [Tooltip("分岐点に入るときの進行方向（ワールド座標）。")]
        public Vector3 approach = Vector3.forward;
        public string leftName, rightName;
    }

    public Entry[] entries = new Entry[0];
    public TMP_FontAsset font;

    [Header("外観")]
    [Tooltip("分岐点を基準とした案内板の中心の高さ（m）。")]
    public float height = 1.62f;
    [Tooltip("壁の中央から案内板の中心までの横距離（m）。")]
    public float lateral = 0.84f;
    public Vector2 plateSize = new Vector2(0.72f, 0.40f);
    public Color plateColor = new Color(0.10f, 0.12f, 0.14f);
    public Color textColor = Color.white;
    [Tooltip("案内板の内側の余白（m）。")]
    public float padding = 0.04f;
    [Tooltip("案内板の外側にある矢印欄の幅（m）。")]
    public float arrowWidth = 0.13f;
    [Tooltip("矢印と部屋名の間隔（m）。")]
    public float nameGap = 0.05f;
    [Tooltip("部屋名の最大文字サイズ（TextMeshProのワールド単位）。")]
    public float maxNameSize = 1.7f;

    readonly List<GameObject> built = new List<GameObject>();
    Material plateMaterial;

    public int SignCount => built.Count;

    void Start()
    {
        plateMaterial = new Material(Shader.Find("Standard")) { color = plateColor, name = "Junction sign plate (runtime)" };
        plateMaterial.SetFloat("_Glossiness", 0.25f);
        foreach (var entry in entries) Build(entry);
    }

    void OnDestroy()
    {
        if (plateMaterial != null) Destroy(plateMaterial);
    }

    void Build(Entry e)
    {
        Vector3 approach = e.approach; approach.y = 0f;
        if (approach.sqrMagnitude < 1e-4f) return;
        approach.Normalize();
        Vector3 origin = e.junction + Vector3.up * height;
        if (!WallAhead(origin, approach, out RaycastHit hit))
        {
            Debug.LogWarning("JunctionRoomSigns: no wall found ahead of junction " + e.id, this);
            return;
        }
        Vector3 normal = hit.normal; normal.y = 0f; normal.Normalize();
        Vector3 face = hit.point + normal * 0.025f;
        Vector3 right = Vector3.Cross(Vector3.up, -normal);
        Quaternion rotation = Quaternion.LookRotation(-normal, Vector3.up);
        var root = new GameObject("Junction signs " + e.id).transform;
        root.SetParent(transform, true);
        built.Add(root.gameObject);

        Layout(MakeSign(root, face - right * lateral, rotation, right, e.leftName, -1, "Left"));
        Layout(MakeSign(root, face + right * lateral, rotation, right, e.rightName, +1, "Right"));
    }

    static readonly string[] BreakBefore = { "ルーム", "ラウンジ", "エリア", "ロビー", "ホール", "ゲート" };

    // 長い部屋名は語の切れ目で二行に分け、表示枠に収まる最大の文字サイズを選ぶ。
    void Layout(TMP_Text text)
    {
        string name = text.text;
        float best = FitSize(text);
        string bestText = name;
        foreach (string ending in BreakBefore)
        {
            int at = name.LastIndexOf(ending, StringComparison.Ordinal);
            if (at < 2) continue;
            string split = name.Substring(0, at) + "\n" + name.Substring(at);
            text.text = split;
            float size = FitSize(text);
            if (Mathf.Min(size, maxNameSize) > Mathf.Min(best, maxNameSize) * 1.2f) { best = size; bestText = split; }
        }
        text.text = bestText;
        text.fontSize = Mathf.Min(best, maxNameSize);
    }

    bool WallAhead(Vector3 origin, Vector3 dir, out RaycastHit best)
    {
        best = default;
        float bestDistance = float.MaxValue;
        foreach (var h in Physics.RaycastAll(origin, dir, 4f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.collider.attachedRigidbody != null) continue;  // プレイヤーや台車などの動く物は壁として扱わない。
            if (Mathf.Abs(h.normal.y) > 0.3f) continue;
            if (h.distance < bestDistance) { bestDistance = h.distance; best = h; }
        }
        return bestDistance < float.MaxValue;
    }

    // 矢印を置く側を示す。左端は −1、右端は +1。
    TMP_Text MakeSign(Transform root, Vector3 centre, Quaternion rotation, Vector3 right, string name, int outward, string side)
    {
        var plate = GameObject.CreatePrimitive(PrimitiveType.Cube);
        plate.name = side + " plate";
        Destroy(plate.GetComponent<Collider>());
        plate.transform.SetParent(root, false);
        plate.transform.SetPositionAndRotation(centre, rotation);
        plate.transform.localScale = new Vector3(plateSize.x, plateSize.y, 0.03f);
        var renderer = plate.GetComponent<Renderer>();
        renderer.sharedMaterial = plateMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        Vector3 front = centre + rotation * Vector3.back * 0.017f;
        float innerW = plateSize.x - padding * 2f, innerH = plateSize.y - padding * 2f;
        Vector3 arrowPos = front + right * (outward * (innerW - arrowWidth) * 0.5f);
        Vector3 namePos = front - right * (outward * arrowWidth * 0.5f);
        var arrow = MakeText(root, side + " arrow", arrowPos, rotation, new Vector2(arrowWidth, innerH), outward < 0 ? "←" : "→");
        arrow.fontSize = maxNameSize * 0.85f;
        return MakeText(root, side + " name", namePos - right * (outward * nameGap * 0.5f), rotation, new Vector2(innerW - arrowWidth - nameGap, innerH), name);
    }

    TMP_Text MakeText(Transform root, string objectName, Vector3 position, Quaternion rotation, Vector2 size, string value)
    {
        var textGo = new GameObject(objectName, typeof(RectTransform));
        textGo.transform.SetParent(root, false);
        textGo.transform.SetPositionAndRotation(position, rotation);
        var text = textGo.AddComponent<TextMeshPro>();
        if (font != null) text.font = font;
        ((RectTransform)textGo.transform).sizeDelta = size;
        text.enableAutoSizing = false;
        text.fontSize = maxNameSize;
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Overflow;
        text.lineSpacing = -8f;
        text.color = textColor;
        text.text = value;
        return text;
    }

    float FitSize(TMP_Text text)
    {
        if (text == null || string.IsNullOrEmpty(text.text)) return maxNameSize;
        var box = ((RectTransform)text.transform).sizeDelta;
        text.fontSize = 1f;
        Vector2 unit = text.GetPreferredValues(text.text, float.PositiveInfinity, float.PositiveInfinity);
        float size = float.MaxValue;
        if (unit.x > 1e-5f) size = Mathf.Min(size, box.x / unit.x);
        if (unit.y > 1e-5f) size = Mathf.Min(size, box.y / unit.y);
        return Mathf.Max(0.3f, size * 0.97f);
    }
}
