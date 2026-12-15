using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CupCaperVisuals
{
    // 見た目だけのあふれ。WaterSystem や IMU・補正の規則は変えない。
    public sealed class CupCaperOverflow : MonoBehaviour
    {
        struct Node { public Vector3 origin, velocity, side; public float born, width; }
        readonly List<Node> nodes = new List<Node>(64);
        readonly List<Vector3> vertices = new List<Vector3>(1600);
        readonly List<Color> colors = new List<Color>(1600);
        readonly List<int> triangles = new List<int>(9000);
        readonly List<Object> owned = new List<Object>();
        readonly System.Random random = new System.Random(1947);
        readonly Vector3[] centers = new Vector3[80];
        Mesh mesh;
        Material waterMaterial;
        MeshRenderer surface;
        ParticleSystem drops;
        Transform grip;
        CupCaperInstaller settings;
        float clock, nextSample, envelope, flow, holdUntil, dropletBudget, impactUntil, impactStart, impactK, nextSplash;
        /// <summary>衝撃ごとに1回、あふれる方向と強さ（0〜2、impactSplash を含む）を通知する。</summary>
        public System.Action<Vector3, float> OnImpact;
        Vector3 previousExit, previousRim, smoothLow;
        int retired;
        bool hasPrevious, hasLow, shutdown;
        const float Sample = 1f / 120f, Life = .24f;
        // 1フレームでこの割合以上減ったら衝撃（障害物・カート・補正の失敗）とみなす。
        // 傾けている間の毎フレームの減少（1フレーム約 0.05%）とは区別する。
        const float ImpactMinFraction = .004f, ImpactFullFraction = .08f;
        const int Sides = 20;

        public void Initialize(Transform cup, CupCaperInstaller options)
        {
            grip = cup; settings = options;
            mesh = new Mesh { name = "CupCaper_BroadOverflow" }; mesh.MarkDynamic(); owned.Add(mesh);
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            surface = gameObject.AddComponent<MeshRenderer>();
            Material material = CupCaperAssets.Material("Spill"); owned.Add(material); waterMaterial = material;
            material.renderQueue = 3030; material.SetFloat("_Opacity", .035f);
            material.SetFloat("_Refraction", .48f); material.SetFloat("_Fresnel", .94f);
            material.SetFloat("_Distortion", .007f); material.SetFloat("_Roughness", .018f);
            material.SetFloat("_Ripple", .7f); material.SetColor("_Tint", options.waterTint); material.SetFloat("_ColorStrength", options.waterColorStrength * .65f);
            surface.sharedMaterial = material; surface.shadowCastingMode = ShadowCastingMode.Off;
            surface.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            var go = new GameObject("SplashAndBreakupDroplets"); go.transform.SetParent(transform, false);
            drops = go.AddComponent<ParticleSystem>(); drops.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            drops.useAutoRandomSeed = false; drops.randomSeed = 1947;
            var main = drops.main; main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Shape; main.startSpeed = 0;
            main.startLifetime = .65f; main.startSize3D = true; main.startRotation3D = true;
            main.gravityModifier = 1; main.maxParticles = 600; main.loop = true; main.playOnAwake = false;
            var emission = drops.emission; emission.enabled = false;
            var shape = drops.shape; shape.enabled = false;
            var color = drops.colorOverLifetime; color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, .7f), new GradientAlphaKey(0, 1) });
            color.color = gradient;
            var renderer = drops.GetComponent<ParticleSystemRenderer>();
            Mesh sphere = Sphere(); owned.Add(sphere); renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = sphere; renderer.sharedMaterial = material;
            renderer.SetActiveVertexStreams(new List<ParticleSystemVertexStream> {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color });
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            drops.Play();
        }

        public void Step(float lost, float maxWater, float pulse, Vector3 cupVelocity, float dt)
        {
            if (shutdown || dt <= 0) return;
            waterMaterial.SetColor("_Tint", settings.waterTint);
            waterMaterial.SetFloat("_ColorStrength", settings.waterColorStrength * .65f);
            float scale = Mathf.Max(.01f, Mathf.Abs(grip.lossyScale.x));
            float spray = Mathf.Clamp(settings.spillSpray, 0, 2);
            // 縁の低い側。ほぼまっすぐなカップ（衝突の揺れの最初など）には意味のある低い側がなく、向きが毎フレーム反転して
            // 縁の両側が1枚の平らな膜でつながっていた。傾きが大きいほど速く追従し、まっすぐなときは保持する。
            Vector3 rawLow = Vector3.ProjectOnPlane(Vector3.down, grip.up);
            float lean = rawLow.magnitude;
            if (!hasLow) { smoothLow = lean > .001f ? rawLow / lean : -grip.forward; hasLow = true; }
            else if (lean > .05f && clock >= impactUntil)
            {
                // 衝撃であふれている間は固定する。揺れの 3〜4 Hz に追従すると、流れがグラスと手の周りを回って幅の広い膜になっていた。
                float follow = Mathf.Lerp(4f, 18f, Mathf.Clamp01(lean / .35f));
                smoothLow = Vector3.Slerp(smoothLow, rawLow / lean, 1 - Mathf.Exp(-dt * follow));
            }
            Vector3 low = Vector3.ProjectOnPlane(smoothLow, grip.up);
            if (low.sqrMagnitude < .000001f) low = -grip.forward;
            low.Normalize(); Vector3 across = Vector3.Cross(grip.up, low).normalized;
            Vector3 rimCenter = grip.TransformPoint(new Vector3(0, .073f, 0));
            Vector3 rim = rimCenter + low * (.044f * scale);
            Vector3 exit = rim + (low * .008f + Vector3.down * .016f) * scale;
            clock += dt;
            if (dt > .12f || (hasPrevious && Vector3.Distance(rim, previousRim) > .8f))
            {
                nodes.Clear(); drops.Clear(); nextSample = clock; hasPrevious = false;
                flow = envelope = dropletBudget = 0; holdUntil = impactUntil = clock;
            }
            bool spilling = lost > .00001f;
            if (spilling)
            {
                float rate = Mathf.Clamp01(lost / Mathf.Max(dt, .001f) / Mathf.Max(1, maxWater) * 12);
                envelope = Mathf.Max(envelope, Mathf.Lerp(.55f, 1f, rate)); holdUntil = clock + .045f;
                if (pulse > 0) envelope = Mathf.Max(envelope, .95f);

                // 衝撃：一度に減った量に応じて、水が一瞬縁を越えてはねる。見た目だけで、水量はすでに WaterSystem から減っている。
                float impactGain = Mathf.Clamp(settings.impactSplash, 0, 2);
                float lostFraction = lost / Mathf.Max(1, maxWater);
                if (impactGain > 0 && lostFraction >= ImpactMinFraction)
                {
                    float k = Mathf.Clamp01(lostFraction / ImpactFullFraction);
                    // 衝突時のカップはほぼまっすぐで、低い側は決まらない。画面の中央（右手のカップから見てカメラの左）へあふれさせ、
                    // グラスや手の後ろに落ちて見えなくならないようにする。
                    Camera view = Camera.main;
                    if (lean < .26f && view != null && clock >= impactUntil)
                    {
                        // 左前へ向けると、流れの広い面がカメラを向き、細い線に見えない。
                        Vector3 open = Vector3.ProjectOnPlane(-view.transform.right * .55f - view.transform.forward * .85f, grip.up);
                        if (open.sqrMagnitude > .000001f)
                        {
                            smoothLow = open.normalized; low = smoothLow;
                            across = Vector3.Cross(grip.up, low).normalized;
                            rim = rimCenter + low * (.044f * scale);
                            exit = rim + (low * .008f + Vector3.down * .016f) * scale;
                        }
                    }
                    if (clock >= impactUntil) { impactStart = clock; impactK = 0; }
                    impactUntil = Mathf.Max(impactUntil, clock + Mathf.Lerp(.15f, .5f, k) * Mathf.Min(1, impactGain));
                    impactK = Mathf.Max(impactK, k * impactGain);
                    nextSplash = clock + .07f;
                    envelope = Mathf.Max(envelope, Mathf.Lerp(.6f, 1f, k));
                    Splash(rimCenter, low, across, cupVelocity, scale, Mathf.RoundToInt(Mathf.Lerp(8, 45, k) * impactGain));
                    if (OnImpact != null) OnImpact(low, k * impactGain);
                }
            }
            // カップは画面の下端にあり、縁を越えた水は約 0.1 秒で画面から消える。
            // 見える場所であふれが分かるよう、衝撃の残りの間は小さなしずくの波を縁の上へ飛ばす。
            if (clock < impactUntil && clock >= nextSplash && impactK > 0)
            {
                float remaining = Mathf.Clamp01((impactUntil - clock) / Mathf.Max(.01f, impactUntil - impactStart));
                nextSplash = clock + .07f;
                Splash(rimCenter, low, across, cupVelocity, scale, Mathf.RoundToInt(Mathf.Lerp(3, 14, Mathf.Clamp01(impactK)) * remaining * Mathf.Max(1, impactK)));
            }
            else if (clock > holdUntil && clock > impactUntil) envelope = Mathf.MoveTowards(envelope, 0, dt * 4.2f);
            flow = Mathf.Lerp(flow, envelope, 1 - Mathf.Exp(-dt / (spilling ? .022f : .055f)));
            float width = Mathf.Lerp(.015f, .027f, flow) * Mathf.Clamp(settings.spillWidth, .5f, 1.8f) * scale;
            Vector3 launch = cupVelocity + (low * .22f + Vector3.down * .22f) * Mathf.Sqrt(scale);
            if (!hasPrevious) { previousExit = exit; nextSample = clock; }
            while (nodes.Count > 0 && clock - nodes[0].born >= Life)
            {
                Node n = nodes[0]; nodes.RemoveAt(0); retired++;
                if (retired % 3 == 0 && spray > 0)
                {
                    float age = clock - n.born;
                    Emit(Position(n, age), n.velocity + Physics.gravity * age, Range(.005f, .009f) * scale);
                }
            }
            if (flow > .035f)
            {
                nextSample = Mathf.Max(nextSample, clock - dt);
                for (int k = 0; nextSample <= clock && k < 16; k++, nextSample += Sample)
                {
                    float fraction = Mathf.Clamp01((nextSample - (clock - dt)) / dt);
                    nodes.Add(new Node { origin = Vector3.Lerp(previousExit, exit, fraction), velocity = launch,
                        side = across, born = nextSample, width = width });
                }
                dropletBudget += dt * Mathf.Lerp(35, 105, flow) * spray;
                if (spilling && pulse > 0) dropletBudget += Mathf.Clamp(pulse * 1.2f, 6, 18) * spray;
                int count = Mathf.Min(60, Mathf.FloorToInt(dropletBudget)); dropletBudget -= count;
                for (int i = 0; i < count; i++)
                {
                    float sign = random.Next(2) == 0 ? -1 : 1;
                    Vector3 p = Vector3.Lerp(rim, exit, Range(0, 1)) + across * sign * width * Range(.55f, 1);
                    Vector3 v = cupVelocity + (across * sign * Range(.10f, .36f) + low * Range(.12f, .40f) + Vector3.up * Range(.04f, .25f)) * Mathf.Sqrt(scale);
                    Emit(p, v, Range(.0016f, .0046f) * scale);
                }
            }
            else nextSample = clock;
            previousExit = exit; previousRim = rim; hasPrevious = true;
            BuildSurface(rim, exit, low, across, width, scale);
        }

        // 閉じた楕円の断面で、落ちる水に実際の厚みを持たせる。
        // 出口は広く平らに始まり、厚く不規則な流れにまとまり、ちぎれる手前で細くなる。均一なホースや平らなビルボードにはしない。
        void BuildSurface(Vector3 rim, Vector3 exit, Vector3 low, Vector3 across, float width, float scale)
        {
            vertices.Clear(); colors.Clear(); triangles.Clear();
            if (flow > .035f)
            {
                const int rows = 7;
                for (int row = 0; row < rows; row++)
                {
                    float t = row / (float)(rows - 1);
                    Vector3 center = Vector3.Lerp(rim, exit, t) + low * (Mathf.Sin(t * Mathf.PI) * .002f * scale);
                    Vector3 depth = (low * .92f + grip.up * .38f).normalized;
                    Ring(center, across, depth, width, Mathf.Lerp(.0020f, .0065f, t) * scale,
                        clock - t * .015f, Mathf.Clamp01(flow * 8), row > 0);
                }
            }
            int count = Mathf.Min(nodes.Count, centers.Length - 1);
            for (int i = 0; i < count; i++) centers[i] = Position(nodes[i], clock - nodes[i].born);
            bool attach = flow > .035f && count > 0;
            bool extra = attach && clock - nodes[count - 1].born > .0001f;
            if (extra) centers[count] = exit;
            else if (attach) centers[count - 1] = exit;
            int rings = count + (extra ? 1 : 0);
            for (int i = 0; i < rings; i++)
            {
                float age = i == count ? 0 : clock - nodes[i].born;
                float localWidth = i == count ? width : nodes[i].width;
                Vector3 side = i == count ? across : nodes[i].side;
                Vector3 tangent = centers[Mathf.Min(i + 1, rings - 1)] - centers[Mathf.Max(0, i - 1)];
                if (tangent.sqrMagnitude < 1e-12f) tangent = Vector3.up;
                tangent.Normalize();
                side = Vector3.ProjectOnPlane(side, tangent);
                if (side.sqrMagnitude < .000001f) side = Vector3.Cross(tangent, Vector3.right);
                if (side.sqrMagnitude < .000001f) side = Vector3.Cross(tangent, Vector3.forward);
                side.Normalize(); Vector3 depth = Vector3.Cross(side, tangent).normalized;
                // 広い縁の水を、細い糸ではなくしっかりした流れにまとめる。
                float gather = Mathf.Clamp01(age / .07f);
                float neck = Mathf.Lerp(1, .65f, Mathf.Clamp01((age - .16f) / .08f));
                float w = localWidth * Mathf.Lerp(1, .68f, gather) * neck;
                float thick = Mathf.Lerp(.0065f * scale, localWidth * .45f, gather) * neck;
                bool join = i > 0 && (i == count || nodes[i].born - nodes[i - 1].born < Sample * 2.1f)
                    && (centers[i] - centers[i - 1]).sqrMagnitude < localWidth * localWidth * 9f;  // 離れた2点をつながない
                Ring(centers[i], side, depth, w, thick, clock - age,
                    Mathf.Clamp01((Life - age) / .045f), join);
            }
            mesh.Clear(); surface.enabled = triangles.Count > 0;
            if (!surface.enabled) return;
            mesh.SetVertices(vertices); mesh.SetColors(colors); mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
        }
        void Ring(Vector3 center, Vector3 side, Vector3 depth, float width, float thick, float birth, float alpha, bool join)
        {
            int start = vertices.Count;
            for (int j = 0; j < Sides; j++)
            {
                float a = j * Mathf.PI * 2 / Sides;
                float ripple = 1 + .20f * Mathf.Sin(a * 3 + birth * 53) + .11f * Mathf.Sin(a * 7 - birth * 91);
                Vector3 p = center + (side * (Mathf.Cos(a) * width) + depth * (Mathf.Sin(a) * thick)) * ripple;
                vertices.Add(transform.InverseTransformPoint(p)); colors.Add(new Color(1, 1, 1, alpha));
                if (join)
                {
                    int v = start + j, next = start + (j + 1) % Sides;
                    Quad(v - Sides, v, next, next - Sides);
                }
            }
        }
        static Vector3 Position(Node n, float age)
        {
            Vector3 p = n.origin + n.velocity * age + Physics.gravity * (.5f * age * age);
            // 小さな波打ちはカップの周りを回らず、水と一緒に流れる。
            Vector3 depth = Vector3.Cross(n.side, Vector3.up).normalized;
            return p + (n.side * (Mathf.Sin(n.born * 37) * .11f) + depth * (Mathf.Sin(n.born * 43) * .07f)) * n.width * Mathf.Clamp01(age / .05f);
        }
        // 縁の上へ外向きに飛ぶしずくの冠。主に低い側に出す。
        void Splash(Vector3 rimCenter, Vector3 low, Vector3 across, Vector3 cupVelocity, float scale, int count)
        {
            Vector3 up = grip.up; float speed = Mathf.Sqrt(scale);
            Vector3 carried = Vector3.ClampMagnitude(cupVelocity, 1.5f);
            for (int i = 0; i < count; i++)
            {
                float angle = Range(-75f, 75f) * Mathf.Deg2Rad;
                Vector3 dir = (low * Mathf.Cos(angle) + across * Mathf.Sin(angle)).normalized;
                Vector3 p = rimCenter + dir * (.044f * scale) + up * (.004f * scale);
                Vector3 v = carried + (dir * Range(.12f, .40f) + Vector3.up * Range(.40f, .95f)) * speed;
                Emit(p, v, Range(.004f, .009f) * scale);
            }
        }
        void Quad(int a, int b, int c, int d) { triangles.Add(a); triangles.Add(b); triangles.Add(c); triangles.Add(a); triangles.Add(c); triangles.Add(d); }
        float Range(float a, float b) { return Mathf.Lerp(a, b, (float)random.NextDouble()); }
        void Emit(Vector3 p, Vector3 v, float size)
        {
            var e = new ParticleSystem.EmitParams { position = p, velocity = v,
                startSize3D = new Vector3(size, size * Range(1.05f, 1.5f), size),
                rotation3D = Quaternion.FromToRotation(Vector3.up, v.sqrMagnitude > .0001f ? v.normalized : Vector3.down).eulerAngles,
                startLifetime = Range(.40f, .72f), startColor = Color.white };
            drops.Emit(e, 1);
        }
        static Mesh Sphere()
        {
            const int rows = 8, sides = 12;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            for (int y = 0; y <= rows; y++) for (int x = 0; x <= sides; x++)
            {
                float a = y * Mathf.PI / rows, b = x * Mathf.PI * 2 / sides;
                Vector3 normal = new Vector3(Mathf.Sin(a) * Mathf.Cos(b), Mathf.Cos(a), Mathf.Sin(a) * Mathf.Sin(b));
                n.Add(normal); v.Add(normal * .5f); c.Add(Color.white);
                if (y > 0 && x > 0) { int i = y * (sides + 1) + x;
                    t.Add(i - sides - 2); t.Add(i); t.Add(i - 1); t.Add(i - sides - 2); t.Add(i - sides - 1); t.Add(i); }
            }
            var mesh = new Mesh { name = "CupCaper_RoundedDroplet" };
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetColors(c); mesh.SetTriangles(t, 0); mesh.RecalculateBounds(); return mesh;
        }
        public void Shutdown()
        {
            if (shutdown) return; shutdown = true;
            if (drops != null) drops.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            foreach (Object obj in owned) if (obj != null) Destroy(obj);
            owned.Clear();
        }
        void OnDestroy() { Shutdown(); }
    }
}
