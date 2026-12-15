using UnityEngine;
using UnityEngine.UI;

namespace CupCaper.LoadingUI
{
    /// <summary>
    /// uGUI の水の帯。座標は左上を基準にしたデザイン上の画素で、Y は正の値で表す。
    /// 1920 x 1080 で左上にアンカーとピボットを置いた RectTransform で使う。
    /// 時間は読み込み画面がスケールしない時間で渡すので、このコンポーネントに Update はない。
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class CupPourStreamGraphic : MaskableGraphic
    {
        public Vector2 startPoint = new Vector2(731f, 411f);
        public Vector2 firstControlPoint = new Vector2(743f, 470f);
        public Vector2 secondControlPoint = new Vector2(720f, 558f);
        public Vector2 endPoint = new Vector2(720f, 660f);
        [Min(0.1f)] public float startWidth = 6f;
        [Min(0.1f)] public float endWidth = 10f;
        [Range(8, 96)] public int segmentCount = 32;

        float animationTime;

        protected override void Awake()
        {
            base.Awake();
            raycastTarget = false;
        }

        public void SetAnimationTime(float time)
        {
            if (float.IsNaN(time) || float.IsInfinity(time)) return;
            animationTime = Mathf.Max(0f, time);
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            int segments = Mathf.Clamp(segmentCount, 8, 96);
            AddRibbon(mesh, segments, 1f, color);

            Color highlight = Color.Lerp(color, Color.white, 0.55f);
            highlight.a = color.a * 0.26f;
            AddRibbon(mesh, segments, 0.24f, highlight);

            // 小さなしずくが流れに沿って一緒に落ちる。
            AddDroplet(mesh, 0.13f, -7f);
            AddDroplet(mesh, 0.68f, 8f);
            AddImpactRing(mesh, 0f);
            AddImpactRing(mesh, 0.5f);
        }

        Vector2 Curve(float t)
        {
            float u = 1f - t;
            return u * u * u * startPoint + 3f * u * u * t * firstControlPoint
                + 3f * u * t * t * secondControlPoint + t * t * t * endPoint;
        }

        Vector2 Tangent(float t)
        {
            float u = 1f - t;
            Vector2 tangent = 3f * u * u * (firstControlPoint - startPoint)
                + 6f * u * t * (secondControlPoint - firstControlPoint)
                + 3f * t * t * (endPoint - secondControlPoint);
            return tangent.sqrMagnitude > 0.0001f ? tangent.normalized : Vector2.down;
        }

        void AddRibbon(VertexHelper mesh, int segments, float widthScale, Color tint)
        {
            int first = mesh.currentVertCount;
            for (int i = 0; i <= segments; ++i)
            {
                float t = (float)i / segments;
                Vector2 tangent = Tangent(t);
                Vector2 normal = new Vector2(-tangent.y, tangent.x);
                float pulse = 1f + Mathf.Sin(t * 16f - animationTime * 3f) * 0.045f;
                float halfWidth = Mathf.Max(0.1f, Mathf.Lerp(startWidth, endWidth, t)) * 0.5f * widthScale * pulse;
                Vector2 center = Curve(t);
                AddVertex(mesh, center + normal * halfWidth, tint);
                AddVertex(mesh, center - normal * halfWidth, tint);
                if (i == 0) continue;
                int a = first + (i - 1) * 2;
                mesh.AddTriangle(a, a + 2, a + 1);
                mesh.AddTriangle(a + 1, a + 2, a + 3);
            }
        }

        void AddDroplet(VertexHelper mesh, float phase, float sideOffset)
        {
            float t = Mathf.Repeat(animationTime * 0.28f + phase, 1f);
            // 両端でフェードさせ、繰り返しのつなぎ目で跳ばないようにする。
            float envelope = Mathf.Sin(t * Mathf.PI);
            Vector2 point = Curve(Mathf.Lerp(0.12f, 0.96f, t));
            point.x += sideOffset * envelope;
            Color tint = color;
            tint.a *= envelope * 0.65f;
            AddEllipse(mesh, point, 1.6f, 3.4f, tint);
        }

        void AddImpactRing(VertexHelper mesh, float phase)
        {
            float age = Mathf.Repeat(animationTime * 0.7f + phase, 1f);
            float radius = Mathf.Lerp(4f, 22f, age);
            float halfThickness = 0.65f;
            Color tint = color;
            tint.a *= Mathf.Sin(age * Mathf.PI) * (1f - age) * 0.52f;
            const int segments = 28;
            int first = mesh.currentVertCount;
            for (int i = 0; i <= segments; ++i)
            {
                float angle = i * Mathf.PI * 2f / segments;
                Vector2 direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle) * 0.24f);
                AddVertex(mesh, endPoint + direction * (radius + halfThickness), tint);
                AddVertex(mesh, endPoint + direction * (radius - halfThickness), tint);
                if (i == 0) continue;
                int a = first + (i - 1) * 2;
                mesh.AddTriangle(a, a + 2, a + 1);
                mesh.AddTriangle(a + 1, a + 2, a + 3);
            }
        }

        static void AddEllipse(VertexHelper mesh, Vector2 center, float radiusX, float radiusY, Color tint)
        {
            const int segments = 12;
            int first = mesh.currentVertCount;
            AddVertex(mesh, center, tint);
            for (int i = 0; i <= segments; ++i)
            {
                float angle = i * Mathf.PI * 2f / segments;
                AddVertex(mesh, center + new Vector2(Mathf.Cos(angle) * radiusX, Mathf.Sin(angle) * radiusY), tint);
                if (i > 0) mesh.AddTriangle(first, first + i, first + i + 1);
            }
        }

        static void AddVertex(VertexHelper mesh, Vector2 topLeftPoint, Color tint)
        {
            mesh.AddVert(new Vector3(topLeftPoint.x, -topLeftPoint.y, 0f), tint, Vector2.zero);
        }
    }
}
