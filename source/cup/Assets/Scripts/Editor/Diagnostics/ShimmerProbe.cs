using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

// カメラを移動しながら連続撮影し、指定範囲で明暗が反転する画素を数える。
public static class ShimmerProbe
{
    const int Width = 1920, Height = 1080, Frames = 10;
    const float StepMetres = 0.042f;

    // 計測範囲は画像の左上が原点。比較用画像には切り出した領域を拡大して並べる。
    public static string Measure(Vector3 view, Vector3 forward, RectInt region, Color background, string montagePath, int msaa = 0)
    {
        int savedMsaa = QualitySettings.antiAliasing;
        QualitySettings.antiAliasing = msaa;
        var go = new GameObject("~ShimmerProbe") { hideFlags = HideFlags.HideAndDontSave };
        RenderTexture target = null;
        Texture2D texture = null;
        try
        {
            Camera camera = MakeCamera(go, background, msaa);
            var descriptor = new RenderTextureDescriptor(Width, Height, RenderTextureFormat.ARGB32, 24) { sRGB = true, msaaSamples = Mathf.Max(1, msaa) };
            target = new RenderTexture(descriptor);
            target.Create();
            camera.targetTexture = target;
            texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);

            var luminance = new byte[Frames][];
            var color = new Color32[Frames][];
            for (int f = 0; f < Frames; f++)
            {
                go.transform.position = view + forward * (f * StepMetres);
                go.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
                camera.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                texture.Apply();
                Color32[] pixels = texture.GetPixels32();
                var frame = new byte[Width * Height];
                for (int i = 0; i < pixels.Length; i++) frame[i] = Luminance(pixels[i]);
                luminance[f] = frame;
                color[f] = pixels;
            }
            camera.targetTexture = null;
            RenderTexture.active = null;

            int count = 0;
            var columns = new int[Width];
            int bottom = Height - region.yMax, top = Height - region.yMin;
            for (int y = bottom; y < top; y++)
                for (int x = region.xMin; x < region.xMax; x++)
                {
                    int i = y * Width + x, flips = 0, previous = 0;
                    for (int f = 1; f < Frames; f++)
                    {
                        int delta = luminance[f][i] - luminance[f - 1][i];
                        int sign = delta > 18 ? 1 : delta < -18 ? -1 : 0;
                        if (sign == 0) continue;
                        if (previous != 0 && sign != previous) flips++;
                        previous = sign;
                    }
                    if (flips < 2) continue;
                    count++;
                    columns[x]++;
                }

            if (!string.IsNullOrEmpty(montagePath)) SaveMontage(color, region, montagePath);

            var hot = columns.Select((n, x) => new { n, x })
                .Where(c => c.n > 0)
                .OrderByDescending(c => c.n)
                .Take(6)
                .Select(c => c.x + ":" + c.n);
            return "count=" + count + " columns(x:n)=" + string.Join(" ", hot);
        }
        finally
        {
            QualitySettings.antiAliasing = savedMsaa;
            RenderTexture.active = null;
            if (target != null) Object.DestroyImmediate(target);
            if (texture != null) Object.DestroyImmediate(texture);
            Object.DestroyImmediate(go);
        }
    }

    // 毎フレーム1mmだけカメラを動かし、奥行きの競合が疑われる画素を赤で記録する。
    public static int MeasureDepthSwaps(Vector3 view, Vector3 forward, Color background, string imagePath)
    {
        const int frames = 8, threshold = 14;
        var go = new GameObject("~ShimmerProbe") { hideFlags = HideFlags.HideAndDontSave };
        RenderTexture target = null;
        Texture2D texture = null;
        try
        {
            Camera camera = MakeCamera(go, background, 0);
            target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            camera.targetTexture = target;
            texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);

            byte[] low = null, high = null, first = null;
            for (int f = 0; f < frames; f++)
            {
                go.transform.position = view + forward * (f * 0.001f);
                go.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
                camera.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                texture.Apply();
                Color32[] pixels = texture.GetPixels32();
                if (low == null)
                {
                    low = new byte[pixels.Length];
                    high = new byte[pixels.Length];
                    first = new byte[pixels.Length];
                    for (int i = 0; i < low.Length; i++) low[i] = 255;
                }
                for (int i = 0; i < pixels.Length; i++)
                {
                    byte value = Luminance(pixels[i]);
                    if (f == 0) first[i] = value;
                    if (value < low[i]) low[i] = value;
                    if (value > high[i]) high[i] = value;
                }
            }
            camera.targetTexture = null;
            RenderTexture.active = null;

            var marked = new Color32[low.Length];
            for (int i = 0; i < marked.Length; i++)
            {
                bool swapped = high[i] - low[i] >= threshold;
                marked[i] = swapped ? new Color32(255, 30, 30, 255) : new Color32(first[i], first[i], first[i], 255);
            }

            // 輪郭の移動を除くため、周囲を含む3×3画素すべてが変化した領域だけを数える。
            int solid = 0;
            for (int y = 1; y < Height - 1; y++)
                for (int x = 1; x < Width - 1; x++)
                {
                    bool all = true;
                    for (int dy = -1; dy <= 1 && all; dy++)
                        for (int dx = -1; dx <= 1 && all; dx++)
                        {
                            int neighbor = (y + dy) * Width + x + dx;
                            if (high[neighbor] - low[neighbor] < threshold) all = false;
                        }
                    if (all) solid++;
                }

            var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            image.SetPixels32(marked);
            image.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(imagePath));
            File.WriteAllBytes(imagePath, image.EncodeToPNG());
            Object.DestroyImmediate(image);
            return solid;
        }
        finally
        {
            RenderTexture.active = null;
            if (target != null) Object.DestroyImmediate(target);
            if (texture != null) Object.DestroyImmediate(texture);
            Object.DestroyImmediate(go);
        }
    }

    // 指定画素を通るレイと交差した面を、カメラに近い順に返す。
    public static string HitsAt(Vector3 view, Vector3 forward, int x, int imageY, Transform root, int maxHits = 5)
    {
        var go = new GameObject("~ShimmerProbe") { hideFlags = HideFlags.HideAndDontSave };
        var result = new StringBuilder();
        try
        {
            Camera camera = MakeCamera(go, Color.black, 0);
            camera.pixelRect = new Rect(0, 0, Width, Height);
            go.transform.position = view;
            go.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
            Ray ray = camera.ViewportPointToRay(new Vector3((x + 0.5f) / Width, 1f - (imageY + 0.5f) / Height, 0f));

            var hits = new List<KeyValuePair<float, string>>();
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!renderer.bounds.IntersectRay(ray)) continue;
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                Mesh mesh = filter.sharedMesh;
                Vector3[] vertices = mesh.vertices;
                Matrix4x4 toWorld = renderer.localToWorldMatrix;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    int[] triangles = mesh.GetTriangles(s);
                    for (int t = 0; t < triangles.Length; t += 3)
                    {
                        Vector3 a = toWorld.MultiplyPoint3x4(vertices[triangles[t]]);
                        Vector3 b = toWorld.MultiplyPoint3x4(vertices[triangles[t + 1]]);
                        Vector3 c = toWorld.MultiplyPoint3x4(vertices[triangles[t + 2]]);
                        if (!Intersect(ray, a, b, c, out float distance)) continue;
                        Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
                        Material[] materials = renderer.sharedMaterials;
                        Material material = materials[Mathf.Min(s, materials.Length - 1)];
                        string smooth = material.HasProperty("_Glossiness") ? material.GetFloat("_Glossiness").ToString("0.00") : "-";
                        string metal = material.HasProperty("_Metallic") ? material.GetFloat("_Metallic").ToString("0.00") : "-";
                        hits.Add(new KeyValuePair<float, string>(distance, renderer.name + "/" + material.name + " d=" + distance.ToString("0.000") +
                            " facing=" + (Vector3.Dot(normal, ray.direction) < 0f ? "front" : "back") + " smooth=" + smooth + " metal=" + metal));
                    }
                }
            }
            foreach (var hit in hits.OrderBy(h => h.Key).Take(maxHits)) result.Append("  ").Append(hit.Value).Append('\n');
            return result.ToString();
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }

    static byte Luminance(Color32 pixel)
    {
        return (byte)((pixel.r * 54 + pixel.g * 183 + pixel.b * 19) >> 8);
    }

    static Camera MakeCamera(GameObject go, Color background, int msaa)
    {
        var camera = go.AddComponent<Camera>();
        camera.fieldOfView = 60f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 1000f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = background;
        camera.allowHDR = true;
        camera.allowMSAA = msaa > 1;
        return camera;
    }

    static bool Intersect(Ray ray, Vector3 a, Vector3 b, Vector3 c, out float distance)
    {
        distance = 0f;
        Vector3 e1 = b - a, e2 = c - a, p = Vector3.Cross(ray.direction, e2);
        float det = Vector3.Dot(e1, p);
        if (Mathf.Abs(det) < 1e-9f) return false;
        float inverse = 1f / det;
        Vector3 s = ray.origin - a;
        float u = Vector3.Dot(s, p) * inverse;
        if (u < 0f || u > 1f) return false;
        Vector3 q = Vector3.Cross(s, e1);
        float v = Vector3.Dot(ray.direction, q) * inverse;
        if (v < 0f || u + v > 1f) return false;
        distance = Vector3.Dot(e2, q) * inverse;
        return distance > 0.05f;
    }

    static void SaveMontage(Color32[][] frames, RectInt region, string path)
    {
        const int shown = 5, zoom = 4;
        int cropW = Mathf.Min(region.width, 180), cropH = Mathf.Min(region.height, 240);
        int startY = Height - region.yMin - cropH;
        var output = new Color32[(cropW * zoom + 4) * shown * (cropH * zoom)];
        int outputWidth = (cropW * zoom + 4) * shown, outputHeight = cropH * zoom;
        for (int n = 0; n < shown; n++)
            for (int y = 0; y < outputHeight; y++)
                for (int x = 0; x < cropW * zoom; x++)
                {
                    int sx = region.xMin + x / zoom, sy = startY + y / zoom;
                    output[y * outputWidth + n * (cropW * zoom + 4) + x] = frames[n * 2][sy * Width + sx];
                }
        var image = new Texture2D(outputWidth, outputHeight, TextureFormat.RGB24, false);
        image.SetPixels32(output);
        image.Apply();
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, image.EncodeToPNG());
        Object.DestroyImmediate(image);
    }
}
