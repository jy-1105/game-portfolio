using UnityEngine;
using UnityEngine.Rendering;

namespace CupRimShimmer
{
    /// <summary>補正の課題の間、グラスの縁に光を走らせる。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter))]
    public sealed class CupRimGlint : MonoBehaviour
    {
        [Tooltip("光の各点の強さに掛ける倍率。1を超えた分は光の芯が飽和する。")]
        [Range(0f, 1.4f)] public float brightness = 1.3f;
        [Tooltip("縁の光の明るさ（シェーダーの _Intensity）。")]
        [Range(0.5f, 6f)] public float edgeIntensity = 4.5f;
        [Tooltip("背景より明るく見せるために足す光の量（シェーダーの _Glow）。0なら加算しない。")]
        [Range(0f, 3f)] public float extraGlow = 1.8f;
        [Tooltip("白い壁の前でも縁が見えるよう、光の内側に入れる暗い帯の濃さ。0なら入れない。")]
        [Range(0f, 6f)] public float shoulderContrast = 5f;
        [Tooltip("縁に沿った光の広がりの倍率。1で元の幅。")]
        [Range(0.5f, 2f)] public float glintWidth = 1.3f;
        static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        static readonly int GlowId = Shader.PropertyToID("_Glow");
        static readonly int ShoulderId = Shader.PropertyToID("_ShoulderContrast");
        // モデルのローカル単位。グラスと手の変換をすべて通した値。
        const float LipLift = 0.00018f;
        const float StartSeconds = 0.82f;
        const float SuccessSeconds = 0.78f;
        const float Tau = Mathf.PI * 2f;
        const int Segments = 128;
        static readonly int GlintA = Shader.PropertyToID("_GlintA");
        static readonly int GlintB = Shader.PropertyToID("_GlintB");
        static readonly int GlintC = Shader.PropertyToID("_GlintC");

        enum Phase { Hidden, Challenge, Success }
        Phase phase;
        CupController controller;
        Vector2 radii;
        CupCorrectionJudge judge;
        CupDisturbanceSystem disturbance;
        Transform view;
        MeshRenderer rim;
        Mesh mesh;
        Material material;
        MaterialPropertyBlock properties;
        Vector4 lastA, lastB, startA, startB;
        float elapsed, trackedAngle, holdBlend, holdSide;
        bool hasDirection;

        public static void Attach(GameObject glass, CupController source)
        {
            if (glass == null || source == null) return;
            var glint = glass.GetComponent<CupRimGlint>();
            if (glint == null) glint = glass.AddComponent<CupRimGlint>();
            glint.controller = source;
            if (glint.isActiveAndEnabled) glint.Bind();
        }

        void OnEnable() { Bind(); }

        void Bind()
        {
            if (controller == null || controller.judge == null || controller.gameStateManager == null ||
                controller.judge.Disturbance == null) return;
            if (rim == null && !CreateRim()) return;
            if (judge == controller.judge && disturbance == controller.judge.Disturbance) return;

            Unsubscribe();
            Hide();
            judge = controller.judge;
            disturbance = judge.Disturbance;
            disturbance.OnDisturbanceStart += Begin;
            disturbance.OnDisturbanceEnd += End;
            judge.OnCorrectionSuccess += Success;
            judge.OnCorrectionFailed += Hide;
            if (disturbance.IsActive)
            {
                Begin();
                elapsed = StartSeconds;  // 課題の途中で有効になった
            }
        }

        void OnDisable()
        {
            Unsubscribe();
            Hide();
        }

        void Unsubscribe()
        {
            if (disturbance != null)
            {
                disturbance.OnDisturbanceStart -= Begin;
                disturbance.OnDisturbanceEnd -= End;
            }
            if (judge != null)
            {
                judge.OnCorrectionSuccess -= Success;
                judge.OnCorrectionFailed -= Hide;
            }
            disturbance = null;
            judge = null;
        }

        bool CreateRim()
        {
            Shader shader = Resources.Load<Shader>("CupRimShimmer/CupRimGlint");
            if (shader == null || !shader.isSupported)
            {
                Debug.LogWarning("Cup rim glint: the glass edge shader is missing or unsupported.", this);
                enabled = false;
                return false;
            }
            var sourceMesh = GetComponent<MeshFilter>().sharedMesh;
            var glassRenderer = GetComponent<MeshRenderer>();
            if (sourceMesh == null || glassRenderer == null) return false;
            Bounds lip = FindLip(sourceMesh);
            radii = new Vector2(lip.extents.x, lip.extents.z);
            if (Mathf.Min(radii.x, radii.y) <= 0f) return false;
            var camera = GetComponentInParent<Camera>();
            view = camera != null ? camera.transform : null;
            var edge = new GameObject("Cup Rim Reflection");
            edge.layer = gameObject.layer;
            edge.transform.SetParent(transform, false);
            edge.transform.localPosition = new Vector3(lip.center.x, sourceMesh.bounds.max.y, lip.center.z);
            mesh = BuildMesh(radii);
            edge.AddComponent<MeshFilter>().sharedMesh = mesh;
            material = new Material(shader) { name = "Cup Rim Reflection (runtime)" };
            if (glassRenderer.sharedMaterial != null)
                material.renderQueue = glassRenderer.sharedMaterial.renderQueue + 5;
            properties = new MaterialPropertyBlock();
            rim = edge.AddComponent<MeshRenderer>();
            rim.enabled = false;
            rim.sortingLayerID = glassRenderer.sortingLayerID;
            rim.sortingOrder = glassRenderer.sortingOrder;
            rim.shadowCastingMode = ShadowCastingMode.Off;
            rim.receiveShadows = false;
            rim.lightProbeUsage = LightProbeUsage.Off;
            rim.reflectionProbeUsage = ReflectionProbeUsage.Off;
            rim.sharedMaterial = material;
            return true;
        }

        static Bounds FindLip(Mesh glass)
        {
            Bounds bounds = glass.bounds;
            if (!glass.isReadable) return bounds;
            // CupCaperAssets は読み取れるメッシュを作る。モデル全体の XZ の範囲を使うと広い底で半径がずれるので、縁の上部だけを使う。
            float cutoff = bounds.max.y - bounds.size.y * 0.025f;
            Bounds lip = default;
            int count = 0;
            foreach (Vector3 v in glass.vertices)
            {
                if (v.y < cutoff) continue;
                if (count++ == 0) lip = new Bounds(v, Vector3.zero);
                else lip.Encapsulate(v);
            }
            return count >= 4 && lip.size.x > 0f && lip.size.z > 0f ? lip : bounds;
        }

        static Mesh BuildMesh(Vector2 radii)
        {
            float radius = Mathf.Min(radii.x, radii.y);
            // 内側の縁から外壁までの丸い面取りを、5つの点で表す。
            float[] radial = { -0.054f, -0.029f, -0.004f, 0.010f, 0.012f };
            float[] height = { 0f, 0.010f, 0.009f, -0.012f, -0.048f };
            int bands = radial.Length;
            var vertices = new Vector3[(Segments + 1) * bands];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[Segments * (bands - 1) * 6];
            int index = 0;
            for (int i = 0; i <= Segments; ++i)
            {
                float u = (float)i / Segments;
                var edge = new Vector3(radii.x * Mathf.Cos(Tau * u), 0f, radii.y * Mathf.Sin(Tau * u));
                for (int j = 0; j < bands; ++j)
                {
                    int v = i * bands + j;
                    vertices[v] = edge * (1f + radial[j])
                        + Vector3.up * (LipLift + height[j] * radius);
                    uv[v] = new Vector2(u, (float)j / (bands - 1));
                    if (j == bands - 1 || i == Segments) continue;
                    triangles[index++] = v; triangles[index++] = v + bands; triangles[index++] = v + 1;
                    triangles[index++] = v + 1; triangles[index++] = v + bands; triangles[index++] = v + bands + 1;
                }
            }
            var result = new Mesh { name = "Glass lip bevel" };
            result.vertices = vertices;
            result.uv = uv;
            result.triangles = triangles;
            result.RecalculateBounds();
            return result;
        }

        void Begin()
        {
            phase = Phase.Challenge;
            elapsed = 0f;
            holdBlend = 0f;
            hasDirection = false;
            lastA = lastB = Vector4.zero;
        }

        void Success()
        {
            if (phase != Phase.Challenge) return;
            phase = Phase.Success;
            elapsed = 0f;
            startA = lastA;
            startB = lastB;
        }

        void End()
        {
            // 判定は EndCurrent の終了イベントの直前に成功を通知する。
            if (phase != Phase.Success) Hide();
        }

        void Hide()
        {
            phase = Phase.Hidden;
            if (rim != null) rim.enabled = false;
        }

        void LateUpdate()
        {
            // 動的に作るリグの中には、Attach の後にコントローラーの参照を受け取るものがある。
            if (judge == null && controller != null) Bind();
            if (phase == Phase.Hidden || rim == null) return;
            if (judge == null || controller == null || controller.gameStateManager == null) { Hide(); return; }
            var state = controller.gameStateManager.State;
            if (state != GamePlayState.Playing && state != GamePlayState.Paused)
            {
                Hide();
                return;
            }
            if (state == GamePlayState.Paused || Time.deltaTime <= 0f) return;
            elapsed += Time.deltaTime;
            // グラスの実際の面を使うので、モデルの基準の回転と今の上下の揺れも含まれる。
            Transform edge = rim.transform;
            Vector3 x = edge.TransformVector(Vector3.right), z = edge.TransformVector(Vector3.forward);
            Vector3 toCamera = view != null ? view.position - edge.position : -z;
            float front = Mathf.Atan2(Vector3.Dot(toCamera, z), Vector3.Dot(toCamera, x)) / Tau;
            if (phase == Phase.Success)
            {
                if (elapsed >= SuccessSeconds) { Hide(); return; }
                float t = elapsed / SuccessSeconds;
                float tail = 1f - Ease(t / 0.55f);
                var a = startA;
                var b = startB;
                a.z *= tail;
                b.z *= tail;
                SetLight(a, b, Light(front + 0.20f * Ease(t), 0.041f, Pulse(t)));
                return;
            }

            float scale = Mathf.Max(0.00001f, Mathf.Max(radii.x, radii.y) * Mathf.Max(x.magnitude, z.magnitude));
            float downhillX = -x.y * radii.x / scale, downhillZ = -z.y * radii.y / scale;
            if (!hasDirection) trackedAngle = front;
            if (downhillX * downhillX + downhillZ * downhillZ > 0.0003f)
            {
                float target = Mathf.Atan2(downhillZ, downhillX) / Tau;
                trackedAngle = hasDirection ? BlendAngle(trackedAngle, target, 1f - Mathf.Exp(-18f * Time.deltaTime)) : target;
                hasDirection = true;
            }
            float progress = judge.HoldProgress;
            if (holdBlend <= 0f) holdSide = Mathf.DeltaAngle(front * 360f, trackedAngle * 360f) >= 0f ? 1f : -1f;
            holdBlend = Mathf.MoveTowards(holdBlend, progress > 0f ? 1f : 0f, 6f * Time.deltaTime);
            float spread = Mathf.Lerp(0.205f, 0.025f, Ease(progress));
            float guideAngle = BlendAngle(trackedAngle, front + holdSide * spread, Ease(holdBlend));
            float reveal = Ease((elapsed - StartSeconds + 0.20f) / 0.20f);
            var guide = Light(guideAngle, 0.035f, reveal * Mathf.Lerp(0.91f, 0.76f, holdBlend));
            var opposite = Light(front - holdSide * spread, 0.032f, reveal * 0.76f * Ease(holdBlend));
            float intro = Mathf.Clamp01(elapsed / StartSeconds);
            var sweep = Light(front + Mathf.Lerp(-0.20f, 0.20f, Ease(intro)), 0.039f, Pulse(intro));
            SetLight(guide, opposite, sweep);
        }

        static float Ease(float t) { return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t)); }
        static float Pulse(float t) { return t <= 0f || t >= 1f ? 0f : Mathf.Sin(Mathf.PI * t); }
        static float BlendAngle(float a, float b, float t)
        {
            return a + Mathf.DeltaAngle(a * 360f, b * 360f) / 360f * t;
        }
        Vector4 Light(float angle, float sigma, float gain)
        {
            return new Vector4(angle, sigma * glintWidth, Mathf.Clamp01(gain * brightness), 0f);
        }
        void SetLight(Vector4 a, Vector4 b, Vector4 c)
        {
            lastA = a;
            lastB = b;
            properties.SetFloat(IntensityId, edgeIntensity);
            properties.SetFloat(GlowId, extraGlow);
            properties.SetFloat(ShoulderId, shoulderContrast);
            properties.SetVector(GlintA, a);
            properties.SetVector(GlintB, b);
            properties.SetVector(GlintC, c);
            rim.SetPropertyBlock(properties);
            rim.enabled = true;
        }

        void OnDestroy()
        {
            if (rim != null) Destroy(rim.gameObject);
            if (mesh != null) Destroy(mesh);
            if (material != null) Destroy(material);
        }
    }
}
