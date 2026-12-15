using CupCaperVisuals;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace CupRefillDispenser
{
    /// <summary>プレイヤーと同じグラスを置き、給水できるかと給水の進み具合を示す。</summary>
    [DisallowMultipleComponent]
    public abstract class RefillGlassMarker : MonoBehaviour
    {
        public Transform topAnchor;
        [Tooltip("表示するグラスの幅（m）。")]
        [Range(.2f, .60f)] public float glassWidth = .48f;
        [Tooltip("給水位置からグラスの底までの高さ（m）。")]
        [Range(.1f, .35f)] public float clearance = .27f;

        [Header("目印の水（プレイヤーのカップとは別のマテリアル）")]
        [Tooltip("目印の水の色。")]
        public Color iconWaterTint = new Color(.45f, .86f, 1f);
        [Min(0f), Tooltip("水の色の明るさの倍率。1を超えると通常より明るくなる。")]
        public float iconWaterBrightness = 1.45f;
        [Range(0f, 1f)] public float iconWaterOpacity = .34f;
        [Range(0f, 1f)] public float iconWaterColorStrength = .92f;
        [Range(0f, 1f), Tooltip("目印の水が背景を透かす割合。")]
        public float iconWaterRefraction = .16f;

        [Header("給水器の照明")]
        [Tooltip("給水器の上に置くポイントライト。")]
        public bool dispenserLight = true;
        public Color lightColor = new Color(1f, .97f, .92f);
        [Min(0f)] public float lightIntensity = 3.4f;
        [Min(0f)] public float lightRange = 3.2f;
        [Min(0f), Tooltip("給水できる間、照明の強さを明滅させる割合。0なら一定の明るさ。")]
        public float lightPulse = .45f;

        [Header("遠くからの見え方")]
        [Tooltip("この距離（m）より遠いと、画面上で小さくなりすぎないようにグラスを拡大する。")]
        [Min(.5f)] public float nearDistance = 4f;
        [Tooltip("遠くにあるときの最大拡大率。天井には届かない大きさに抑える。")]
        [Range(1f, 3f)] public float maxFarScale = 2.2f;
        [Tooltip("給水できる間にグラスが上下する幅（m）。0なら静止する。")]
        [Range(0f, .15f)] public float bobHeight = .06f;
        [Min(.1f)] public float bobPeriod = 1.6f;

        [Header("壁越しに見える画面上の目印")]
        [Tooltip("給水できる間、グラスが壁に隠れたり遠かったりすると、給水器の位置に水滴の目印を表示する。")]
        public bool showBeacon = true;
        [Tooltip("目印を表示する最大距離（m）。最後の20%で徐々に消える。")]
        [Min(1f)] public float beaconRange = 30f;
        [Tooltip("グラスが直接見えるとき、この距離（m）から1.5 m先までの間で目印を消す。")]
        [Min(0f)] public float beaconHideWhenSeenWithin = 5f;
        [Min(8f)] public float beaconSize = 84f;
        public Color beaconColor = new Color(.45f, .86f, 1f, 1f);
        [Tooltip("給水器の上端からの高さ（m）。")]
        public float lightHeight = .45f;
        [Tooltip("給水器からプレイヤー側へずらす距離（m）。")]
        public float lightForward = .65f;

        const float LowFill = .20f, HighFill = .78f;
        const float FadeIn = .15f, Rise = 1.30f, Hold = .65f, FadeOut = .16f, Rest = .10f;
        const float FadeOutStart = FadeIn + Rise + Hold;
        const float RestStart = FadeOutStart + FadeOut;
        const float Period = RestStart + Rest;
        static readonly int Opacity = Shader.PropertyToID("_Opacity");
        static readonly int Fresnel = Shader.PropertyToID("_Fresnel");
        static readonly int Refraction = Shader.PropertyToID("_Refraction");

        Transform boundCup, mount;
        MeshRenderer shellRenderer, waterRenderer;
        CupCaperLiquid liquid;
        MaterialPropertyBlock waterProperties;
        Material iconWater;
        Light stationLight;
        Vector3 mountBasePosition, mountBaseScale;
        RectTransform beaconRoot, beaconCanvasRect;
        Image beaconGlow, beaconDrop;
        float beaconAlpha;
        static Sprite dropSprite, glowSprite;
        float ceilingScaleCap = 1f, bobClock, presenceScale = 1f;
        float nextLookup, clock, meshAge, lastFill = -1f, lastVisibility = -1f;
        bool showingService;

        protected virtual void OnEnable()
        {
            if (topAnchor == null)
                foreach (var child in GetComponentsInChildren<Transform>(true))
                    if (child.name == "TopAnchor") { topAnchor = child; break; }
            nextLookup = 0f;
            EnsureLight();
        }

        // プレイヤーが来る側。給水台のモデルは給水位置を向いている。
        // HomeRefillGlassMarker は給水位置の方向を使う（キッチンのテーブルの目印は回転していない）。
        protected virtual Vector3 FrontDirection()
        {
            Vector3 f = transform.forward; f.y = 0f;
            return f.sqrMagnitude > .0001f ? f.normalized : Vector3.zero;
        }

        // ライトはグラスではなく給水台のもの。給水できるかどうかに関係なく点けておく。
        void EnsureLight()
        {
            if (!dispenserLight || stationLight != null || topAnchor == null) return;
            var go = new GameObject("給水器の照明");
            go.layer = gameObject.layer;
            go.transform.SetParent(transform, false);
            go.transform.position = topAnchor.position + Vector3.up * lightHeight + FrontDirection() * lightForward;
            stationLight = go.AddComponent<Light>();
            stationLight.type = LightType.Point;
            stationLight.color = lightColor;
            stationLight.intensity = lightIntensity;
            stationLight.range = lightRange;
            stationLight.shadows = LightShadows.None;
            stationLight.renderMode = LightRenderMode.ForcePixel;
        }

        /// <summary>画面上の目印を出してよい場所にプレイヤーがいるか。ステージごとに、給水器の手前の分岐に近づいたときだけ許可する。</summary>
        protected virtual bool BeaconAllowed() => true;

        // 給水台が壁の向こうや遠くにあっても場所が分かるよう、画面上に水滴の印を出す。
        void UpdateBeacon(bool idle)
        {
            Camera view = Camera.main;
            float target = 0f;
            Vector3 screen = Vector3.zero;
            if (showBeacon && idle && view != null && mount != null && BeaconAllowed())
            {
                Vector3 point = mount.position + Vector3.up * (.35f * presenceScale);
                screen = view.WorldToScreenPoint(point);
                float distance = Vector3.Distance(view.transform.position, point);
                if (screen.z > .2f && distance <= beaconRange)
                {
                    bool hidden = false;
                    if (Physics.Linecast(view.transform.position, point, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
                        hidden = !hit.transform.IsChildOf(transform) && !hit.transform.IsChildOf(view.transform.root);
                    float far = 1f - Mathf.InverseLerp(beaconRange * .8f, beaconRange, distance);
                    float near = hidden ? 1f : Mathf.InverseLerp(beaconHideWhenSeenWithin, beaconHideWhenSeenWithin + 1.5f, distance);
                    target = far * near;
                }
            }
            beaconAlpha = Mathf.MoveTowards(beaconAlpha, target, Time.unscaledDeltaTime * 4f);
            if (beaconAlpha <= 0f)
            {
                if (beaconRoot != null && beaconRoot.gameObject.activeSelf) beaconRoot.gameObject.SetActive(false);
                return;
            }
            if (!EnsureBeacon()) return;
            if (!beaconRoot.gameObject.activeSelf) beaconRoot.gameObject.SetActive(true);
            if (screen.z > 0f && RectTransformUtility.ScreenPointToLocalPointInRectangle(beaconCanvasRect, screen, null, out Vector2 local))
                beaconRoot.anchoredPosition = local;
            float beat = Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f / bobPeriod) * .5f + .5f;
            beaconDrop.rectTransform.anchoredPosition = new Vector2(0f, beat * beaconSize * .12f);
            beaconGlow.rectTransform.localScale = Vector3.one * (1f + .25f * beat);
            Color c = beaconColor;
            beaconDrop.color = new Color(c.r, c.g, c.b, beaconAlpha);
            beaconGlow.color = new Color(c.r, c.g, c.b, beaconAlpha * (.35f + .3f * beat));
        }

        bool EnsureBeacon()
        {
            if (beaconRoot != null) return true;
            var canvasObject = new GameObject("Refill beacon canvas", typeof(RectTransform));
            canvasObject.transform.SetParent(transform, false);
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5;
            var scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            beaconCanvasRect = (RectTransform)canvasObject.transform;

            beaconRoot = new GameObject("Refill beacon", typeof(RectTransform)).GetComponent<RectTransform>();
            beaconRoot.SetParent(beaconCanvasRect, false);
            beaconRoot.anchorMin = beaconRoot.anchorMax = new Vector2(.5f, .5f);
            beaconRoot.sizeDelta = Vector2.one * beaconSize;
            beaconGlow = BeaconImage("Glow", GlowSprite(), beaconSize * 2.1f);
            beaconDrop = BeaconImage("Drop", DropSprite(), beaconSize);
            return true;
        }

        Image BeaconImage(string objectName, Sprite sprite, float size)
        {
            var image = new GameObject(objectName, typeof(RectTransform)).AddComponent<Image>();
            image.rectTransform.SetParent(beaconRoot, false);
            image.rectTransform.sizeDelta = Vector2.one * size;
            image.sprite = sprite;
            image.raycastTarget = false;
            return image;
        }

        // 画像素材を増やさないよう、水滴と光の輪を実行時に描く。
        static Sprite DropSprite()
        {
            if (dropSprite != null) return dropSprite;
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "Refill beacon drop", wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float cover = 0f, rim = 0f;
                    for (int sy = 0; sy < 3; sy++)
                        for (int sx = 0; sx < 3; sx++)
                        {
                            float u = (x + (sx + .5f) / 3f) / n, v = (y + (sy + .5f) / 3f) / n;
                            float d = DropDistance(u, v);
                            if (d < 0f) { cover += 1f; if (d > -.055f) rim += 1f; }
                        }
                    cover /= 9f; rim /= 9f;
                    // 白い縁取りで、どんな壁の色の上でも形が読めるようにする（色は Image.color で付ける）。
                    float white = Mathf.Clamp01(rim * 1.4f);
                    byte g = (byte)Mathf.RoundToInt(Mathf.Lerp(150f, 255f, white));
                    pixels[y * n + x] = new Color32(g, g, g, (byte)Mathf.RoundToInt(cover * 255f));
                }
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            dropSprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(.5f, .5f), 100f);
            return dropSprite;
        }

        // 水滴の形（下が丸、上が尖る）。負なら内側。
        static float DropDistance(float u, float v)
        {
            const float cx = .5f, cy = .38f, r = .30f, tip = .94f;
            float circle = Mathf.Sqrt((u - cx) * (u - cx) + (v - cy) * (v - cy)) - r;
            if (v <= cy) return circle;
            float t = (v - cy) / (tip - cy);
            float halfWidth = r * Mathf.Sqrt(Mathf.Max(0f, 1f - t)) * (1f - .15f * t);
            float cone = Mathf.Abs(u - cx) - halfWidth;
            return Mathf.Min(circle, v > tip ? 1f : cone);
        }

        static Sprite GlowSprite()
        {
            if (glowSprite != null) return glowSprite;
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "Refill beacon glow", wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + .5f, y + .5f) / n, new Vector2(.5f, .5f)) * 2f;
                    float a = Mathf.Clamp01(1f - d);
                    pixels[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * a * 255f));
                }
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            glowSprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(.5f, .5f), 100f);
            return glowSprite;
        }

        // 遠いほどグラスを大きく（天井まで届かない範囲で）、上下にゆっくり浮かせ、ライトを明滅させる。
        void UpdatePresence(bool idle)
        {
            Camera view = Camera.main;
            float distance = view != null ? Vector3.Distance(view.transform.position, mountBasePosition) : 0f;
            float target = Mathf.Clamp(distance / Mathf.Max(.5f, nearDistance), 1f, Mathf.Min(maxFarScale, ceilingScaleCap));
            // 近づくにつれて滑らかに元の大きさへ戻す。
            presenceScale = Mathf.Lerp(presenceScale, target, 1f - Mathf.Exp(-Time.deltaTime * 6f));
            mount.localScale = mountBaseScale * presenceScale;

            float bob = 0f;
            if (idle && bobHeight > 0f)
            {
                bobClock = Mathf.Repeat(bobClock + Time.deltaTime / bobPeriod, 1f);
                bob = (Mathf.Sin(bobClock * Mathf.PI * 2f) * .5f + .5f) * bobHeight * Mathf.Min(presenceScale, ceilingScaleCap);
            }
            mount.position = mountBasePosition + Vector3.up * bob;

            if (stationLight != null)
            {
                float breathe = idle ? (Mathf.Sin(Time.time * Mathf.PI * 2f / bobPeriod) * .5f + .5f) * lightPulse : 0f;
                stationLight.intensity = lightIntensity * (1f + breathe);
            }
        }

        // 給水台の上の空間（天井まで）に、最大の大きさのグラスが収まる倍率。
        float CeilingCap(float glassHeight)
        {
            if (glassHeight <= .0001f) return maxFarScale;
            Vector3 from = mountBasePosition + Vector3.up * .02f;
            float room = 3f;
            foreach (var hit in Physics.RaycastAll(from, Vector3.up, room, ~0, QueryTriggerInteraction.Ignore))
                if (!hit.transform.IsChildOf(transform)) room = Mathf.Min(room, hit.distance);
            // 浮き上がる分と少しの余白を残す。
            return Mathf.Max(1f, (room - bobHeight - .08f) / glassHeight);
        }

        protected void ShowAvailable(Transform cup)
        {
            if (!EnsureVisual(cup)) return;
            showingService = false;
            UpdatePresence(true);
            UpdateBeacon(true);
            clock = Mathf.Repeat(clock + Time.deltaTime, Period);
            float rise = Mathf.InverseLerp(FadeIn, FadeIn + Rise, clock);
            float fill = clock >= RestStart ? LowFill : Mathf.SmoothStep(LowFill, HighFill, rise);
            float visibility = clock < FadeIn ? Mathf.SmoothStep(0f, 1f, clock / FadeIn)
                : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(FadeOutStart, RestStart, clock));
            UpdateWater(fill, visibility);
        }

        protected void ShowServing(Transform cup, float fill01)
        {
            if (!EnsureVisual(cup)) return;
            if (!showingService) lastFill = -1f;
            showingService = true;
            UpdatePresence(false);
            UpdateBeacon(false);
            UpdateWater(Mathf.Clamp01(fill01), 1f);
        }

        bool EnsureVisual(Transform cup)
        {
            if (mount != null && (cup == null || cup != boundCup)) ClearVisual();
            if (topAnchor == null || cup == null) { Hide(); return false; }
            if (mount == null)
            {
                // 手に持つモデルは、シーン開始後に CupCaperInstaller が作る。
                if (Time.unscaledTime < nextLookup) return false;
                nextLookup = Time.unscaledTime + .25f;
                if (!CreateVisual(cup)) return false;
            }
            if (!mount.gameObject.activeSelf) mount.gameObject.SetActive(true);
            return true;
        }

        void UpdateWater(float fill, float visibility)
        {
            meshAge += Time.deltaTime;
            float interval = shellRenderer.isVisible ? 1f / 24f : .5f;
            if (lastFill < 0f || fill < lastFill || (meshAge >= interval && !Mathf.Approximately(lastFill, fill)))
            {
                // dt が 0.12 を超えると CupCaperLiquid はこの水位をそのまま使う。
                // 給水台は動かないので、隠れている間の大きな変化を補間で戻してはいけない。
                liquid.Step(fill, 0f, .13f);
                lastFill = fill;
                meshAge = 0f;
            }
            if (visibility == lastVisibility) return;
            // フェードするのはこのレンダラーだけ。同じ水のマテリアルがプレイヤーのグラスにも使われている。
            if (visibility >= 1f)
                waterRenderer.SetPropertyBlock(null);
            else
            {
                Material water = waterRenderer.sharedMaterial;
                waterProperties.SetFloat(Opacity, water.GetFloat(Opacity) * visibility);
                waterProperties.SetFloat(Fresnel, water.GetFloat(Fresnel) * visibility);
                waterProperties.SetFloat(Refraction, water.GetFloat(Refraction) * visibility);
                waterRenderer.SetPropertyBlock(waterProperties);
            }
            waterRenderer.forceRenderingOff = visibility <= 0f;
            lastVisibility = visibility;
        }

        bool CreateVisual(Transform cup)
        {
            if (cup.GetComponent<CupCaperRig>() == null) return false;
            var glass = cup.Find("Glass");
            var sourceWater = cup.Find("WaterVolume");
            if (glass == null || sourceWater == null) return false;
            var shell = glass.GetComponent<MeshFilter>();
            var optics = glass.GetComponent<MeshRenderer>();
            var waterOptics = sourceWater.GetComponent<MeshRenderer>();
            if (shell == null || shell.sharedMesh == null || optics == null || optics.sharedMaterial == null ||
                waterOptics == null || waterOptics.sharedMaterial == null) return false;
            Bounds bounds = shell.sharedMesh.bounds;
            float width = Mathf.Max(bounds.size.x, bounds.size.z);
            if (width < .0001f) return false;

            boundCup = cup;
            mount = Child("Refill preview", transform);
            mount.SetPositionAndRotation(topAnchor.position + Vector3.up * clearance, Quaternion.identity);
            Vector3 inherited = mount.lossyScale;
            float scale = glassWidth / width;
            mount.localScale = new Vector3(scale / Mathf.Max(.0001f, Mathf.Abs(inherited.x)),
                scale / Mathf.Max(.0001f, Mathf.Abs(inherited.y)), scale / Mathf.Max(.0001f, Mathf.Abs(inherited.z)));
            mountBasePosition = mount.position;
            mountBaseScale = mount.localScale;
            presenceScale = 1f;
            ceilingScaleCap = CeilingCap(bounds.size.y * scale);

            Vector3 baseOffset = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);
            var shellView = Child("Glass", mount);
            shellView.localPosition = baseOffset;
            shellView.gameObject.AddComponent<MeshFilter>().sharedMesh = shell.sharedMesh;
            shellRenderer = shellView.gameObject.AddComponent<MeshRenderer>();
            shellRenderer.sharedMaterial = optics.sharedMaterial;
            shellRenderer.shadowCastingMode = ShadowCastingMode.Off;
            shellRenderer.reflectionProbeUsage = optics.reflectionProbeUsage;

            var waterView = Child("WaterVolume", mount);
            waterView.localPosition = baseOffset + glass.InverseTransformPoint(sourceWater.position);
            waterView.localRotation = Quaternion.Inverse(glass.rotation) * sourceWater.rotation;
            liquid = waterView.gameObject.AddComponent<CupCaperLiquid>();
            // 専用の複製。本体の色を明るくし、暗い背景が透けにくくする。
            iconWater = new Material(waterOptics.sharedMaterial) { name = "Refill icon water (runtime)" };
            iconWater.SetColor("_Tint", iconWaterTint * iconWaterBrightness);
            iconWater.SetFloat("_Opacity", iconWaterOpacity);
            iconWater.SetFloat("_ColorStrength", iconWaterColorStrength);
            iconWater.SetFloat(Refraction, iconWaterRefraction);
            liquid.Initialize(iconWater);
            waterRenderer = waterView.GetComponent<MeshRenderer>();
            waterProperties = new MaterialPropertyBlock();
            return true;
        }

        Transform Child(string objectName, Transform parent)
        {
            var child = new GameObject(objectName);
            child.layer = gameObject.layer;
            child.transform.SetParent(parent, false);
            return child.transform;
        }

        protected void Hide()
        {
            if (mount != null && mount.gameObject.activeSelf) mount.gameObject.SetActive(false);
            clock = meshAge = 0f;
            lastFill = lastVisibility = -1f;
            showingService = false;
            if (stationLight != null) stationLight.intensity = lightIntensity;
            beaconAlpha = 0f;
            if (beaconRoot != null && beaconRoot.gameObject.activeSelf) beaconRoot.gameObject.SetActive(false);
        }

        protected virtual void OnDisable() { Hide(); }

        void ClearVisual()
        {
            Hide();
            if (mount != null) Destroy(mount.gameObject);
            mount = boundCup = null;
            shellRenderer = waterRenderer = null;
            liquid = null;
            waterProperties = null;
            if (iconWater != null) Destroy(iconWater);
            iconWater = null;
        }

        protected virtual void OnDestroy() { ClearVisual(); }
    }
}
