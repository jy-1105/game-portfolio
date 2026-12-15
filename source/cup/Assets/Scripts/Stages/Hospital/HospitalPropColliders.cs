using System.Collections.Generic;
using UnityEngine;

// 病院の備品には、床や天井を除いたプレイヤーの高さの範囲にだけ当たり判定を作る。
// 静的バッチング後は頂点を読めない場合があるため、シーン処理時に生成しておく。
public static class HospitalPropColliders
{
    const string VisualRootName = "Architecture and furniture";
    const string CollisionName = "Prop collision";
    static readonly string[] SkippedPrefixes = { "Ceiling_", "Courtyard_" };

    public static int Build(Transform environmentRoot, float minHeight = 0.12f, float maxHeight = 2.0f)
    {
        Transform visuals = FindChild(environmentRoot, VisualRootName);
        if (visuals == null)
        {
            Debug.LogWarning("HospitalPropColliders: '" + VisualRootName + "' not found; no prop colliders added.", environmentRoot);
            return 0;
        }

        int added = 0;
        float groundY = environmentRoot.position.y;
        foreach (Transform group in visuals)
        {
            if (Skipped(group.name)) continue;
            foreach (MeshFilter filter in group.GetComponentsInChildren<MeshFilter>(false))
            {
                Mesh source = filter.sharedMesh;
                if (source == null || !source.isReadable || filter.GetComponent<Collider>() != null) continue;
                if (filter.transform.Find(CollisionName) != null) continue;  // ビルド時に作成済みなら再利用する。
                Mesh band = BodyBand(source, filter.transform, groundY + minHeight, groundY + maxHeight);
                if (band == null) continue;

                var go = new GameObject(CollisionName, typeof(MeshCollider));
                go.layer = filter.gameObject.layer;
                go.isStatic = true;
                go.transform.SetParent(filter.transform, false);
                go.GetComponent<MeshCollider>().sharedMesh = band;
                added++;
            }
        }
        return added;
    }

    static bool Skipped(string name)
    {
        foreach (string prefix in SkippedPrefixes) if (name.StartsWith(prefix)) return true;
        return false;
    }

    static Transform FindChild(Transform root, string name)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            if (child.name == name) return child;
        return null;
    }

    // 高さの範囲を横切る三角形を残し、下端に接するだけの床面は除く。
    static Mesh BodyBand(Mesh source, Transform space, float minY, float maxY)
    {
        Vector3[] vertices = source.vertices;
        var worldY = new float[vertices.Length];
        for (int i = 0; i < vertices.Length; i++) worldY[i] = space.TransformPoint(vertices[i]).y;

        var kept = new List<int>();
        for (int sub = 0; sub < source.subMeshCount; sub++)
        {
            if (source.GetTopology(sub) != MeshTopology.Triangles) continue;
            int[] tris = source.GetTriangles(sub);
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                int first = tris[i];
                int second = tris[i + 1];
                int third = tris[i + 2];
                float lowest = Mathf.Min(worldY[first], Mathf.Min(worldY[second], worldY[third]));
                float highest = Mathf.Max(worldY[first], Mathf.Max(worldY[second], worldY[third]));
                if (highest <= minY || lowest >= maxY) continue;

                kept.Add(first);
                kept.Add(second);
                kept.Add(third);
            }
        }
        if (kept.Count == 0) return null;

        // 使われる頂点だけを残し、コライダーのメッシュを小さくする。
        var remap = new Dictionary<int, int>();
        var outVerts = new List<Vector3>();
        var outTris = new int[kept.Count];
        for (int i = 0; i < kept.Count; i++)
        {
            int sourceIndex = kept[i];
            if (!remap.TryGetValue(sourceIndex, out int compactIndex))
            {
                compactIndex = outVerts.Count;
                remap.Add(sourceIndex, compactIndex);
                outVerts.Add(vertices[sourceIndex]);
            }
            outTris[i] = compactIndex;
        }
        var mesh = new Mesh { name = source.name + " (body band collision)" };
        if (outVerts.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(outVerts);
        mesh.SetTriangles(outTris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }
}
