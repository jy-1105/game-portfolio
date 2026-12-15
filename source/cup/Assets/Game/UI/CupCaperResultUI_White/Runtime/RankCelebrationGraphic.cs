using System;
using UnityEngine;
using UnityEngine.UI;

namespace CupCaper.Results
{
    /// <summary>
    /// A / S ランクの祝福演出を、画像素材なしで一枚の UI メッシュに描画します。
    /// ランクと数値の背面に配置し、入力やゲームの時間には触れません。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class RankCelebrationGraphic : MaskableGraphic
    {
        private static readonly Color Ice = new Color(0.64f, 0.91f, 1f, 1f);
        private static readonly Color Teal = new Color(0.34f, 0.77f, 0.90f, 1f);
        private static readonly Color Gold = new Color(0.965f, 0.843f, 0.541f, 1f);
        private static readonly Color PaleGold = new Color(1f, 0.95f, 0.76f, 1f);
        private static readonly float[] HaloStops = { 0f, 0.36f, 0.68f, 1f };
        private static readonly float[] HaloAlphas = { 0.04f, 1f, 0.42f, 0f };

        private RectTransform rankTarget;
        private bool playing;
        private bool specialRank;
        private bool quietMotion;
        private float elapsed;
        private float strength;
        private float duration;
        private float scale = 1f;
        private Vector2 center;

        public bool IsPlaying { get { return playing; } }
        public float Duration { get { return duration; } }

        protected override void Awake()
        {
            base.Awake();
            raycastTarget = false;
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            raycastTarget = false;
        }

        /// <summary>ランク表示の直前に呼びます。小文字や前後の空白も受け付けます。</summary>
        public void Play(string rank, RectTransform target, float intensity, bool reducedMotion)
        {
            StopAndClear();
            string value = string.IsNullOrWhiteSpace(rank) ? string.Empty : rank.Trim();
            specialRank = string.Equals(value, "S", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "S+", StringComparison.OrdinalIgnoreCase);
            bool rankA = string.Equals(value, "A", StringComparison.OrdinalIgnoreCase);
            if ((!specialRank && !rankA) || target == null)
                return;

            strength = float.IsNaN(intensity) || float.IsInfinity(intensity)
                ? 1f : Mathf.Clamp(intensity, 0f, 1.5f);
            if (strength <= 0f)
                return;

            rankTarget = target;
            quietMotion = reducedMotion;
            duration = quietMotion ? 0.68f : specialRank ? 3.4f : 2.4f;
            elapsed = 0f;
            playing = true;
            raycastTarget = false;
            enabled = true;
            SetVerticesDirty();
        }

        public void StopAndClear()
        {
            playing = false;
            elapsed = 0f;
            rankTarget = null;
            SetVerticesDirty();
        }

        private void Update()
        {
            if (!playing)
                return;
            if (rankTarget == null)
            {
                StopAndClear();
                return;
            }
            // 結果画面で timeScale が 0 でも最後まで再生します。
            elapsed += Time.unscaledDeltaTime;
            if (elapsed >= duration)
                StopAndClear();
            else
                SetVerticesDirty();
        }

        protected override void OnDisable()
        {
            playing = false;
            rankTarget = null;
            elapsed = 0f;
            base.OnDisable();
        }

        public override bool Raycast(Vector2 screenPoint, Camera eventCamera)
        {
            return false;
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (!playing || rankTarget == null)
                return;

            Rect bounds = rectTransform.rect;
            scale = Mathf.Min(bounds.width / 1920f, bounds.height / 1080f);
            if (scale <= 0f)
                return;
            center = rectTransform.InverseTransformPoint(rankTarget.TransformPoint(rankTarget.rect.center));

            if (quietMotion)
            {
                DrawQuietCelebration(mesh);
                return;
            }

            float lead = specialRank ? 0.18f : 0.12f;
            Color main = specialRank ? Gold : Ice;
            if (elapsed < lead)
            {
                DrawAnticipation(mesh, elapsed / lead, main);
                return;
            }

            float age = elapsed - lead;
            float fade = 1f - Smooth01((age - 0.45f) / (specialRank ? 2.5f : 1.55f));
            Halo(mesh, center, (specialRank ? 265f : 220f) * scale, main, 0.21f * fade);
            DrawRays(mesh, age, main);
            DrawWave(mesh, age, main, specialRank ? 315f : 278f, 0.76f);
            if (specialRank)
                DrawWave(mesh, age - 0.16f, PaleGold, 286f, 0.63f);
            DrawBurst(mesh, age);
            DrawOrbitGlints(mesh, age, main);
            if (specialRank)
            {
                DrawEdgeConfetti(mesh, age, 0);
                DrawEdgeConfetti(mesh, age - 0.42f, 1);
            }
        }

        private void DrawAnticipation(VertexHelper mesh, float progress, Color main)
        {
            float p = Smooth01(progress);
            Halo(mesh, center, (95f + 70f * p) * scale, main, 0.13f * p);
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI * 0.25f + 0.2f;
                Vector2 point = center + Direction(angle) * Mathf.Lerp(185f, 126f, p) * scale;
                Star(mesh, point, (3f + 3f * p) * scale, angle, main, p * 0.7f);
            }
        }

        private void DrawQuietCelebration(VertexHelper mesh)
        {
            // 動きを抑える設定では、固定位置の後光と星を一度だけ滑らかに表示します。
            float envelope = Smooth01(elapsed / 0.16f) * (1f - Smooth01((elapsed - 0.28f) / 0.4f));
            Color main = specialRank ? Gold : Ice;
            Halo(mesh, center, 200f * scale, main, 0.22f * envelope);
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI * 0.25f + 0.2f;
                Vector2 point = center + Direction(angle) * 168f * scale;
                Star(mesh, point, (i % 2 == 0 ? 10f : 6f) * scale, 0f, main, envelope * 0.8f);
            }
        }

        private void DrawRays(VertexHelper mesh, float age, Color main)
        {
            float envelope = Smooth01(age / 0.10f) * (1f - Smooth01((age - 0.28f) / 1.10f));
            if (envelope <= 0f)
                return;
            int count = specialRank ? 18 : 12;
            for (int i = 0; i < count; i++)
            {
                float angle = i * Mathf.PI * 2f / count + 0.06f * age;
                Vector2 dir = Direction(angle);
                Vector2 side = new Vector2(-dir.y, dir.x);
                Vector2 inner = center + dir * 112f * scale;
                Vector2 outer = center + dir * (230f + 82f * Seed(i, 2)) * scale;
                float halfWidth = (specialRank ? 21f : 13f) * scale;
                AddQuad(mesh, inner - side * 3f * scale, inner + side * 3f * scale,
                    outer + side * halfWidth, outer - side * halfWidth,
                    Shade(main, 0.28f * envelope, inner), Shade(main, 0.28f * envelope, inner),
                    Shade(main, 0f, outer), Shade(main, 0f, outer));
            }
        }

        private void DrawWave(VertexHelper mesh, float age, Color main, float maximumRadius, float alpha)
        {
            if (age < 0f || age > 0.95f)
                return;
            float p = Mathf.Clamp01(age / 0.95f);
            float radius = Mathf.Lerp(92f, maximumRadius, 1f - Mathf.Pow(1f - p, 3f)) * scale;
            float width = Mathf.Lerp(9f, 2f, p) * scale;
            float opacity = alpha * (1f - p) * Smooth01(age / 0.035f);
            Ring(mesh, center, radius, width, main, opacity);
        }

        private void DrawBurst(VertexHelper mesh, float age)
        {
            int count = specialRank ? 60 : 28;
            for (int i = 0; i < count; i++)
            {
                float delay = Seed(i, 1) * 0.12f;
                float t = age - delay;
                float life = 0.9f + Seed(i, 3) * (specialRank ? 1.1f : 0.65f);
                if (t < 0f || t > life)
                    continue;
                float angle = i * 2.399963f + Seed(i, 4) * 0.18f;
                Vector2 dir = Direction(angle);
                float travel = (specialRank ? 145f : 110f) + 110f * Seed(i, 5);
                float radius = 104f + 24f * Seed(i, 6) + travel * (1f - Mathf.Exp(-t * 2.1f));
                Vector2 point = center + (dir * radius + Vector2.down * (35f * t * t)) * scale;
                float opacity = Smooth01(t / 0.045f) * (1f - Smooth01(t / life));
                float size = (4.5f + 7f * Seed(i, 7)) * (1f - 0.35f * t / life) * scale;
                Color tint = specialRank ? (i % 4 == 0 ? Ice : i % 3 == 0 ? PaleGold : Gold)
                    : (i % 3 == 0 ? Color.white : i % 3 == 1 ? Ice : Teal);
                if (i % 3 == 0)
                {
                    Vector2 tail = point - dir * (15f + 14f * opacity) * scale;
                    Trail(mesh, tail, point, 2.3f * scale, tint, opacity * 0.55f);
                }
                if (i % 3 == 1)
                    Droplet(mesh, point, size * 0.75f, angle, tint, opacity);
                else
                    Star(mesh, point, size, angle + t * (Seed(i, 8) - 0.5f), tint, opacity);
            }
        }

        private void DrawOrbitGlints(VertexHelper mesh, float age, Color main)
        {
            int count = specialRank ? 14 : 8;
            for (int i = 0; i < count; i++)
            {
                float delay = 0.48f + Seed(i, 9) * (specialRank ? 1.65f : 0.95f);
                float t = age - delay;
                if (t < 0f || t > 0.72f)
                    continue;
                float angle = i * 2.399963f + age * 0.13f;
                float radius = 154f + 42f * Seed(i, 10);
                Vector2 point = center + Direction(angle) * radius * scale;
                float envelope = Mathf.Sin(t / 0.72f * Mathf.PI);
                Star(mesh, point, (5f + 8f * envelope) * scale, 0f, main, envelope * 0.82f);
            }
        }

        private void DrawEdgeConfetti(VertexHelper mesh, float age, int wave)
        {
            if (age < 0f)
                return;
            Rect rect = rectTransform.rect;
            for (int sideIndex = 0; sideIndex < 2; sideIndex++)
            {
                float inward = sideIndex == 0 ? 1f : -1f;
                float originX = sideIndex == 0 ? 110f : 1810f;
                for (int i = 0; i < 18; i++)
                {
                    int seed = i + sideIndex * 37 + wave * 71;
                    float t = age - Seed(seed, 11) * 0.16f;
                    float life = 1.7f + Seed(seed, 12) * 0.9f;
                    if (t < 0f || t > life)
                        continue;
                    float x = originX + inward * (35f + Seed(seed, 13) * 70f) * t;
                    float y = 665f - (300f + Seed(seed, 14) * 200f) * t + 155f * t * t;
                    Vector2 point = new Vector2(rect.xMin + x / 1920f * rect.width,
                        rect.yMax - y / 1080f * rect.height);
                    float alpha = Smooth01(t / 0.06f) * (1f - Smooth01((t - life * 0.60f) / (life * 0.40f)));
                    float rotation = Seed(seed, 15) * Mathf.PI * 2f + t * (2f + Seed(seed, 16) * 5f);
                    float width = (4.5f + 4f * Seed(seed, 17)) * scale;
                    float height = (7f + 8f * Seed(seed, 18)) * scale;
                    float tumble = 0.25f + 0.75f * Mathf.Abs(Mathf.Cos(t * 8f + seed));
                    Color tint = i % 4 == 0 ? Ice : i % 3 == 0 ? PaleGold : Gold;
                    if (i % 5 == 0)
                        Star(mesh, point, height * 0.9f, rotation, tint, alpha);
                    else
                        Confetti(mesh, point, width * tumble, height, rotation, tint, alpha);
                }
            }
        }

        private void Halo(VertexHelper mesh, Vector2 origin, float radius, Color tint, float opacity)
        {
            const int segments = 48;
            for (int band = 0; band < 3; band++)
            {
                for (int i = 0; i < segments; i++)
                {
                    Vector2 a = Direction(i * Mathf.PI * 2f / segments);
                    Vector2 b = Direction((i + 1) * Mathf.PI * 2f / segments);
                    Vector2 p0 = origin + a * radius * HaloStops[band];
                    Vector2 p1 = origin + b * radius * HaloStops[band];
                    Vector2 p2 = origin + b * radius * HaloStops[band + 1];
                    Vector2 p3 = origin + a * radius * HaloStops[band + 1];
                    AddQuad(mesh, p0, p1, p2, p3,
                        Shade(tint, opacity * HaloAlphas[band], p0), Shade(tint, opacity * HaloAlphas[band], p1),
                        Shade(tint, opacity * HaloAlphas[band + 1], p2), Shade(tint, opacity * HaloAlphas[band + 1], p3));
                }
            }
        }

        private void Ring(VertexHelper mesh, Vector2 origin, float radius, float width, Color tint, float opacity)
        {
            const int segments = 72;
            for (int i = 0; i < segments; i++)
            {
                Vector2 a = Direction(i * Mathf.PI * 2f / segments);
                Vector2 b = Direction((i + 1) * Mathf.PI * 2f / segments);
                for (int band = 0; band < 2; band++)
                {
                    float inner = radius + (band - 1) * width;
                    float outer = inner + width;
                    Vector2 p0 = origin + a * inner;
                    Vector2 p1 = origin + b * inner;
                    Vector2 p2 = origin + b * outer;
                    Vector2 p3 = origin + a * outer;
                    float inAlpha = band == 0 ? 0f : opacity;
                    float outAlpha = band == 0 ? opacity : 0f;
                    AddQuad(mesh, p0, p1, p2, p3, Shade(tint, inAlpha, p0), Shade(tint, inAlpha, p1),
                        Shade(tint, outAlpha, p2), Shade(tint, outAlpha, p3));
                }
            }
        }

        private void Star(VertexHelper mesh, Vector2 origin, float radius, float rotation, Color tint, float opacity)
        {
            int start = mesh.currentVertCount;
            AddVertex(mesh, origin, Shade(Color.Lerp(tint, Color.white, 0.65f), opacity, origin));
            for (int i = 0; i < 8; i++)
            {
                float distance = (i % 2 == 0 ? 1f : 0.23f) * radius;
                Vector2 p = origin + Direction(rotation + i * Mathf.PI * 0.25f) * distance;
                AddVertex(mesh, p, Shade(tint, opacity * 0.85f, p));
            }
            for (int i = 0; i < 8; i++)
                mesh.AddTriangle(start, start + 1 + i, start + 1 + (i + 1) % 8);
        }

        private void Droplet(VertexHelper mesh, Vector2 origin, float radius, float rotation, Color tint, float opacity)
        {
            int start = mesh.currentVertCount;
            AddVertex(mesh, origin, Shade(Color.Lerp(tint, Color.white, 0.6f), opacity, origin));
            Vector2 forward = Direction(rotation);
            Vector2 side = new Vector2(-forward.y, forward.x);
            const int segments = 12;
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                float longitudinal = Mathf.Cos(a) * radius * (Mathf.Cos(a) > 0f ? 1.7f : 0.85f);
                Vector2 point = origin + forward * longitudinal + side * Mathf.Sin(a) * radius * 0.60f;
                AddVertex(mesh, point, Shade(tint, opacity * 0.8f, point));
            }
            for (int i = 0; i < segments; i++)
                mesh.AddTriangle(start, start + 1 + i, start + 1 + (i + 1) % segments);
        }

        private void Trail(VertexHelper mesh, Vector2 from, Vector2 to, float width, Color tint, float opacity)
        {
            Vector2 direction = (to - from).normalized;
            Vector2 side = new Vector2(-direction.y, direction.x) * width;
            AddQuad(mesh, from - side * 0.1f, from + side * 0.1f, to + side, to - side,
                Shade(tint, 0f, from), Shade(tint, 0f, from), Shade(tint, opacity, to), Shade(tint, opacity, to));
        }

        private void Confetti(VertexHelper mesh, Vector2 origin, float width, float height, float angle, Color tint, float opacity)
        {
            Vector2 up = Direction(angle) * height * 0.5f;
            Vector2 right = new Vector2(-Mathf.Sin(angle), Mathf.Cos(angle)) * width * 0.5f;
            Color32 shade = Shade(tint, opacity, origin);
            AddQuad(mesh, origin - up - right, origin - up + right, origin + up + right,
                origin + up - right, shade, shade, shade, shade);
        }

        private Color32 Shade(Color tint, float alpha, Vector2 point)
        {
            tint.a = Mathf.Clamp01(alpha * strength * Readability(point));
            return tint;
        }

        private float Readability(Vector2 point)
        {
            Rect rect = rectTransform.rect;
            float x = (point.x - rect.xMin) / rect.width * 1920f;
            float y = (rect.yMax - point.y) / rect.height * 1080f;
            float border = Smooth01(x / 35f) * Smooth01((1920f - x) / 35f)
                * Smooth01(y / 35f) * Smooth01((1080f - y) / 35f);
            // 両端の紙吹雪以外は、記録表示と操作ボタンの領域に入る前に消します。
            if (x > 330f && x < 1590f)
                border *= 1f - Smooth01((y - 620f) / 85f);
            // 右側の水量の数字へ大きな光が重ならないよう、中央から右を減衰します。
            if (x > 860f && x < 1590f && y > 300f && y < 620f)
                border *= 1f - Smooth01((x - 860f) / 90f);
            return border;
        }

        private static void AddQuad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d,
            Color32 ca, Color32 cb, Color32 cc, Color32 cd)
        {
            int start = mesh.currentVertCount;
            AddVertex(mesh, a, ca);
            AddVertex(mesh, b, cb);
            AddVertex(mesh, c, cc);
            AddVertex(mesh, d, cd);
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start, start + 2, start + 3);
        }

        private static void AddVertex(VertexHelper mesh, Vector2 point, Color32 tint)
        {
            UIVertex vertex = UIVertex.simpleVert;
            vertex.position = new Vector3(point.x, point.y, 0f);
            vertex.color = tint;
            vertex.uv0 = Vector2.zero;
            mesh.AddVert(vertex);
        }

        private static Vector2 Direction(float angle)
        {
            return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }

        private static float Smooth01(float value)
        {
            value = Mathf.Clamp01(value);
            return value * value * (3f - 2f * value);
        }

        private static float Seed(int index, int salt)
        {
            // UnityEngine.Random の状態を変えず、毎回同じ粒子配置を再現します。
            float value = Mathf.Sin((index + 1) * 12.9898f + salt * 78.233f) * 43758.5453f;
            return value - Mathf.Floor(value);
        }
    }
}
