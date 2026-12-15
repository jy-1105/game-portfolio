using UnityEngine;
using UnityEngine.Rendering;

namespace CupCaperVisuals
{
    /// <summary>見た目だけの液体のメッシュ。水量の管理や本格的な流体の計算はしない。</summary>
    public sealed class CupCaperLiquid : MonoBehaviour
    {
        const int Segments = 64, Rings = 9;
        const float Bottom = .010f, Top = .1315f, R0 = .0387f, R1 = .0420f;
        Mesh mesh;
        MeshRenderer meshRenderer;
        Vector3[] vertices;
        readonly Vector2[] circle = new Vector2[Segments];
        readonly Vector2[] samples = new Vector2[192];
        Vector2 slosh, sloshSpeed;
        Vector3 lastPosition, lastVelocity, smoothAcceleration;
        bool started;
        float renderedFill = .8f;
        int sideStart;
        public float MotionEnergy { get; private set; }
        public Vector3 CupVelocity { get; private set; }

        public void Initialize(Material material)
        {
            mesh = new Mesh { name = "CupCaper_DynamicWater" }; mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            meshRenderer = gameObject.AddComponent<MeshRenderer>(); meshRenderer.sharedMaterial = material;
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            for (int s = 0; s < Segments; s++) circle[s] = new Vector2(Mathf.Cos(s * Mathf.PI * 2 / Segments), Mathf.Sin(s * Mathf.PI * 2 / Segments));
            // 水位の計算用に、円盤を同じ面積で分けたサンプル。
            for (int s = 0; s < samples.Length; s++)
            {
                float r = Mathf.Sqrt((s + .5f) / samples.Length);
                float a = s * 2.39996323f; samples[s] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            }
            sideStart = 1 + Rings * Segments;
            vertices = new Vector3[sideStart + Segments * 2 + 1];
            var indices = new System.Collections.Generic.List<int>();
            for (int s = 0; s < Segments; s++) Add(indices, 0, 1 + (s + 1) % Segments, 1 + s);
            for (int r = 1; r < Rings; r++)
                for (int s = 0; s < Segments; s++)
                {
                    int a = 1 + (r - 1) * Segments + s, b = 1 + (r - 1) * Segments + (s + 1) % Segments;
                    int c = a + Segments, d = b + Segments;
                    Add(indices, a, b, c); Add(indices, b, d, c);
                }
            for (int s = 0; s < Segments; s++)
            {
                int a = sideStart + s, b = sideStart + (s + 1) % Segments, c = a + Segments, d = b + Segments;
                Add(indices, a, b, c); Add(indices, b, d, c);
                Add(indices, vertices.Length - 1, c, d);
            }
            mesh.vertices = vertices; mesh.SetTriangles(indices, 0);
        }
        static void Add(System.Collections.Generic.List<int> indices, int a, int b, int c) { indices.Add(a); indices.Add(b); indices.Add(c); }
        /// <summary>見た目だけ：衝撃で水面を水平方向へ急に押す。</summary>
        public void Kick(Vector3 worldDirection, float speed)
        {
            Vector2 d = new Vector2(worldDirection.x, worldDirection.z);
            if (d.sqrMagnitude < .000001f) return;
            sloshSpeed += d.normalized * speed;
        }
        public void Step(float fill, float strength, float dt)
        {
            if (mesh == null || dt <= 0) return;
            Vector3 position = transform.position;
            bool reset = !started || dt > .12f || (position - lastPosition).sqrMagnitude > .64f;
            if (reset)
            {
                started = true; renderedFill = fill; lastVelocity = Vector3.zero;
                smoothAcceleration = Vector3.zero; slosh = sloshSpeed = Vector2.zero;
            }
            Vector3 velocity = reset ? Vector3.zero : (position - lastPosition) / dt;
            Vector3 acceleration = Vector3.ClampMagnitude((velocity - lastVelocity) / dt, 18f);
            smoothAcceleration = Vector3.Lerp(smoothAcceleration, acceleration, 1 - Mathf.Exp(-dt / .10f));
            lastPosition = position; lastVelocity = velocity; CupVelocity = velocity;
            Vector2 target = -new Vector2(smoothAcceleration.x, smoothAcceleration.z) / 9.81f * strength * .24f;
            target = Vector2.ClampMagnitude(target, .32f);
            float simDt = Mathf.Min(dt, .05f); int count = Mathf.CeilToInt(simDt / (1f / 180f)); float h = simDt / count;
            const float omega = 17.6f;
            for (int i = 0; i < count; i++)
            {
                sloshSpeed += (omega * omega * (target - slosh) - 2 * .32f * omega * sloshSpeed) * h;
                slosh += sloshSpeed * h;
                if (slosh.sqrMagnitude > .25f) { slosh = Vector2.ClampMagnitude(slosh, .5f); sloshSpeed *= .5f; }
            }
            Vector3 localUp = transform.InverseTransformDirection(Vector3.up);
            Vector3 localSlosh = transform.InverseTransformDirection(new Vector3(slosh.x, 0, slosh.y));
            Vector2 slope = new Vector2(-localUp.x, -localUp.z) / Mathf.Max(.3f, localUp.y) + new Vector2(localSlosh.x, localSlosh.z);
            renderedFill = Mathf.Lerp(renderedFill, Mathf.Clamp01(fill), 1 - Mathf.Exp(-dt / .20f));
            meshRenderer.enabled = renderedFill > .003f;
            MotionEnergy = Mathf.Clamp01(sloshSpeed.magnitude * .25f + smoothAcceleration.magnitude * .025f);
            float plane = SolvePlane(renderedFill, slope);
            float wave = .00012f + MotionEnergy * .0013f;
            vertices[0] = new Vector3(0, Mathf.Clamp(plane + Wave(Vector2.zero, wave), Bottom, Top), 0);
            for (int r = 1; r <= Rings; r++)
                for (int s = 0; s < Segments; s++)
                {
                    Vector2 unit = circle[s] * ((float)r / Rings);
                    float height = SurfaceHeight(plane, slope, unit);
                    Vector2 xz = unit * Mathf.Lerp(R0, R1, Mathf.InverseLerp(Bottom, Top, height));
                    height = Mathf.Clamp(height + Wave(xz, wave), Bottom, Top);
                    vertices[1 + (r - 1) * Segments + s] = new Vector3(xz.x, height, xz.y);
                }
            for (int s = 0; s < Segments; s++)
            {
                vertices[sideStart + s] = vertices[1 + (Rings - 1) * Segments + s];
                vertices[sideStart + Segments + s] = new Vector3(circle[s].x * R0, Bottom, circle[s].y * R0);
            }
            vertices[vertices.Length - 1] = new Vector3(0, Bottom, 0);
            mesh.vertices = vertices; mesh.RecalculateNormals(); mesh.RecalculateBounds();
        }
        float Wave(Vector2 p, float amplitude) => amplitude * (Mathf.Sin(p.x * 91 + p.y * 43 + Time.time * 9) * .65f + Mathf.Sin(p.y * 138 - p.x * 51 - Time.time * 13) * .35f);
        static float SurfaceHeight(float plane, Vector2 slope, Vector2 unit)
        {
            float k = Vector2.Dot(slope, unit), taper = (R1 - R0) / (Top - Bottom);
            return Mathf.Clamp((plane + k * (R0 - taper * Bottom)) / Mathf.Max(.2f, 1 - k * taper), Bottom, Top);
        }
        float SolvePlane(float fill, Vector2 slope)
        {
            // すぼまった容器：正規化した円盤のサンプルで水平の断面を積分する。
            // 近似の体積計算（192 サンプル）で、ビューモデルには十分。
            float low = Bottom - .20f, high = Top + .20f;
            for (int iter = 0; iter < 15; iter++)
            {
                float mid = (low + high) * .5f, sum = 0;
                for (int i = 0; i < samples.Length; i++) sum += Mathf.InverseLerp(Bottom, Top, SurfaceHeight(mid, slope, samples[i]));
                if (sum / samples.Length < fill) low = mid; else high = mid;
            }
            return (low + high) * .5f;
        }
        void OnDestroy() { if (mesh != null) Destroy(mesh); }
    }
}
