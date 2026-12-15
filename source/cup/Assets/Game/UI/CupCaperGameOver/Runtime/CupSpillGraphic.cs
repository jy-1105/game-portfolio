using UnityEngine;
using UnityEngine.UI;

namespace CupCaper.GameOverUI
{
    /// <summary>
    /// 軽量で毎回同じ結果になる 2D の UI 用の水。1つのメッシュでカップの中・こぼれる流れ・しずくを描く。
    /// 基準は 1920 x 1080、中央が原点、上が +Y。3D の液体やゲームの水量の計算ではなく、演出用の絵。
    /// </summary>
    [AddComponentMenu("UI/Cup Caper/Cup Spill Graphic")]
    public sealed class CupSpillGraphic : MaskableGraphic
    {
        public Vector2 cupCenter = new Vector2(-100f, 10f);
        public float cupScale = 240f / 144f;
        public Color waterColor = new Color(126f / 255f, 165f / 255f, 180f / 255f, 0.96f);
        public Color highlightColor = new Color(185f / 255f, 209f / 255f, 218f / 255f, 0.6f);

        [SerializeField, Range(0f, 1f)] private float startingFill = 0.72f;
        [SerializeField, Range(0f, 3.2f)] private float sequenceTime;

        // 元の 144 x 180 の SVG のカップ座標。白い輪郭から内側に入れた境界。
        private static readonly Vector2[] Interior =
        {
            new Vector2(16f, 17f), new Vector2(128f, 17f),
            new Vector2(113f, 160f), new Vector2(106f, 164f),
            new Vector2(38f, 164f), new Vector2(31f, 160f)
        };

        private readonly Vector2[] _rotated = new Vector2[6];
        private readonly Vector2[] _clipped = new Vector2[12];
        private readonly Vector2[] _ribbon = new Vector2[34];
        private float _cachedFill = -1f;
        private float _spillStart = 0.74f;

        public float SpillStartTime
        {
            get { EnsureFillTiming(); return _spillStart; }
        }

        public void SetVisual(float time, float fill)
        {
            sequenceTime = Mathf.Clamp(Finite(time), 0f, 3.2f);
            startingFill = Mathf.Clamp01(Finite(fill));
            EnsureFillTiming();
            SetVerticesDirty();
        }

        public void ResetVisual(float fill)
        {
            SetVisual(0f, fill);
        }

        public void SetEmpty()
        {
            SetVisual(3.2f, 0f);
        }

        /// <summary>正の値は時計回り。実際の RectTransform の Z 回転はその符号を反転した値。</summary>
        public static float TiltDegrees(float time)
        {
            float pouringTilt = 68f * SmoothRange(0.45f, 1f, time) + 37f * SmoothRange(1f, 2.05f, time);
            return pouringTilt * (1f - SmoothRange(2.35f, 2.95f, time));
        }

        public static float DrainFraction(float time)
        {
            return SmoothRange(0.65f, 2.05f, time);
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (startingFill <= 0f)
                return;

            EnsureFillTiming();
            float angle = -TiltDegrees(sequenceTime) * Mathf.Deg2Rad;
            for (int i = 0; i < Interior.Length; i++)
                _rotated[i] = TransformCupPoint(Interior[i], angle);
            DrawInterior(mesh);
            DrawStream(mesh);
            DrawDroplets(mesh);
            DrawRipple(mesh);
        }

        private void DrawInterior(VertexHelper mesh)
        {
            // 縁に届くまでは最初の水量を保つ。その後は下側の縁が残りの量を決め、水面を注ぎ口に付けたままにする。
            // 空になった後は、立ち直るアニメーション中に水を戻さない。
            if (sequenceTime >= 1.6f || startingFill <= 0f)
                return;
            float fullArea = Area(_rotated, _rotated.Length);
            float targetArea = fullArea * startingFill;
            float low = _rotated[0].y;
            float high = low;
            for (int i = 1; i < _rotated.Length; i++)
            {
                low = Mathf.Min(low, _rotated[i].y);
                high = Mathf.Max(high, _rotated[i].y);
            }
            // 多角形の面積で水平な水面の高さを二分探索する。カップが回っても画面上で水平のまま。
            // 下側の縁の高さが、入っていられる量の上限になる。
            for (int iteration = 0; iteration < 18; iteration++)
            {
                float middle = (low + high) * 0.5f;
                int count = ClipBelow(middle);
                if (Area(_clipped, count) < targetArea) low = middle;
                else high = middle;
            }
            float level = Mathf.Min((low + high) * 0.5f, Mathf.Min(_rotated[0].y, _rotated[1].y));
            int vertices = ClipBelow(level);
            AddPolygon(mesh, _clipped, vertices, waterColor);

            float left = float.PositiveInfinity;
            float right = float.NegativeInfinity;
            for (int i = 0; i < vertices; i++)
            {
                if (Mathf.Abs(_clipped[i].y - level) < 0.05f)
                {
                    left = Mathf.Min(left, _clipped[i].x);
                    right = Mathf.Max(right, _clipped[i].x);
                }
            }
            if (right > left + 2f)
                AddSegment(mesh, new Vector2(left, level - 1f), new Vector2(right, level - 1f), 1.8f, highlightColor);
        }

        private int ClipBelow(float level)
        {
            int count = 0;
            Vector2 previous = _rotated[_rotated.Length - 1];
            bool previousInside = previous.y <= level;
            for (int i = 0; i < _rotated.Length; i++)
            {
                Vector2 current = _rotated[i];
                bool currentInside = current.y <= level;
                if (currentInside != previousInside)
                {
                    float t = (level - previous.y) / (current.y - previous.y);
                    _clipped[count++] = Vector2.LerpUnclamped(previous, current, t);
                }
                if (currentInside)
                    _clipped[count++] = current;
                previous = current;
                previousInside = currentInside;
            }
            return count;
        }

        private void DrawStream(VertexHelper mesh)
        {
            float t = sequenceTime;
            if (t <= _spillStart || t >= 2.5f)
                return;
            // 入っていられる量の終わり近くで、流れ出す点を離れる位置に固定する。
            // 出た後の流れは弧に沿って落ち、空のカップから注ぎ続けたり、立ち直るカップについて行ったりしない。
            float sourceTime = Mathf.Min(t, 1.6f);
            Vector2 source = TransformCupPoint(new Vector2(128f, 17f), -TiltDegrees(sourceTime) * Mathf.Deg2Rad);
            Vector2 destination = new Vector2(160f, -255f);  // 基準の左上座標では (1120,795)
            Vector2 control = source + new Vector2(100f, 8f);
            float start = SmoothRange(1.6f, 2.5f, t);
            float end = SmoothRange(_spillStart, _spillStart + 0.45f, t);
            if (end - start < 0.001f)
                return;
            float strength = SmoothRange(_spillStart, _spillStart + 0.2f, t) * (1f - SmoothRange(2.1f, 2.5f, t));
            float fillWeight = Mathf.Sqrt(startingFill);
            Color shade = waterColor;
            shade.a *= strength;
            const int segments = 16;
            for (int i = 0; i <= segments; i++)
            {
                float along = Mathf.Lerp(start, end, i / (float)segments);
                Vector2 p = Quadratic(source, control, destination, along);
                Vector2 tangent = 2f * ((1f - along) * (control - source) + along * (destination - control));
                Vector2 normal = new Vector2(-tangent.y, tangent.x).normalized;
                float width = Mathf.Lerp(20f, 11f, along) * fillWeight * strength;
                width *= 1f + 0.08f * Mathf.Sin(along * 17f - t * 12f);
                _ribbon[i * 2] = p - normal * width * 0.5f;
                _ribbon[i * 2 + 1] = p + normal * width * 0.5f;
            }
            int first = mesh.currentVertCount;
            for (int i = 0; i < _ribbon.Length; i++)
                AddVertex(mesh, _ribbon[i], shade);
            for (int i = 0; i < segments; i++)
            {
                int v = first + i * 2;
                mesh.AddTriangle(v, v + 1, v + 2);
                mesh.AddTriangle(v + 1, v + 3, v + 2);
            }
            Color shine = highlightColor;
            shine.a *= strength * 0.55f;
            for (int i = 0; i < segments; i++)
            {
                Vector2 a = Vector2.Lerp(_ribbon[i * 2], _ribbon[i * 2 + 1], 0.72f);
                Vector2 b = Vector2.Lerp(_ribbon[(i + 1) * 2], _ribbon[(i + 1) * 2 + 1], 0.72f);
                AddSegment(mesh, a, b, 1.6f * strength, shine);
            }
        }

        private void DrawDroplets(VertexHelper mesh)
        {
            // 出る時刻と放物線の軌道は固定。全体の Random・GameObject・毎フレームの割り当ては使わない。
            // 主なしずく 17 個と遅れて出る 3 個。それぞれ立体感のために少しずらしたハイライトを付ける。
            for (int i = 0; i < 20; i++)
            {
                float birth = i < 17 ? 0.86f + i * 0.067f : 2.02f + (i - 17) * 0.055f;
                if (birth < _spillStart)
                    continue;
                float age = sequenceTime - birth;
                float life = i < 17 ? 0.51f : 0.43f;
                if (age < 0f || age > life)
                    continue;
                Vector2 source = TransformCupPoint(new Vector2(128f, 17f), -TiltDegrees(Mathf.Min(birth, 2.05f)) * Mathf.Deg2Rad);
                float variation = Mathf.Sin(i * 2.39996f);
                Vector2 velocity = new Vector2(135f + variation * 95f, 45f + Mathf.Cos(i * 1.71f) * 100f);
                Vector2 position = source + velocity * age + new Vector2(0f, -480f) * age * age;
                float fade = SmoothRange(0f, 0.04f, age) * (1f - SmoothRange(life - 0.15f, life, age));
                float radius = (3.1f + (i % 4) * 0.7f) * Mathf.Sqrt(startingFill);
                Color shade = waterColor;
                shade.a *= fade;
                AddEllipse(mesh, position, radius, radius * (1.15f + age), shade, 10);
                Color shine = highlightColor;
                shine.a *= fade;
                AddEllipse(mesh, position + new Vector2(-radius * 0.28f, radius * 0.3f), radius * 0.27f, radius * 0.34f, shine, 6);
            }
        }

        private void DrawRipple(VertexHelper mesh)
        {
            float t = sequenceTime;
            float arrival = _spillStart + 0.43f;
            if (t < arrival || t > 2.85f)
                return;
            Color shade = waterColor;
            shade.a *= 0.12f * SmoothRange(arrival, arrival + 0.32f, t) * (1f - SmoothRange(2.3f, 2.85f, t));
            AddEllipse(mesh, new Vector2(160f, -255f), 38f * Mathf.Sqrt(startingFill), 4.5f, shade, 24);
        }

        private Vector2 TransformCupPoint(Vector2 original, float radians)
        {
            Vector2 p = new Vector2(original.x - 72f, 90f - original.y) * cupScale;
            float c = Mathf.Cos(radians);
            float s = Mathf.Sin(radians);
            return cupCenter + new Vector2(p.x * c - p.y * s, p.x * s + p.y * c);
        }

        private void EnsureFillTiming()
        {
            if (_cachedFill == startingFill)
                return;
            _cachedFill = startingFill;
            if (startingFill <= 0f)
            {
                _spillStart = 1.6f;
                return;
            }
            // この水量で下側の縁に最初に届く時刻を求める（水量が変わったときだけ）。
            // 容量は、縁より下の面積を回転した内側全体の面積で割った値。
            float low = 0.45f;
            float high = 1.6f;
            for (int iteration = 0; iteration < 18; iteration++)
            {
                float middle = (low + high) * 0.5f;
                float angle = -TiltDegrees(middle) * Mathf.Deg2Rad;
                for (int i = 0; i < Interior.Length; i++)
                    _rotated[i] = TransformCupPoint(Interior[i], angle);
                int vertices = ClipBelow(Mathf.Min(_rotated[0].y, _rotated[1].y));
                float capacity = Area(_clipped, vertices) / Mathf.Max(Area(_rotated, _rotated.Length), 0.001f);
                if (capacity > startingFill) low = middle;
                else high = middle;
            }
            _spillStart = (low + high) * 0.5f;
        }

        private static Vector2 Quadratic(Vector2 start, Vector2 control, Vector2 end, float t)
        {
            float inverse = 1f - t;
            return inverse * inverse * start + 2f * inverse * t * control + t * t * end;
        }

        private static float Area(Vector2[] polygon, int count)
        {
            if (count < 3) return 0f;
            float sum = 0f;
            for (int i = 0; i < count; i++)
            {
                Vector2 a = polygon[i];
                Vector2 b = polygon[(i + 1) % count];
                sum += a.x * b.y - b.x * a.y;
            }
            return Mathf.Abs(sum) * 0.5f;
        }

        private static void AddPolygon(VertexHelper mesh, Vector2[] vertices, int count, Color shade)
        {
            if (count < 3) return;
            int first = mesh.currentVertCount;
            for (int i = 0; i < count; i++) AddVertex(mesh, vertices[i], shade);
            for (int i = 1; i < count - 1; i++) mesh.AddTriangle(first, first + i, first + i + 1);
        }

        private static void AddSegment(VertexHelper mesh, Vector2 a, Vector2 b, float width, Color shade)
        {
            Vector2 delta = b - a;
            Vector2 normal = new Vector2(-delta.y, delta.x).normalized * width * 0.5f;
            int first = mesh.currentVertCount;
            AddVertex(mesh, a - normal, shade);
            AddVertex(mesh, a + normal, shade);
            AddVertex(mesh, b + normal, shade);
            AddVertex(mesh, b - normal, shade);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }

        private static void AddEllipse(VertexHelper mesh, Vector2 center, float rx, float ry, Color shade, int sides)
        {
            int first = mesh.currentVertCount;
            AddVertex(mesh, center, shade);
            for (int i = 0; i < sides; i++)
            {
                float angle = i * Mathf.PI * 2f / sides;
                AddVertex(mesh, center + new Vector2(Mathf.Cos(angle) * rx, Mathf.Sin(angle) * ry), shade);
            }
            for (int i = 0; i < sides; i++) mesh.AddTriangle(first, first + 1 + i, first + 1 + (i + 1) % sides);
        }

        private static void AddVertex(VertexHelper mesh, Vector2 position, Color shade)
        {
            mesh.AddVert(new Vector3(position.x, position.y, 0f), shade, Vector2.zero);
        }

        public static float SmoothRange(float begin, float end, float value)
        {
            float t = Mathf.Clamp01((value - begin) / (end - begin));
            return t * t * (3f - 2f * t);
        }

        private static float Finite(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
        }
    }
}
