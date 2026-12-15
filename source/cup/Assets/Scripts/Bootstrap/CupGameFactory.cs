using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

// プレイヤー、カップ、HUD、判定系を組み立てる。シーン生成ツールと実行時の試作用シーンで共用する。
public static class CupGameFactory
{
    [System.Serializable]
    public struct CupRigSettings
    {
        public GameObject cupPrefab;
        public Vector3 cupHolderLocalPosition;
        public Vector3 cupLocalRotationEuler;
        public bool showHand;
        public float waterFillWidthRatio;
        public float waterRestHeightRatio;
        public bool useLiquidShader;
    }

    public struct CupVisuals
    {
        public Transform holder;
        public Transform cup;
        public Transform waterSurface;
        public Quaternion cupBaseRotation;
        public Quaternion waterSurfaceBaseRotation;
        public CupLiquidDriver liquid; // シェーダーを使わず円盤で水面を描く場合は未設定。
        public Transform rimAnchor;
        public float rimRadiusWorld; // カップの口をワールド座標で測った半径。
    }

    public struct SystemRefs
    {
        public GameObject manager;
        public WaterSystem water;
        public GameStateManager state;
        public UIManager uiManager;
        public CupCorrectionJudge judge;
    }

    static readonly Color WaterColor = new Color(0.3f, 0.55f, 0.95f);
    static readonly Color GaugeFillColor = new Color(0.35f, 0.65f, 1f);

    public static GameObject BuildPlayer(Vector3 spawnPosition, float forwardSpeed)
    {
        GameObject player = new GameObject("Player");
        player.transform.position = spawnPosition;
        player.transform.rotation = Quaternion.identity;

        CharacterController controller = player.AddComponent<CharacterController>();
        controller.height = 1.8f;
        controller.radius = 0.35f;
        controller.center = new Vector3(0f, 0.9f, 0f);
        // 平坦な床で段差を大きく見積もると、住宅ステージの戸口で上枠に当たる。
        controller.stepOffset = 0.05f;

        AutoRunner90TurnController runner = player.AddComponent<AutoRunner90TurnController>();
        runner.forwardSpeed = forwardSpeed;

        player.AddComponent<CollisionHandler>();

        return player;
    }

    public static Camera BuildCamera(Transform playerTransform)
    {
        Camera cam = Camera.main;
        if (cam == null)
        {
            GameObject camGO = new GameObject("Main Camera");
            camGO.tag = "MainCamera";
            cam = camGO.AddComponent<Camera>();
            camGO.AddComponent<AudioListener>();
        }

        cam.transform.SetParent(playerTransform, false);
        cam.transform.localPosition = new Vector3(0f, 1.6f, 0f);
        cam.transform.localRotation = Quaternion.identity;
        cam.fieldOfView = 60f;
        cam.nearClipPlane = 0.05f;

        return cam;
    }

    public static CupVisuals BuildCup(Transform cameraTransform, CupRigSettings s)
    {
        GameObject holder = new GameObject("CupHolder");
        holder.transform.SetParent(cameraTransform, false);
        holder.transform.localPosition = s.cupHolderLocalPosition;
        holder.transform.localRotation = Quaternion.identity;

        GameObject cupGO;
        if (s.cupPrefab != null)
        {
            cupGO = InstantiateAsset(s.cupPrefab, holder.transform);
            cupGO.name = "Cup";
            cupGO.transform.localPosition = Vector3.zero;
            cupGO.transform.localRotation = Quaternion.Euler(s.cupLocalRotationEuler);
            cupGO.transform.localScale = Vector3.one;
        }
        else
        {
            cupGO = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cupGO.name = "Cup";
            cupGO.transform.SetParent(holder.transform, false);
            cupGO.transform.localPosition = Vector3.zero;
            cupGO.transform.localScale = new Vector3(0.18f, 0.22f, 0.18f);
            cupGO.GetComponent<Renderer>().material = CreateColoredMaterial(new Color(0.85f, 0.92f, 0.97f));
        }
        StripColliders(cupGO);

        Shader liquidShader = s.useLiquidShader ? Shader.Find("Liquid/Liquid") : null;
        MeshFilter cupMeshFilter = liquidShader != null ? cupGO.GetComponentInChildren<MeshFilter>() : null;

        Transform waterSurfaceTransform = null;
        Quaternion waterSurfaceBaseRotation = Quaternion.identity;
        CupLiquidDriver liquid = null;

        if (cupMeshFilter != null && cupMeshFilter.sharedMesh != null)
        {
            // カップのメッシュを少し縮めて水の形に使い、ガラス面との重なりを防ぐ。
            GameObject liquidGO = new GameObject("LiquidVolume");
            liquidGO.transform.SetParent(cupMeshFilter.transform, false);
            liquidGO.transform.localPosition = Vector3.zero;
            liquidGO.transform.localRotation = Quaternion.identity;
            liquidGO.transform.localScale = Vector3.one * 0.94f;

            liquidGO.AddComponent<MeshFilter>().sharedMesh = cupMeshFilter.sharedMesh;

            Material liquidMat = CreateLiquidMaterial(liquidShader);

            liquidGO.AddComponent<MeshRenderer>().material = liquidMat;

            liquid = liquidGO.AddComponent<CupLiquidDriver>();
            liquid.planePosition = new Vector3(0f, 0.5f, 0f);
        }
        else
        {
            // シェーダーまたはメッシュがないときは、カップの幅に合わせた円盤を水面にする。
            Bounds cupBounds = GetWorldBounds(cupGO);
            float waterDiameter = Mathf.Min(cupBounds.size.x, cupBounds.size.z) * s.waterFillWidthRatio;
            float waterTopY = cupBounds.min.y + cupBounds.size.y * s.waterRestHeightRatio;

            GameObject surfaceGO = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            surfaceGO.name = "WaterSurface";
            surfaceGO.transform.SetParent(holder.transform, false);
            StripColliders(surfaceGO);
            surfaceGO.GetComponent<Renderer>().material = CreateColoredMaterial(WaterColor);

            // 標準の円柱は高さが2なので、厚みの半分をYスケールに指定する。
            const float waterThickness = 0.012f;
            surfaceGO.transform.localScale = new Vector3(waterDiameter, waterThickness * 0.5f, waterDiameter);
            surfaceGO.transform.position = new Vector3(cupBounds.center.x, waterTopY, cupBounds.center.z);

            waterSurfaceTransform = surfaceGO.transform;
            waterSurfaceBaseRotation = surfaceGO.transform.localRotation;
        }

        // モデルごとのスケールの違いを避けるため、静止時のワールド境界から注ぎ口を求める。
        Bounds rimBounds = GetWorldBounds(cupGO);
        GameObject rimGO = new GameObject("CupRimAnchor");
        rimGO.transform.SetParent(cupGO.transform, true);
        rimGO.transform.position = new Vector3(rimBounds.center.x, rimBounds.max.y, rimBounds.center.z);
        float rimRadiusWorld = Mathf.Min(rimBounds.size.x, rimBounds.size.z) * 0.5f * 0.9f;

        if (s.showHand) BuildHand(holder.transform, rimBounds);

        return new CupVisuals
        {
            holder = holder.transform,
            cup = cupGO.transform,
            waterSurface = waterSurfaceTransform,
            cupBaseRotation = cupGO.transform.localRotation,
            waterSurfaceBaseRotation = waterSurfaceBaseRotation,
            liquid = liquid,
            rimAnchor = rimGO.transform,
            rimRadiusWorld = rimRadiusWorld
        };
    }

    static Material CreateLiquidMaterial(Shader liquidShader)
    {
        Material liquidMat = new Material(liquidShader);
        if (liquidMat.HasProperty("_LiquidColor")) liquidMat.SetColor("_LiquidColor", WaterColor);
        if (liquidMat.HasProperty("_TopColor")) liquidMat.SetColor("_TopColor", WaterColor);

        // 反射プローブが未設定のシーンでも屈折を描けるよう、背景の描画結果を参照する。
        liquidMat.EnableKeyword("USE_GRABPASS");
        liquidMat.SetFloat("_UseGrabpass", 1f);
        liquidMat.SetShaderPassEnabled("Always", true);

        // 走行中に気泡が重なると減算で水が黒くなるため、気泡を無効にする。
        liquidMat.SetFloat("_BubbleCount", 0f);

        // 浅い視野角でも屈折の計算が破綻しない値を使う。
        liquidMat.SetFloat("_Refraction", 1.3f);
        liquidMat.SetFloat("_ProbeLod", 0.04f);
        liquidMat.SetFloat("_FresnelPower", 1.1f);
        liquidMat.SetFloat("_FoamAmount", 0.25f);
        liquidMat.SetFloat("_MeniscusHeight", 0.01f);

#if UNITY_EDITOR
        liquidMat.SetTexture("_WavesTex",
            UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Liquid Shader/Textures/clampedClouds.png"));
        liquidMat.SetTexture("_PerlinNoise",
            UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Liquid Shader/Textures/noiseTexture.png"));
        liquidMat.SetTexture("_BubbleTex",
            UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Liquid Shader/Textures/bubble.png"));
        liquidMat.SetTexture("_NormalMap",
            UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Liquid Shader/Example/Textures/normalMap.png"));
#endif
        return liquidMat;
    }

    // 腕はカップと別の子にして、カップが傾いても腕の角度を保つ。
    static void BuildHand(Transform holder, Bounds cupWorldBounds)
    {
        float r = Mathf.Max(0.03f, Mathf.Min(cupWorldBounds.size.x, cupWorldBounds.size.z) * 0.5f);
        float h = Mathf.Max(0.06f, cupWorldBounds.size.y);

        GameObject armGO = new GameObject("Arm");
        armGO.transform.SetParent(holder, false);
        armGO.transform.localPosition = holder.InverseTransformPoint(cupWorldBounds.center);

        Material skin = CreateColoredMaterial(new Color(0.87f, 0.67f, 0.53f));

        GameObject forearm = GameObject.CreatePrimitive(PrimitiveType.Cube);
        forearm.name = "Forearm";
        forearm.transform.SetParent(armGO.transform, false);
        forearm.transform.localPosition = new Vector3(r + 0.05f, -h * 0.55f, -0.10f);
        forearm.transform.localRotation = Quaternion.LookRotation(new Vector3(0.55f, -0.9f, -0.9f));
        forearm.transform.localScale = new Vector3(0.06f, 0.06f, 0.30f);
        forearm.GetComponent<Renderer>().material = skin;

        StripColliders(armGO);
    }

    // HUD の文字とコップの線は白のまま、明るい背景で埋もれないよう濃紺の縁取りを付ける。
    static readonly Color HudInkColor = Color.white;
    static readonly Color HudEdgeColor = new Color(0.051f, 0.231f, 0.4f, 0.85f);

    public static HudController BuildHud(Sprite cupFillSprite = null, Sprite cupOutlineSprite = null)
    {
        EnsureEventSystem();

        GameObject canvasGO = new GameObject("HUD");
        Canvas canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        CanvasScaler scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        canvasGO.AddComponent<GraphicRaycaster>();

        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        Transform canvasTransform = canvasGO.transform;

        // 明るい壁の前でも読めるよう、白い文字に濃紺の縁取りを付ける。
        Text waterLabel = CreateText("WaterLabel", canvasTransform, font, "WATER", 36, TextAnchor.MiddleLeft,
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(195f, 52f), new Vector2(30f, -30f), HudInkColor);
        Outline waterLabelOutline = waterLabel.gameObject.AddComponent<Outline>();
        waterLabelOutline.effectColor = HudEdgeColor;
        waterLabelOutline.effectDistance = new Vector2(2f, -2f);

        Image fillImage = BuildWaterGauge(canvasTransform, cupFillSprite, cupOutlineSprite);

        Text gameOverText = CreateText("GameOverText", canvasTransform, font, "GAME OVER", 64, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(900f, 240f), Vector2.zero, new Color(1f, 0.3f, 0.25f));
        gameOverText.gameObject.SetActive(false);

        Text clearText = CreateText("ClearText", canvasTransform, font, "CLEAR!", 64, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(900f, 240f), Vector2.zero, new Color(0.35f, 1f, 0.45f));
        clearText.gameObject.SetActive(false);

        Text correctionResultText = CreateText("CorrectionResultText", canvasTransform, font,
            "", 52, TextAnchor.MiddleCenter,
            new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(280f, 60f), new Vector2(-240f, 155f),
            new Color(0.25f, 1f, 0.4f));
        correctionResultText.gameObject.SetActive(false);

        Text spillNoticeText = CreateText("SpillNoticeText", canvasTransform, font,
            "", 40, TextAnchor.MiddleCenter,
            new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(280f, 50f), new Vector2(-240f, 215f),
            new Color(1f, 0.55f, 0.2f));
        spillNoticeText.gameObject.SetActive(false);

        Text refillPromptText = CreateText("RefillPromptText", canvasTransform, font,
            "", 36, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(800f, 110f), new Vector2(0f, 140f),
            new Color(0.55f, 0.85f, 1f));
        refillPromptText.gameObject.SetActive(false);

        Text debugText = CreateText("DebugText", canvasTransform, font,
            "", 20, TextAnchor.UpperLeft,
            new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(560f, 220f), new Vector2(20f, 20f), Color.black);

        debugText.gameObject.SetActive(false);

        HudController hud = canvasGO.AddComponent<HudController>();
        canvasGO.AddComponent<StartCountdown>();
        hud.waterFill = fillImage;
        hud.gameOverText = gameOverText;
        hud.clearText = clearText;
        hud.correctionResultText = correctionResultText;
        hud.spillNoticeText = spillNoticeText;
        hud.refillPromptText = refillPromptText;
        hud.debugText = debugText;
        return hud;
    }

    static Image BuildWaterGauge(Transform canvasTransform, Sprite cupFillSprite, Sprite cupOutlineSprite)
    {
        Vector2 gaugeAnchor = new Vector2(0f, 1f);
        Image fillImage;
        if (cupFillSprite != null && cupOutlineSprite != null)
        {
            // 輪郭画像の内側に水量画像が収まるよう、素材の画素位置をアンカーに換算する。
            GameObject gaugeGO = new GameObject("WaterGauge");
            gaugeGO.transform.SetParent(canvasTransform, false);
            RectTransform gaugeRect = gaugeGO.AddComponent<RectTransform>();
            gaugeRect.anchorMin = gaugeRect.anchorMax = gaugeRect.pivot = gaugeAnchor;
            gaugeRect.sizeDelta = new Vector2(125f, 156f);  // 2026-12-14 に 1.3 倍
            gaugeRect.anchoredPosition = new Vector2(35f, -95f);

            GameObject waterFillGO = CreateUIImage("WaterFillCup", gaugeRect, Color.white,
                new Vector2(64f / 576f, 68f / 720f), new Vector2(512f / 576f, 652f / 720f),
                new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            fillImage = waterFillGO.GetComponent<Image>();
            fillImage.sprite = cupFillSprite;

            // 白いコップの線に濃紺の縁取りを付け、明るい背景でも形が分かるようにする。
            GameObject glassGO = CreateUIImage("CupGlassOutline", gaugeRect, HudInkColor,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            glassGO.GetComponent<Image>().sprite = cupOutlineSprite;
            Outline glassEdge = glassGO.AddComponent<Outline>();
            glassEdge.effectColor = HudEdgeColor;
            glassEdge.effectDistance = new Vector2(1.5f, -1.5f);
        }
        else
        {
            Vector2 gaugeSize = new Vector2(86f, 110f);
            Vector2 gaugePos = new Vector2(34f, -80f);
            Sprite cupSprite = CupSilhouetteSprite();

            GameObject waterFillGO = CreateUIImage("WaterFillCup", canvasTransform, GaugeFillColor,
                gaugeAnchor, gaugeAnchor, gaugeAnchor, gaugeSize, gaugePos);
            fillImage = waterFillGO.GetComponent<Image>();
            fillImage.sprite = cupSprite;

            GameObject glassGO = CreateUIImage("CupGlassOutline", canvasTransform, new Color(1f, 1f, 1f, 0.32f),
                gaugeAnchor, gaugeAnchor, gaugeAnchor, gaugeSize, gaugePos);
            glassGO.GetComponent<Image>().sprite = cupSprite;
        }
        fillImage.type = Image.Type.Filled;
        fillImage.fillMethod = Image.FillMethod.Vertical;
        fillImage.fillOrigin = (int)Image.OriginVertical.Bottom;
        fillImage.fillAmount = 1f;
        return fillImage;
    }

    public static void EnsureEventSystem()
    {
        if (Object.FindObjectOfType<EventSystem>() != null) return;

        GameObject es = new GameObject("EventSystem");
        es.AddComponent<EventSystem>();
        var module = es.AddComponent<StandaloneInputModule>();
        // ジョイスティックとしても認識されるキーボードでは、メニュー専用の軸で二重入力を避ける。
        if (MenuAxesExist())
        {
            module.horizontalAxis = MenuHorizontalAxis;
            module.verticalAxis = MenuVerticalAxis;
        }
    }

    public const string MenuHorizontalAxis = "MenuHorizontal", MenuVerticalAxis = "MenuVertical";

    public static bool MenuAxesExist()
    {
        try
        {
            Input.GetAxisRaw(MenuHorizontalAxis);
            Input.GetAxisRaw(MenuVerticalAxis);
            return true;
        }
        catch (System.ArgumentException)
        {
            return false;
        }
    }

    public static SystemRefs BuildSystems(GameObject player, CupVisuals cup, HudController hud,
        bool useRealDevice, GameBalance balance)
    {
        GameObject managerGO = new GameObject("GameManager");
        WaterSystem water = managerGO.AddComponent<WaterSystem>();
        UIManager uiManager = managerGO.AddComponent<UIManager>();
        GameStateManager state = managerGO.AddComponent<GameStateManager>();

        Transform systems = new GameObject("Systems").transform;
        GameObject inputGO = ChildObject(systems, "ImuInput");
        GameObject challengeGO = ChildObject(systems, "CupChallenge");
        GameObject feedbackGO = ChildObject(systems, "Feedback");
        GameObject debugGO = ChildObject(systems, "Debug");

        AutoRunner90TurnController runner = player.GetComponent<AutoRunner90TurnController>();
        CollisionHandler collision = player.GetComponent<CollisionHandler>();

        water.waterFillImage = hud.waterFill;
        water.gameStateManager = state;
        water.balance = balance;

        state.runner = runner;
        state.uiManager = uiManager;
        state.gameOverPanel = hud.gameOverText != null ? hud.gameOverText.gameObject : null;
        state.gameOverText = hud.gameOverText;
        state.clearPanel = hud.clearText != null ? hud.clearText.gameObject : null;
        state.clearText = hud.clearText;

        runner.waterSystem = water;
        collision.waterSystem = water;
        collision.gameStateManager = state;

        AtomUdpBridge atomBridge = inputGO.AddComponent<AtomUdpBridge>();
        MockImuInputProvider mock = inputGO.AddComponent<MockImuInputProvider>();
        ImuCalibration calibration = inputGO.AddComponent<ImuCalibration>();
        ImuInputSelector selector = inputGO.AddComponent<ImuInputSelector>();

        CupDisturbanceSystem disturbance = challengeGO.AddComponent<CupDisturbanceSystem>();
        disturbance.gameStateManager = state;

        CupCorrectionJudge judge = challengeGO.AddComponent<CupCorrectionJudge>();
        judge.disturbance = disturbance;
        judge.calibration = calibration;
        judge.waterSystem = water;
        judge.gameStateManager = state;
        judge.balance = balance;

        GameObject holderGO = cup.holder.gameObject;
        CupController cupController = holderGO.AddComponent<CupController>();
        cupController.cup = cup.cup;
        cupController.waterSurface = cup.waterSurface;
        cupController.cupBaseRotation = cup.cupBaseRotation;
        cupController.waterSurfaceBaseRotation = cup.waterSurfaceBaseRotation;
        cupController.judge = judge;
        cupController.gameStateManager = state;
        cupController.waterSystem = water;

        // カップ内の見た目は一定に保ち、ゲーム上の残量はHUDで示す。
        CupWaterVisualController waterVisual = holderGO.AddComponent<CupWaterVisualController>();
        waterVisual.liquid = cup.liquid;
        waterVisual.balance = balance;

        CupFootstepBob footstepBob = holderGO.AddComponent<CupFootstepBob>();
        footstepBob.cupHolder = cup.holder;
        footstepBob.runner = runner;
        footstepBob.gameStateManager = state;

        CupPreviewController preview = holderGO.AddComponent<CupPreviewController>();
        preview.gameStateManager = state;
        preview.calibration = calibration;
        preview.cup = cup.cup;
        preview.waterSurface = cup.waterSurface;
        preview.cupBaseRotation = cup.cupBaseRotation;
        preview.waterSurfaceBaseRotation = cup.waterSurfaceBaseRotation;

        SpillEffectController spill = feedbackGO.AddComponent<SpillEffectController>();
        spill.judge = judge;
        spill.disturbance = disturbance;
        spill.gameStateManager = state;
        spill.uiManager = uiManager;
        spill.waterSystem = water;
        spill.spillNoticeText = hud.spillNoticeText;
        spill.rimAnchor = cup.rimAnchor;
        spill.cup = cup.cup;
        spill.rimRadius = cup.rimRadiusWorld;

        HapticFeedbackController haptic = feedbackGO.AddComponent<HapticFeedbackController>();
        haptic.disturbance = disturbance;
        haptic.judge = judge;
        haptic.waterSystem = water;
        haptic.cupController = cupController;

        selector.useRealDevice = useRealDevice;
        selector.atomBridge = atomBridge;
        selector.mockProvider = mock;
        selector.calibration = calibration;
        selector.haptic = haptic;

        hud.judge = judge;
        hud.uiManager = uiManager;

        ImuDebugDisplay debugDisplay = debugGO.AddComponent<ImuDebugDisplay>();
        debugDisplay.calibration = calibration;
        debugDisplay.disturbance = disturbance;
        debugDisplay.judge = judge;
        debugDisplay.debugText = hud.debugText;

        // 実行時は参照の代入前に OnEnable が呼ばれるため、代入後に購読し直す。
        selector.Apply();
        cupController.Rebind();
        spill.Rebind();
        haptic.Rebind();
        hud.Rebind();

        return new SystemRefs
        {
            manager = managerGO,
            water = water,
            state = state,
            uiManager = uiManager,
            judge = judge
        };
    }

    public static ReflectionProbe BuildReflectionProbe(Vector3 position)
    {
        GameObject probeGO = new GameObject("RuntimeReflectionProbe");
        probeGO.transform.position = position + Vector3.up * 1.6f;

        ReflectionProbe probe = probeGO.AddComponent<ReflectionProbe>();
        probe.mode = UnityEngine.Rendering.ReflectionProbeMode.Realtime;
        probe.timeSlicingMode = UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.IndividualFaces;
        probe.size = new Vector3(400f, 60f, 400f);
        probe.resolution = 128;

        if (Application.isPlaying)
        {
            QualitySettings.realtimeReflectionProbes = true;
            probe.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.ViaScripting;
            probe.RenderProbe();
        }
        else
        {
            probe.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.OnAwake;
        }
        return probe;
    }

    static GameObject ChildObject(Transform parent, string name)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go;
    }

    // 編集時は生成したオブジェクトと元のプレハブのリンクを保つ。
    static GameObject InstantiateAsset(GameObject prefab, Transform parent)
    {
#if UNITY_EDITOR
        if (!Application.isPlaying)
            return (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab, parent);
#endif
        return Object.Instantiate(prefab, parent);
    }

    public static GameObject CreateBox(string name, Vector3 position, Vector3 scale, Color color, Transform parent)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.position = position;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().material = CreateColoredMaterial(color);
        return go;
    }

    public static void StripColliders(GameObject go)
    {
        foreach (Collider collider in go.GetComponentsInChildren<Collider>())
        {
            if (Application.isPlaying) Object.Destroy(collider);
            else Object.DestroyImmediate(collider);
        }
    }

    public static Material CreateColoredMaterial(Color color)
    {
        // 使用中の描画パイプラインに対応するシェーダーを選ぶ。
        bool srpActive = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null;

        Shader shader = srpActive
            ? Shader.Find("Universal Render Pipeline/Lit")
            : Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Legacy Shaders/Diffuse");

        Material mat = new Material(shader);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.color = color;
        return mat;
    }

    public static Text CreateText(string name, Transform parent, Font font, string content, int fontSize, TextAnchor alignment,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 sizeDelta, Vector2 anchoredPosition, Color color)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);

        RectTransform rect = go.AddComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.sizeDelta = sizeDelta;
        rect.anchoredPosition = anchoredPosition;

        Text text = go.AddComponent<Text>();
        text.font = font;
        text.fontSize = fontSize;
        text.alignment = alignment;
        text.text = content;
        text.color = color;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;

        return text;
    }

    public static Button CreateButton(string name, Transform parent, Font font, string label,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 sizeDelta, Vector2 anchoredPosition)
    {
        GameObject go = CreateUIImage(name, parent, new Color(0.25f, 0.45f, 0.75f, 0.9f),
            anchorMin, anchorMax, pivot, sizeDelta, anchoredPosition);

        Button button = go.AddComponent<Button>();

        CreateText(name + "_Label", go.transform, font, label, 28, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            sizeDelta, Vector2.zero, Color.white);

        return button;
    }

    public static GameObject CreateUIImage(string name, Transform parent, Color color,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 sizeDelta, Vector2 anchoredPosition)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);

        RectTransform rect = go.AddComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.sizeDelta = sizeDelta;
        rect.anchoredPosition = anchoredPosition;

        Image img = go.AddComponent<Image>();
        img.color = color;
        img.sprite = WhiteSprite();

        return go;
    }

    static Sprite whiteSprite;
    public static Sprite WhiteSprite()
    {
        if (whiteSprite == null)
        {
            Texture2D tex = new Texture2D(4, 4);
            Color[] pixels = new Color[16];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = Color.white;
            tex.SetPixels(pixels);
            tex.Apply();
            whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f));
            whiteSprite.name = tex.name = "WhiteSprite"; // シーン生成ツールがこの名前で参照する。
        }
        return whiteSprite;
    }

    static Sprite cupSilhouetteSprite;
    public static Sprite CupSilhouetteSprite()
    {
        if (cupSilhouetteSprite == null)
        {
            const int size = 64;
            Texture2D tex = new Texture2D(size, size);
            Color clear = new Color(1f, 1f, 1f, 0f);

            float topHalfWidth = size * 0.40f;
            float bottomHalfWidth = size * 0.27f;
            float centerX = size * 0.5f;

            for (int y = 0; y < size; y++)
            {
                float t = y / (float)(size - 1);
                float halfWidth = Mathf.Lerp(bottomHalfWidth, topHalfWidth, t);
                for (int x = 0; x < size; x++)
                {
                    bool inside = Mathf.Abs(x + 0.5f - centerX) <= halfWidth;
                    tex.SetPixel(x, y, inside ? Color.white : clear);
                }
            }
            tex.Apply();

            cupSilhouetteSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
            cupSilhouetteSprite.name = tex.name = "CupSilhouetteSprite";
        }
        return cupSilhouetteSprite;
    }

    public static Bounds GetWorldBounds(GameObject go)
    {
        Renderer[] renderers = go.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.zero);

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }
}
