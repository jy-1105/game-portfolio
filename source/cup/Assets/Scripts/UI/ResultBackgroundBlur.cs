using UnityEngine;
using UnityEngine.UI;

// 結果画面を開く際に背景を一度だけ撮影し、ぼかした静止画を表示する。
[RequireComponent(typeof(RawImage))]
public class ResultBackgroundBlur : MonoBehaviour
{
    [Tooltip("背景を撮影するカメラ。未設定ならメインカメラを使う。")]
    public Camera sourceCamera;
    [Tooltip("カメラ映像の代わりに、初回表示時にぼかす静止画。")]
    public Texture stillSource;
    [Tooltip("背景をぼかすシェーダー（Hidden/CupGame/ResultBackgroundBlur）。")]
    public Shader blurShader;
    [Tooltip("ぼかし用の画像を縮小する比率。画面の縦横をこの値で割る。")]
    [Range(1, 8)] public int downsample = 4;
    [Tooltip("水平・垂直方向のぼかし処理を繰り返す回数。")]
    [Range(1, 6)] public int iterations = 3;
    [Tooltip("ぼかしの広がりに掛ける倍率。")]
    [Range(0.5f, 3f)] public float spread = 1.5f;

    static readonly int DirectionId = Shader.PropertyToID("_Direction");
    static readonly int SpreadId = Shader.PropertyToID("_Spread");

    RawImage image;
    RenderTexture result;
    Material material;

    void Awake()
    {
        image = GetComponent<RawImage>();
        if (result == null) image.enabled = false;
    }

    void Start()
    {
        if (stillSource != null) CaptureStill(stillSource);
    }

    public bool Capture()
    {
        if (image == null) image = GetComponent<RawImage>();
        Camera cam = sourceCamera != null ? sourceCamera : Camera.main;
        if (cam == null || !ShaderReady())
        {
            Debug.LogWarning("ResultBackgroundBlur: no camera or blur shader; showing the result UI without blur.", this);
            image.enabled = false;
            return false;
        }

        int width = Mathf.Max(16, Screen.width / Mathf.Max(1, downsample));
        int height = Mathf.Max(16, Screen.height / Mathf.Max(1, downsample));

        // 先に2倍の大きさで描いてから縮小し、輪郭のぎざぎざを抑える。
        RenderTexture frame = RenderTexture.GetTemporary(width * 2, height * 2, 24);
        RenderTexture previousTarget = cam.targetTexture;
        cam.targetTexture = frame;
        cam.Render();
        cam.targetTexture = previousTarget;

        ApplyBlur(frame, width, height);
        RenderTexture.ReleaseTemporary(frame);
        return true;
    }

    // 既存の画像を使う場合は、元の画像に重なるよう縦横比を保つ。
    public bool CaptureStill(Texture source)
    {
        if (image == null) image = GetComponent<RawImage>();
        if (source == null || !ShaderReady())
        {
            Debug.LogWarning("ResultBackgroundBlur: no source image or blur shader; showing the UI without blur.", this);
            image.enabled = false;
            return false;
        }

        int height = Mathf.Max(16, Screen.height / Mathf.Max(1, downsample));
        int width = Mathf.Max(16, Mathf.RoundToInt(height * (float)source.width / source.height));

        RenderTexture half = RenderTexture.GetTemporary(width * 2, height * 2, 0);
        half.filterMode = FilterMode.Bilinear;
        half.wrapMode = TextureWrapMode.Clamp;
        Graphics.Blit(source, half);
        ApplyBlur(half, width, height);
        RenderTexture.ReleaseTemporary(half);
        SmoothResult();
        return true;
    }

    // 拡大した静止画に見える格子を、一度だけ追加でぼかす。
    void SmoothResult()
    {
        var large = new RenderTexture(result.width * 2, result.height * 2, 0)
        {
            name = "ResultBackgroundBlur",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        RenderTexture temp = RenderTexture.GetTemporary(large.width, large.height, 0);
        temp.filterMode = FilterMode.Bilinear;
        temp.wrapMode = TextureWrapMode.Clamp;

        Graphics.Blit(result, large);
        material.SetVector(DirectionId, new Vector4(1f, 0f));
        Graphics.Blit(large, temp, material);
        material.SetVector(DirectionId, new Vector4(0f, 1f));
        Graphics.Blit(temp, large, material);
        RenderTexture.ReleaseTemporary(temp);

        ReleaseResult();
        result = large;
        image.texture = result;
    }

    bool ShaderReady()
    {
        if (blurShader == null) blurShader = Shader.Find("Hidden/CupGame/ResultBackgroundBlur");
        if (blurShader == null || !blurShader.isSupported) return false;
        if (material == null) material = new Material(blurShader) { hideFlags = HideFlags.HideAndDontSave };
        return true;
    }

    void ApplyBlur(Texture source, int width, int height)
    {
        ReleaseResult();
        result = new RenderTexture(width, height, 0) { name = "ResultBackgroundBlur", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        RenderTexture temp = RenderTexture.GetTemporary(width, height, 0);
        temp.filterMode = FilterMode.Bilinear;
        temp.wrapMode = TextureWrapMode.Clamp;

        Graphics.Blit(source, result);

        material.SetFloat(SpreadId, spread);
        for (int i = 0; i < iterations; i++)
        {
            material.SetVector(DirectionId, new Vector4(1f, 0f));
            Graphics.Blit(result, temp, material);
            material.SetVector(DirectionId, new Vector4(0f, 1f));
            Graphics.Blit(temp, result, material);
        }
        RenderTexture.ReleaseTemporary(temp);

        image.texture = result;
        image.uvRect = new Rect(0f, 0f, 1f, 1f);
        image.enabled = true;
    }

    void ReleaseResult()
    {
        if (result == null) return;
        if (image != null && image.texture == result) image.texture = null;
        result.Release();
        Destroy(result);
        result = null;
    }

    void OnDestroy()
    {
        ReleaseResult();
        if (material != null) Destroy(material);
    }
}
