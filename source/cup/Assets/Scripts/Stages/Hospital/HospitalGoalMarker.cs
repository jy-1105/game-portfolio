using UnityEngine;
using UnityEngine.UI;

// 光柱とリングで遠くからゴールを示し、到着時は粒子と閃光を一度だけ再生する。
public class HospitalGoalMarker : MonoBehaviour
{
    const string ShaderName = "Cup/HospitalGoalGlow";

    [Header("外観")]
    public Color glowColor = new Color(1f, .78f, .38f, 1f);
    public float pillarRadius = .55f;
    public float pillarHeight = 2.6f;
    public float ringRadius = .8f;
    public float ringWidth = .16f;
    public float pulseSpeed = 2.4f;

    [Header("照明")]
    public float lightRange = 5f;
    public float lightIntensity = 2.2f;

    [Header("ゴール到着時")]
    public float arrivalBoost = 3f;
    public float arrivalSeconds = 1.4f;
    public float ringExpand = 1.8f;
    [Range(0f, 1f)] public float flashAlpha = .5f;
    public float flashSeconds = .8f;
    public int burstCount = 90;

    Material pillarMat, ringMat, sparkMat;
    Texture2D sparkTexture;
    Mesh pillarMesh, ringMesh;
    Transform ring;
    Light glowLight;
    ParticleSystem idleSparks, burst;
    Image flash;
    float arrivedAt = -1f;

    public bool Arrived => arrivedAt >= 0f;

    /// <summary>ステージのローカル座標に目印を作る。シェーダーがなければ null。</summary>
    /// <param name="sizeScale">光柱とリングの太さに掛ける倍率。</param>
    /// <param name="pillarHeightOverride">光柱の高さ（m）。0以下なら既定値。</param>
    public static HospitalGoalMarker Create(Transform parent, Vector3 localPosition, float sizeScale = 1f, float pillarHeightOverride = 0f)
    {
        var go = new GameObject("GoalMarker");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localRotation = Quaternion.identity;
        var marker = go.AddComponent<HospitalGoalMarker>();
        float scale = Mathf.Max(.1f, sizeScale);
        marker.pillarRadius *= scale;
        marker.ringRadius *= scale;
        marker.ringWidth *= scale;
        marker.lightRange *= scale;
        if (pillarHeightOverride > 0f) marker.pillarHeight = pillarHeightOverride;
        if (marker.Build()) return marker;
        Destroy(go);
        return null;
    }

    bool Build()
    {
        Shader shader = Shader.Find(ShaderName);
        if (shader == null)
        {
            Debug.LogWarning("HospitalGoalMarker: shader " + ShaderName + " not found; goal cue disabled.", this);
            return false;
        }

        pillarMat = NewMaterial(shader, null, 1f);
        ringMat = NewMaterial(shader, null, 1f);
        sparkTexture = MakeSoftDot(64);
        sparkMat = NewMaterial(shader, sparkTexture, 1.6f);

        pillarMesh = BuildPillar();
        ringMesh = BuildRing();
        AddMesh("Pillar", pillarMesh, pillarMat);
        ring = AddMesh("Ring", ringMesh, ringMat).transform;
        ring.localPosition = new Vector3(0f, .02f, 0f);

        var lightGo = new GameObject("GoalLight");
        lightGo.transform.SetParent(transform, false);
        lightGo.transform.localPosition = new Vector3(0f, 1.2f, 0f);
        glowLight = lightGo.AddComponent<Light>();
        glowLight.type = LightType.Point;
        glowLight.color = glowColor;
        glowLight.range = lightRange;
        glowLight.intensity = lightIntensity;
        glowLight.shadows = LightShadows.None;

        idleSparks = BuildIdleSparks();
        burst = BuildBurst();
        idleSparks.Play();
        return true;
    }

    void Update()
    {
        if (pillarMat == null) return;
        float pulse = .5f + .5f * Mathf.Sin(Time.time * pulseSpeed);
        float boost = 1f, expand = 1f;
        if (Arrived)
        {
            float t = Mathf.Clamp01((Time.unscaledTime - arrivedAt) / Mathf.Max(.01f, arrivalSeconds));
            boost = Mathf.Lerp(arrivalBoost, 1.4f, t);
            expand = Mathf.Lerp(1f, ringExpand, 1f - (1f - t) * (1f - t));
            UpdateFlash();
        }

        pillarMat.SetFloat("_Intensity", Mathf.Lerp(1.3f, 1.8f, pulse) * boost);
        ringMat.SetFloat("_Intensity", Mathf.Lerp(.8f, 1.4f, pulse) * boost);
        ring.localScale = Vector3.one * (Mathf.Lerp(.96f, 1.04f, pulse) * expand);
        glowLight.intensity = lightIntensity * Mathf.Lerp(.85f, 1.1f, pulse) * Mathf.Min(boost, 2f);
    }

    public void PlayArrival()
    {
        if (Arrived || pillarMat == null) return;
        arrivedAt = Time.unscaledTime;
        burst.Play();
        CreateFlash();
    }

    void OnDestroy()
    {
        if (flash != null) Destroy(flash.canvas.gameObject);
        foreach (Object o in new Object[] { pillarMat, ringMat, sparkMat, sparkTexture, pillarMesh, ringMesh })
            if (o != null) Destroy(o);
    }

    void CreateFlash()
    {
        if (flashAlpha <= 0f || flashSeconds <= 0f) return;
        var canvasGo = new GameObject("GoalFlash", typeof(Canvas));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 900;

        var imageGo = new GameObject("Flash", typeof(RectTransform), typeof(Image));
        imageGo.transform.SetParent(canvasGo.transform, false);
        var rect = (RectTransform)imageGo.transform;
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        flash = imageGo.GetComponent<Image>();
        flash.raycastTarget = false;
        UpdateFlash();
    }

    void UpdateFlash()
    {
        if (flash == null) return;
        float t = (Time.unscaledTime - arrivedAt) / flashSeconds;
        if (t >= 1f) { Destroy(flash.canvas.gameObject); flash = null; return; }
        float a = t < .15f ? t / .15f : 1f - (t - .15f) / .85f;
        Color c = Color.Lerp(Color.white, glowColor, .35f);
        c.a = flashAlpha * a * a;
        flash.color = c;
    }

    ParticleSystem NewParticles(string name, bool loop, float duration)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = duration;
        main.loop = loop;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 300;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.rotation = new Vector3(-90f, 0f, 0f);  // 円錐の放出軸を上に向ける。

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = sparkMat;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return ps;
    }

    ParticleSystem BuildIdleSparks()
    {
        var ps = NewParticles("IdleSparks", true, 3f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(.25f, .55f);
        main.startSize = new ParticleSystem.MinMaxCurve(.04f, .09f);
        main.startColor = glowColor;

        var emission = ps.emission;
        emission.rateOverTime = 12f;

        var shape = ps.shape;
        shape.angle = 4f;
        shape.radius = pillarRadius * .9f;

        FadeInOut(ps);
        return ps;
    }

    ParticleSystem BuildBurst()
    {
        var ps = NewParticles("ArrivalBurst", false, 1f);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(.7f, 1.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 4.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(.05f, .13f);
        main.startColor = new ParticleSystem.MinMaxGradient(Color.white, glowColor);
        main.gravityModifier = .5f;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)burstCount), new ParticleSystem.Burst(.18f, (short)(burstCount / 2)) });

        var shape = ps.shape;
        shape.angle = 38f;
        shape.radius = .25f;
        ps.transform.localPosition = new Vector3(0f, .3f, 0f);

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, .3f));

        FadeInOut(ps);
        return ps;
    }

    static void FadeInOut(ParticleSystem ps)
    {
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .15f), new GradientAlphaKey(1f, .6f), new GradientAlphaKey(0f, 1f) });
        col.color = new ParticleSystem.MinMaxGradient(g);
    }

    Material NewMaterial(Shader shader, Texture texture, float intensity)
    {
        var m = new Material(shader) { name = "GoalGlow", renderQueue = 3000 };
        if (texture != null) m.mainTexture = texture;
        m.SetColor("_Color", Color.white);
        m.SetFloat("_Intensity", intensity);
        return m;
    }

    GameObject AddMesh(string name, Mesh mesh, Material material)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go;
    }

    Color Glow(float alpha) { Color c = glowColor; c.a = alpha; return c; }

    // 床付近を明るく、上端を透明にして光柱をぼかす。
    Mesh BuildPillar()
    {
        const int segments = 40;
        const int rows = 4;
        var verts = new Vector3[(segments + 1) * (rows + 1)];
        var colors = new Color[verts.Length];
        var uvs = new Vector2[verts.Length];
        var tris = new int[segments * rows * 6];
        for (int y = 0; y <= rows; y++)
        {
            float v = y / (float)rows;
            float alpha = .75f * Mathf.Pow(1f - v, 1.5f);
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                int k = y * (segments + 1) + i;
                verts[k] = new Vector3(Mathf.Cos(a) * pillarRadius, v * pillarHeight, Mathf.Sin(a) * pillarRadius);
                colors[k] = Glow(alpha);
                uvs[k] = new Vector2(i / (float)segments, v);
            }
        }
        int t = 0;
        for (int y = 0; y < rows; y++)
            for (int i = 0; i < segments; i++)
            {
                int a = y * (segments + 1) + i, b = a + segments + 1;
                tris[t++] = a; tris[t++] = b; tris[t++] = a + 1;
                tris[t++] = a + 1; tris[t++] = b; tris[t++] = b + 1;
            }
        return NewMesh("GoalPillar", verts, colors, uvs, tris);
    }

    // リングの内外で透明度を落とし、床になじませる。
    Mesh BuildRing()
    {
        const int segments = 64;
        float inner = ringRadius - ringWidth, mid = ringRadius - ringWidth * .5f;
        float[] radii = { 0f, inner, mid, ringRadius };
        float[] alphas = { .22f, .1f, 1f, 0f };
        int ringsCount = radii.Length;
        var verts = new Vector3[(segments + 1) * ringsCount];
        var colors = new Color[verts.Length];
        var uvs = new Vector2[verts.Length];
        for (int r = 0; r < ringsCount; r++)
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                int k = r * (segments + 1) + i;
                verts[k] = new Vector3(Mathf.Cos(a) * radii[r], 0f, Mathf.Sin(a) * radii[r]);
                colors[k] = Glow(alphas[r]);
                uvs[k] = new Vector2(i / (float)segments, r / (float)(ringsCount - 1));
            }
        var tris = new int[segments * (ringsCount - 1) * 6];
        int t = 0;
        for (int r = 0; r < ringsCount - 1; r++)
            for (int i = 0; i < segments; i++)
            {
                int a = r * (segments + 1) + i, b = a + segments + 1;
                tris[t++] = a; tris[t++] = b; tris[t++] = a + 1;
                tris[t++] = a + 1; tris[t++] = b; tris[t++] = b + 1;
            }
        return NewMesh("GoalRing", verts, colors, uvs, tris);
    }

    static Mesh NewMesh(string name, Vector3[] verts, Color[] colors, Vector2[] uvs, int[] tris)
    {
        var mesh = new Mesh { name = name };
        mesh.vertices = verts;
        mesh.colors = colors;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        return mesh;
    }

    static Texture2D MakeSoftDot(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "GoalSpark", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size * size];
        float half = (size - 1) * .5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Clamp01(new Vector2(x - half, y - half).magnitude / half);
                float a = Mathf.Pow(1f - d, 2.2f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        return tex;
    }
}
