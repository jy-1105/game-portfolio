using System.Collections.Generic;
using UnityEngine;

namespace CupCaperVisuals
{
    // 手はカップに完全に追従する。画面外のひじへ向かうほど手の回転を戻し、腕が体につながって見えるようにする。
    // 持ち方を固定したビューモデル用で、手の骨格や指の IK ではない。
    public sealed class CupCaperArmDeformer : MonoBehaviour
    {
        Mesh mesh;
        Transform grip;
        Vector3[] restVertices, restNormals, vertices, normals;
        int[] indices;
        float[] weights;
        Quaternion lastRotation;
        float lastBend;
        bool initialized;

        /// <summary>腕を曲げる割合（1 = 通常、0 = 曲げずに手と同じ向き）。テーブルに置く演出などで使う。</summary>
        [Range(0f, 1f)] public float bendWeight = 1f;
        public void Initialize(Mesh source, Transform gripPivot)
        {
            mesh = source; grip = gripPivot; mesh.MarkDynamic();
            restVertices = mesh.vertices; restNormals = mesh.normals;
            vertices = (Vector3[])restVertices.Clone(); normals = (Vector3[])restNormals.Clone();
            var affected = new List<int>(); var w = new List<float>();
            for (int i = 0; i < vertices.Length; i++)
            {
                // 新しい手首と前腕の軸に合わせる。指は握った形のまま動かさない。
                Vector3 axis = new Vector3(0.46428126f, -0.20190693f, -0.86236681f).normalized;
                float distance = Vector3.Dot(vertices[i] - new Vector3(0.07051146f, 0.07000000f, -0.09139548f), axis);
                float t = Mathf.InverseLerp(.008f, .22f, distance);
                if (t > 0) { affected.Add(i); w.Add(Mathf.SmoothStep(0, 1, t)); }
            }
            indices = affected.ToArray(); weights = w.ToArray();
        }
        public void Step()
        {
            if (mesh == null || grip == null) return;
            Quaternion rotation = grip.localRotation;
            float bend = Mathf.Clamp01(bendWeight);
            if (initialized && Mathf.Abs(Quaternion.Dot(lastRotation, rotation)) > .9999999f && Mathf.Approximately(lastBend, bend)) return;
            initialized = true; lastRotation = rotation; lastBend = bend;
            Quaternion inverse = Quaternion.Slerp(Quaternion.identity, Quaternion.Inverse(rotation), bend);
            Vector3 pivot = new Vector3(0, .06f, 0);
            for (int k = 0; k < indices.Length; k++)
            {
                int i = indices[k];
                vertices[i] = Vector3.Lerp(restVertices[i], inverse * (restVertices[i] - pivot) + pivot, weights[k]);
                normals[i] = Vector3.Lerp(restNormals[i], inverse * restNormals[i], weights[k]).normalized;
            }
            mesh.vertices = vertices; mesh.normals = normals; mesh.RecalculateBounds();
        }
    }
}
