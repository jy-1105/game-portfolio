using UnityEngine;

/// <summary>
/// 寿司カウンターを照らすスポットライトを設定し、薄い粒子で光の筋を見せる。
/// </summary>
public class StageLighting : MonoBehaviour
{
    [Header("照明設定")]
    public float intensity = 2.0f;
    public Color lightColor = new Color(1.0f, 0.95f, 0.8f);
    public float range = 20.0f;
    public float spotAngle = 100.0f;

    void Start()
    {
        Light light = GetComponent<Light>();

        if (light == null)
        {
            light = gameObject.AddComponent<Light>();
        }

        SetupLight(light);
    }

    void SetupLight(Light light)
    {
        light.type = LightType.Spot;
        light.intensity = intensity;
        light.color = lightColor;
        light.range = range;
        light.spotAngle = spotAngle;
        light.shadows = LightShadows.Soft;

        CreateFogEffect(light.gameObject, range);
    }

    void CreateFogEffect(GameObject parent, float range)
    {
        Transform existingFog = parent.transform.Find("LightFog");
        GameObject fogObj;
        ParticleSystem ps;

        if (existingFog != null)
        {
            fogObj = existingFog.gameObject;
            ps = fogObj.GetComponent<ParticleSystem>();
            if (ps == null) ps = fogObj.AddComponent<ParticleSystem>();
        }
        else
        {
            fogObj = new GameObject("LightFog");
            fogObj.transform.SetParent(parent.transform, false);
            fogObj.transform.localPosition = Vector3.zero;
            fogObj.transform.localRotation = Quaternion.identity;
            ps = fogObj.AddComponent<ParticleSystem>();
        }

        ParticleSystemRenderer psr = ps.GetComponent<ParticleSystemRenderer>();

        var main = ps.main;
        main.startLifetime = 10.0f;
        main.startSpeed = 0.5f;
        main.startSize = 0.4f;
        main.startColor = new Color(1f, 0.95f, 0.8f, 0.04f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 1000;
        main.prewarm = true; // シーンの開始直後から光の筋を見せる。

        var emission = ps.emission;
        emission.rateOverTime = 50;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 25.0f;
        shape.radius = 0.1f;
        shape.length = range;            
        shape.position = Vector3.zero;
        shape.rotation = Vector3.zero;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        AnimationCurve curve = new AnimationCurve();
        curve.AddKey(0.0f, 0.4f);
        curve.AddKey(1.0f, 0.6f);
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1.0f, curve);

        // 粒子の出現と消滅が目立たないよう、寿命の両端で透明にする。
        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new GradientColorKey[] { new GradientColorKey(Color.white, 0.0f), new GradientColorKey(Color.white, 1.0f) },
            new GradientAlphaKey[] { new GradientAlphaKey(0.0f, 0.0f), new GradientAlphaKey(1.0f, 0.1f), new GradientAlphaKey(1.0f, 0.9f), new GradientAlphaKey(0.0f, 1.0f) }
        );
        colorOverLifetime.color = grad;

        var rotationOverLifetime = ps.rotationOverLifetime;
        rotationOverLifetime.enabled = true;
        rotationOverLifetime.z = new ParticleSystem.MinMaxCurve(1.0f * Mathf.Deg2Rad);

        psr.material = new Material(Shader.Find("Sprites/Default"));
        psr.renderMode = ParticleSystemRenderMode.Billboard;
    }
}
