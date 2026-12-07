using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>
/// HUD runtime procedurale "cockpit": palette desaturata, ombre a strati, gradienti,
/// animazioni spring. Opponenti in alto, hero in basso a sinistra, telemetria a destra.
/// Renderizzato in ScreenSpaceCamera con sortingOrder molto negativo per stare SOTTO i menu.
/// </summary>
[DisallowMultipleComponent]
public class RuntimePlayersHUD : MonoBehaviour
{
    // ─────────── Config ───────────
    private const float ReferenceShortSide = 1080f;
    private const float MobileScaleBoost = 1.30f;
    private const float MinUiScale = 0.75f;
    private const float MaxUiScale = 6f;

    private const float EdgeMargin = 26f;
    private const float TopMargin = 20f;
    private const float BottomMargin = 26f;

    private const float TopCardHeight = 50f;
    private const float CardMinWidth = 172f;
    private const float CardMaxWidth = 224f;
    private const float CardSpacing = 10f;
    private const float RowSpacing = 9f;

    private const float HeroWidth = 336f;
    private const float HeroHeight = 74f;
    private const float TelemetryWidth = 384f;
    private const float TelemetryHeight = 152f;

    private const int SpriteScale = 8;
    private const int HudSortingOrder = -10000; // sotto qualsiasi menu sensato
    private const float HudPlaneDistance = 100f;

    private const float ControllerMaxSpeedMs = 24f;
    private const float DisplayMaxKmh = 160f;
    private const float MaxDisplayedG = 3.0f;
    private const int GTrailLength = 14;
    private const float GTrailInterval = 0.016f;

    private const float SpeedoStartAngle = 120f;
    private const float SpeedoSweepAngle = 240f;

    private const float LowHealthRatio = 0.25f;
    private const float SpawnDuration = 0.42f;
    private const float SpringOmega = 22f;
    private const float SpringZeta = 0.70f;
    private const string Ellipsis = "\u2026";

    // ─────────── Palette ───────────
    private static readonly Color BgSurface = new Color(0.048f, 0.058f, 0.078f, 0.92f);
    private static readonly Color BgSurfaceElevated = new Color(0.062f, 0.076f, 0.100f, 0.95f);
    private static readonly Color BorderSubtle = new Color(1f, 1f, 1f, 0.075f);
    private static readonly Color BorderHero = new Color(1f, 1f, 1f, 0.14f);
    private static readonly Color TrackBg = new Color(0.020f, 0.026f, 0.038f, 0.95f);
    private static readonly Color GhostBarColor = new Color(0.82f, 0.84f, 0.88f, 0.55f);
    private static readonly Color TextPrimary = new Color(0.92f, 0.94f, 0.97f, 1f);
    private static readonly Color TextSecondary = new Color(0.68f, 0.74f, 0.82f, 1f);
    private static readonly Color TextMuted = new Color(0.42f, 0.49f, 0.60f, 1f);
    private static readonly Color DarkText = new Color(0.06f, 0.07f, 0.10f, 1f);
    private static readonly Color DividerLine = new Color(1f, 1f, 1f, 0.055f);
    private static readonly Color TealAccent = new Color(0.56f, 0.76f, 0.85f, 1f);
    private static readonly Color WarmAccent = new Color(0.92f, 0.79f, 0.54f, 1f);
    private static readonly Color DangerColor = new Color(0.90f, 0.38f, 0.42f, 1f);
    private static readonly Color GoldBadge = new Color(0.90f, 0.79f, 0.55f, 1f);
    private static readonly Color NeedleColor = new Color(0.94f, 0.95f, 0.98f, 0.94f);

    // ─────────── Classi interne ───────────
    private sealed class HudPanel
    {
        public bool isHero; public int serial, rawPlayerNumber, displayIndex;
        public BumperCarHealth car;
        public string fullName = string.Empty;
        public Color playerColor = Color.white;
        public Color baseBorderColor = BorderSubtle, baseBodyColor = BgSurface;

        public RectTransform root, surface, bodyRect, koRect, ghostRect, fillRect;
        public CanvasGroup group;
        public Image border, body, accentBar, badgeBg, ghostImage, fillImage;
        public Text badgeText, nameText, hpText;
        public RectTransform[] ticks;
        public GameObject koObject;

        public float height, radius, pad, barHeight, barLeft, nameLeft, nameRightInset;
        public float width = -1f, trackWidth = 1f, nameWidth;
        public float appliedBorderW = -1f, appliedTickW = -1f;

        public float targetRatio = 1f, displayedRatio = 1f, fillVelocity = 0f;
        public float ghostRatio = 1f, ghostHold;
        public float flashTimer, flashDuration = 0.18f;
        public float shakeTimer, shakeDuration = 0.20f, shakeAmplitude = 3.5f;
        public float spawnT;
        public bool lowHealth;
        public int lastHp = -1, lastMaxHp = -1;

        public float appliedFillW = -1f, appliedGhostW = -1f, appliedShakeX;
        public bool positioned;
        public Vector2 currentPos, targetPos;
    }

    private sealed class TelemetryDashboard
    {
        public RectTransform root, bodyRect, gPlotCenter, gVectorLine;
        public CanvasGroup group;
        public Image border, body, gVectorImage, gDotImage, gPeakDotImage, speedArcFill;
        public RectTransform gDotRect, gPeakDotRect, needlePivot;
        public RectTransform[] gTrailDots;
        public Text gLatValue, gLonValue, gMaxValue, speedNumberText, gearBadgeText;
        public GameObject driftChip;
        public float gMaxRadiusPx;

        public float spawnT, appliedBorderW = -1f;
        public Vector2 rawG, smoothedG, peakVectorG;
        public float peakMagnitudeG, peakHoldTimer, trailTimer, smoothedSpeedNorm;
        public readonly Vector2[] trailPositions = new Vector2[GTrailLength];
        public int lastDisplayedKmh = -1, lastLatTenth = -1, lastLonTenth = -1, lastMaxTenth = -1;
    }

    // ─────────── Stato ───────────
    private readonly Dictionary<BumperCarHealth, HudPanel> remoteEntries = new Dictionary<BumperCarHealth, HudPanel>();
    private readonly List<HudPanel> sortBuffer = new List<HudPanel>();
    private readonly List<BumperCarHealth> allCarsSortBuffer = new List<BumperCarHealth>();
    private readonly List<BumperCarHealth> staleBuffer = new List<BumperCarHealth>();
    private readonly HashSet<int> usedNumbersBuffer = new HashSet<int>();
    private readonly Dictionary<int, Sprite> roundedSprites = new Dictionary<int, Sprite>();
    private readonly Dictionary<int, Sprite> roundedGradientSprites = new Dictionary<int, Sprite>();
    private readonly List<Sprite> ownedSprites = new List<Sprite>();

    private Sprite gRadarSprite, speedoDialSprite, speedoArcSprite, needleSprite;

    private Canvas rootCanvas;
    private CanvasScaler scaler;
    private RectTransform safeAreaRect, topBarContainer;
    private HudPanel heroPanel;
    private TelemetryDashboard telemetry;

    private BumperCarHealth localCar;
    private Rigidbody localRigidbody;
    private BumperCarController localController;
    private Vector3 lastFixedVelocity;
    private bool hasVelocitySample;

    private Font uiFont;
    private Rect lastSafeArea;
    private Vector2Int lastScreenSize;
    private float uiScale = 1f;
    private bool layoutDirty = true, isBuilt;
    private int panelSerial;

    // ─────────── Lifecycle ───────────
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoBootstrap()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
        if (FindFirstObjectByType<RuntimePlayersHUD>() != null) return;
        GameObject go = new GameObject("RuntimePlayersHUD");
        DontDestroyOnLoad(go);
        go.AddComponent<RuntimePlayersHUD>();
    }

    private void Awake() { uiFont = ResolveFont(); BuildRootCanvas(); }

    private void OnEnable()
    {
        foreach (BumperCarHealth car in BumperCarHealth.AllCars) RegisterCar(car);
        BumperCarHealth.OnCarRegistered += RegisterCar;
        BumperCarHealth.OnCarUnregistered += UnregisterCar;
        BumperCarHealth.OnCarIdentityUpdated += RefreshCarRegistration;
        BumperCarHealth.OnAnyCarHealthChanged += HandleHealthChanged;
    }

    private void OnDisable()
    {
        BumperCarHealth.OnCarRegistered -= RegisterCar;
        BumperCarHealth.OnCarUnregistered -= UnregisterCar;
        BumperCarHealth.OnCarIdentityUpdated -= RefreshCarRegistration;
        BumperCarHealth.OnAnyCarHealthChanged -= HandleHealthChanged;
    }

    private void OnDestroy()
    {
        for (int i = 0; i < ownedSprites.Count; i++) DestroySpriteAndTexture(ownedSprites[i]);
        ownedSprites.Clear(); roundedSprites.Clear(); roundedGradientSprites.Clear();
        gRadarSprite = speedoDialSprite = speedoArcSprite = needleSprite = null;
    }

    private static void DestroySpriteAndTexture(Sprite s)
    {
        if (s == null) return;
        Texture2D t = s.texture; Destroy(s); if (t != null) Destroy(t);
    }

    private void LateUpdate()
    {
        // Rebind camera se manca (può accadere se Camera.main non era pronta in Awake,
        // o dopo un cambio scena / cambio camera del menu).
        if (rootCanvas == null) return;
        if (rootCanvas.renderMode != RenderMode.ScreenSpaceCamera) return;
        if (rootCanvas.worldCamera != null) return;

        Camera cam = Camera.main;
        if (cam != null) rootCanvas.worldCamera = cam;
    }

    private void FixedUpdate()
    {
        if (localCar == null || localRigidbody == null || telemetry == null) { hasVelocitySample = false; return; }
        Vector3 v = localRigidbody.linearVelocity;
        float fdt = Time.fixedDeltaTime;
        if (hasVelocitySample && fdt > 0.0001f)
        {
            Vector3 acc = (v - lastFixedVelocity) / fdt;
            Transform tr = localCar.transform;
            telemetry.rawG = new Vector2(
                Vector3.Dot(acc, tr.right) / 9.81f,
                Vector3.Dot(acc, tr.forward) / 9.81f);
        }
        lastFixedVelocity = v; hasVelocitySample = true;
    }

    private void Update()
    {
        if (!isBuilt) return;

        if (layoutDirty || Screen.width != lastScreenSize.x || Screen.height != lastScreenSize.y || Screen.safeArea != lastSafeArea)
            ApplyLayout();

        PruneDestroyedCars();
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (dt <= 0f) return;

        foreach (var kvp in remoteEntries) TickPanel(kvp.Value, dt);
        if (heroPanel != null && heroPanel.root.gameObject.activeSelf) TickPanel(heroPanel, dt);
        if (telemetry != null && telemetry.root.gameObject.activeSelf) TickTelemetry(telemetry, dt);
    }

    private void PruneDestroyedCars()
    {
        staleBuffer.Clear();
        foreach (var kvp in remoteEntries) if (kvp.Key == null) staleBuffer.Add(kvp.Key);
        for (int i = 0; i < staleBuffer.Count; i++) UnregisterCar(staleBuffer[i]);
    }

    // ─────────── Canvas & Layout ───────────
    private static Font ResolveFont()
    {
        Font f = Font.CreateDynamicFontFromOSFont(
            new[] { "Segoe UI", "Inter", "Roboto", "Helvetica Neue", "Arial" }, 16);
        if (f == null) f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return f;
    }

    private void BuildRootCanvas()
    {
        GameObject co = new GameObject("RuntimePlayersHUD_Canvas");
        co.transform.SetParent(transform, false);

        rootCanvas = co.AddComponent<Canvas>();
        // ScreenSpaceCamera: necessario per rispettare sortingOrder rispetto agli altri canvas.
        // ScreenSpaceOverlay renderizza sempre sopra TUTTI i camera-pass, quindi il menu
        // (anche con sortingOrder basso) finirebbe sotto. Usando Camera + sortingOrder negativo
        // l'HUD sta sotto qualsiasi menu con ordine >= HudSortingOrder.
        rootCanvas.renderMode = RenderMode.ScreenSpaceCamera;
        Camera hudCam = Camera.main;
        if (hudCam != null)
        {
            rootCanvas.worldCamera = hudCam;
            rootCanvas.planeDistance = HudPlaneDistance;
        }
        rootCanvas.sortingOrder = HudSortingOrder;
        rootCanvas.pixelPerfect = true;

        scaler = co.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.referencePixelsPerUnit = 100f;

        safeAreaRect = NewRect("SafeAreaRoot", co.transform);
        SetInsets(safeAreaRect, 0f, 0f, 0f, 0f);

        topBarContainer = NewRect("TopOpponentsBar", safeAreaRect);
        topBarContainer.anchorMin = topBarContainer.anchorMax = new Vector2(0.5f, 1f);
        topBarContainer.pivot = new Vector2(0.5f, 1f);

        heroPanel = BuildPanel(safeAreaRect, true);
        telemetry = BuildTelemetryDashboard(safeAreaRect);
        isBuilt = true;
        ApplyLayout();
    }

    private static float ComputeUiScale()
    {
        float s = Mathf.Min(Screen.width, Screen.height) / ReferenceShortSide;
        if (Application.isMobilePlatform) s *= MobileScaleBoost;
        return Mathf.Clamp(s, MinUiScale, MaxUiScale);
    }

    private float Snap(float u) => Mathf.Round(u * uiScale) / uiScale;
    private float SnapThickness(float u) => Mathf.Max(1f, Mathf.Round(u * uiScale)) / uiScale;

    private void ApplyLayout()
    {
        layoutDirty = false;
        if (Screen.width <= 0 || Screen.height <= 0) return;

        lastSafeArea = Screen.safeArea;
        lastScreenSize = new Vector2Int(Screen.width, Screen.height);

        Rect safe = lastSafeArea;
        if (safe.width < 1f || safe.height < 1f) safe = new Rect(0f, 0f, Screen.width, Screen.height);

        uiScale = ComputeUiScale();
        scaler.scaleFactor = uiScale;
        rootCanvas.scaleFactor = uiScale;

        safeAreaRect.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
        safeAreaRect.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
        safeAreaRect.offsetMin = safeAreaRect.offsetMax = Vector2.zero;

        float usableWidth = Mathf.Max(140f, safe.width / uiScale - EdgeMargin * 2f);
        RecomputePlayerNumbers();
        LayoutTopOpponents(usableWidth);

        const float bottomGap = 16f;
        bool sideBySide = usableWidth >= (HeroWidth + TelemetryWidth + bottomGap);

        if (heroPanel != null)
        {
            float w = sideBySide ? Mathf.Min(HeroWidth, (usableWidth - bottomGap) * 0.45f) : usableWidth;
            ResizePanel(heroPanel, Snap(w));
            heroPanel.root.anchoredPosition = new Vector2(Snap(EdgeMargin), Snap(BottomMargin));
        }

        if (telemetry != null)
        {
            float w = sideBySide ? TelemetryWidth : Mathf.Min(TelemetryWidth, usableWidth);
            float y = sideBySide ? BottomMargin : (BottomMargin + HeroHeight + 12f);
            telemetry.root.sizeDelta = new Vector2(Snap(w), Snap(TelemetryHeight));
            telemetry.root.anchoredPosition = new Vector2(-Snap(EdgeMargin), Snap(y));

            float bw = SnapThickness(1f);
            if (Mathf.Abs(bw - telemetry.appliedBorderW) > 0.0001f)
            {
                telemetry.appliedBorderW = bw;
                SetInsets(telemetry.bodyRect, bw, bw, bw, bw);
            }
        }
    }

    private static int ComparePanels(HudPanel a, HudPanel b)
    {
        int n = a.rawPlayerNumber.CompareTo(b.rawPlayerNumber);
        return n != 0 ? n : a.serial.CompareTo(b.serial);
    }

    private static int CompareCars(BumperCarHealth a, BumperCarHealth b)
    {
        int n = a.PlayerNumber.CompareTo(b.PlayerNumber);
        return n != 0 ? n : a.GetInstanceID().CompareTo(b.GetInstanceID());
    }

    /// <summary>
    /// Opponenti: display = PlayerNumber originale (stabile, non rinumerato).
    /// Player locale: primo slot libero (quindi eredità il numero del bot rimosso).
    /// </summary>
    private void RecomputePlayerNumbers()
    {
        allCarsSortBuffer.Clear();
        foreach (BumperCarHealth car in BumperCarHealth.AllCars) if (car != null) allCarsSortBuffer.Add(car);

        usedNumbersBuffer.Clear();
        for (int i = 0; i < allCarsSortBuffer.Count; i++)
        {
            BumperCarHealth c = allCarsSortBuffer[i];
            if (!c.IsLocalPlayer) usedNumbersBuffer.Add(c.PlayerNumber);
            else if (remoteEntries.TryGetValue(c, out HudPanel rp))
            {
                // Se per errore il player è ancora tra i remoti, lo spostiamo.
                if (rp.root != null) Destroy(rp.root.gameObject);
                remoteEntries.Remove(c);
            }
        }

        // Opponenti: numero stabile.
        for (int i = 0; i < allCarsSortBuffer.Count; i++)
        {
            BumperCarHealth c = allCarsSortBuffer[i];
            if (c.IsLocalPlayer) continue;
            if (remoteEntries.TryGetValue(c, out HudPanel p) && p.displayIndex != c.PlayerNumber)
            {
                p.displayIndex = c.PlayerNumber;
                ApplyIdentity(p, c.PlayerNumber);
            }
        }

        // Player locale: primo slot libero.
        if (localCar != null && heroPanel != null)
        {
            int slot = 1;
            while (usedNumbersBuffer.Contains(slot)) slot++;
            if (heroPanel.displayIndex != slot)
            {
                heroPanel.displayIndex = slot;
                ApplyIdentity(heroPanel, slot);
            }
        }
    }

    private void LayoutTopOpponents(float usableWidth)
    {
        sortBuffer.Clear();
        foreach (var kvp in remoteEntries) sortBuffer.Add(kvp.Value);
        sortBuffer.Sort(ComparePanels);

        int count = sortBuffer.Count;
        topBarContainer.anchoredPosition = new Vector2(0f, -Snap(TopMargin));

        if (count == 0) { topBarContainer.sizeDelta = new Vector2(Snap(usableWidth), 0f); return; }

        int maxPerRow = Mathf.Max(1, Mathf.FloorToInt((usableWidth + CardSpacing) / (CardMinWidth + CardSpacing)));
        int rows = Mathf.CeilToInt(count / (float)Mathf.Min(maxPerRow, count));
        int perRow = Mathf.CeilToInt(count / (float)rows);

        float cardW = Snap(Mathf.Clamp((usableWidth - CardSpacing * (perRow - 1)) / perRow,
            Mathf.Min(CardMinWidth, usableWidth), CardMaxWidth));
        float spacing = Snap(CardSpacing);
        float cardH = Snap(TopCardHeight);
        float rowStep = Snap(TopCardHeight + RowSpacing);

        topBarContainer.sizeDelta = new Vector2(Snap(usableWidth), rows * cardH + (rows - 1) * Snap(RowSpacing));

        for (int i = 0; i < count; i++)
        {
            HudPanel p = sortBuffer[i];
            int row = i / perRow, col = i % perRow;
            int inRow = Mathf.Min(perRow, count - row * perRow);
            float rowW = inRow * cardW + (inRow - 1) * spacing;
            float x = Snap(-rowW * 0.5f + cardW * 0.5f + col * (cardW + spacing));
            float y = Snap(-row * rowStep);
            p.targetPos = new Vector2(x, y);
            ResizePanel(p, cardW);
            if (!p.positioned)
            {
                p.positioned = true;
                p.currentPos = p.targetPos;
                p.root.anchoredPosition = p.targetPos;
            }
        }
    }

    private void ResizePanel(HudPanel p, float width)
    {
        if (!Mathf.Approximately(p.width, width))
        {
            p.width = width;
            p.root.sizeDelta = new Vector2(width, Snap(p.height));
            p.trackWidth = Mathf.Max(1f, width - p.barLeft - p.pad);
            p.nameWidth = Mathf.Max(0f, width - p.nameLeft - p.nameRightInset);
            FitName(p);
            RefreshBars(p);
        }

        float bw = SnapThickness(1f);
        if (Mathf.Abs(bw - p.appliedBorderW) > 0.0001f)
        {
            p.appliedBorderW = bw;
            SetInsets(p.bodyRect, bw, bw, bw, bw);
            SetInsets(p.koRect, bw, bw, bw, bw);
        }

        float tw = SnapThickness(1f);
        if (Mathf.Abs(tw - p.appliedTickW) > 0.0001f)
        {
            p.appliedTickW = tw;
            for (int i = 0; i < p.ticks.Length; i++) p.ticks[i].sizeDelta = new Vector2(tw, 0f);
        }
    }

    // ─────────── Registrazione ───────────
    private void RegisterCar(BumperCarHealth car)
    {
        if (!isBuilt || car == null) return;

        if (car.IsLocalPlayer)
        {
            if (remoteEntries.TryGetValue(car, out HudPanel old))
            {
                if (old.root != null) Destroy(old.root.gameObject);
                remoteEntries.Remove(car);
            }
            SetLocalCarReferences(car);
            layoutDirty = true;
            return;
        }

        if (remoteEntries.ContainsKey(car)) return;

        HudPanel p = BuildPanel(topBarContainer, false);
        p.car = car;
        p.rawPlayerNumber = car.PlayerNumber;
        p.displayIndex = car.PlayerNumber;
        ApplyIdentity(p, car.PlayerNumber);
        ApplyHealth(p, car.CurrentHealth, car.MaxHealth, true);
        remoteEntries.Add(car, p);
        layoutDirty = true;
    }

    private void SetLocalCarReferences(BumperCarHealth car)
    {
        localCar = car;
        localRigidbody = car != null ? car.GetComponent<Rigidbody>() : null;
        localController = car != null ? car.GetComponent<BumperCarController>() : null;
        hasVelocitySample = false;
        if (car != null) { ActivateLocalHeroBar(car); ActivateTelemetryDashboard(); }
    }

    private void UnregisterCar(BumperCarHealth car)
    {
        if (ReferenceEquals(car, null)) return;

        if (remoteEntries.TryGetValue(car, out HudPanel p))
        {
            if (p.root != null) Destroy(p.root.gameObject);
            remoteEntries.Remove(car);
            layoutDirty = true;
        }

        if (ReferenceEquals(localCar, car))
        {
            localCar = null; localRigidbody = null; localController = null; hasVelocitySample = false;
            if (heroPanel != null) { heroPanel.car = null; heroPanel.root.gameObject.SetActive(false); }
            if (telemetry != null) telemetry.root.gameObject.SetActive(false);
            layoutDirty = true;
        }
    }

    private void RefreshCarRegistration(BumperCarHealth car)
    {
        if (!isBuilt || car == null) return;

        bool isRemote = remoteEntries.ContainsKey(car);
        bool isLocal = ReferenceEquals(localCar, car);

        if ((car.IsLocalPlayer && !isLocal) || (!car.IsLocalPlayer && !isRemote))
        {
            UnregisterCar(car); RegisterCar(car); return;
        }

        if (isLocal && heroPanel != null)
        {
            heroPanel.rawPlayerNumber = car.PlayerNumber;
            ApplyIdentity(heroPanel, heroPanel.displayIndex > 0 ? heroPanel.displayIndex : car.PlayerNumber);
        }
        else if (remoteEntries.TryGetValue(car, out HudPanel p))
        {
            p.rawPlayerNumber = car.PlayerNumber;
            if (p.displayIndex <= 0) ApplyIdentity(p, car.PlayerNumber);
        }
        layoutDirty = true;
    }

    private void ActivateLocalHeroBar(BumperCarHealth car)
    {
        if (heroPanel == null) return;
        bool wasActive = heroPanel.root.gameObject.activeSelf;
        heroPanel.car = car;
        heroPanel.rawPlayerNumber = car.PlayerNumber;
        heroPanel.root.gameObject.SetActive(true);
        if (!wasActive) { heroPanel.spawnT = 0f; heroPanel.group.alpha = 0f; }
        ApplyIdentity(heroPanel, heroPanel.displayIndex > 0 ? heroPanel.displayIndex : 1);
        ApplyHealth(heroPanel, car.CurrentHealth, car.MaxHealth, true);
        layoutDirty = true;
    }

    private void ActivateTelemetryDashboard()
    {
        if (telemetry == null) return;
        bool wasActive = telemetry.root.gameObject.activeSelf;
        telemetry.root.gameObject.SetActive(true);
        if (!wasActive)
        {
            telemetry.spawnT = 0f; telemetry.group.alpha = 0f;
            telemetry.rawG = telemetry.smoothedG = telemetry.peakVectorG = Vector2.zero;
            telemetry.peakMagnitudeG = telemetry.smoothedSpeedNorm = 0f;
            for (int i = 0; i < telemetry.trailPositions.Length; i++) telemetry.trailPositions[i] = Vector2.zero;
        }
    }

    private void HandleHealthChanged(BumperCarHealth car, float cur, float max)
    {
        if (!isBuilt || ReferenceEquals(car, null)) return;
        if (remoteEntries.TryGetValue(car, out HudPanel p)) ApplyHealth(p, cur, max, false);
        if (ReferenceEquals(car, localCar) && heroPanel != null && heroPanel.root.gameObject.activeSelf)
            ApplyHealth(heroPanel, cur, max, false);
    }

    // ─────────── Data → UI ───────────
    private static string ResolveName(BumperCarHealth car, int num)
    {
        string n = car.DisplayName;
        if (string.IsNullOrWhiteSpace(n)) return "Player " + num;
        return n.Trim().Replace('\n', ' ').Replace('\r', ' ');
    }

    private void ApplyIdentity(HudPanel p, int num)
    {
        if (p.car == null) return;
        Color col = EnsureCleanVibrantColor(p.car.PlayerColor);
        p.playerColor = col;
        p.rawPlayerNumber = p.car.PlayerNumber;
        p.displayIndex = num;
        p.fullName = ResolveName(p.car, num);
        p.baseBorderColor = p.isHero ? BorderHero : BorderSubtle;
        p.baseBodyColor = p.isHero ? BgSurfaceElevated : BgSurface;

        if (p.accentBar != null) p.accentBar.color = col;
        if (p.badgeBg != null)
        {
            Color bc = p.isHero ? GoldBadge : col;
            p.badgeBg.color = new Color(bc.r, bc.g, bc.b, p.isHero ? 0.14f : 0.16f);
            p.badgeText.color = bc;
            p.badgeText.text = p.isHero ? "TU" : "P" + num;
        }
        FitName(p);
    }

    private static void FitName(HudPanel p)
    {
        if (p.nameText != null) SetFittedText(p.nameText, p.fullName, p.nameWidth);
    }

    private static void ApplyHealth(HudPanel p, float cur, float max, bool instant)
    {
        float ratio = max > 0f ? cur / max : (instant ? 1f : 0f);
        if (float.IsNaN(ratio)) ratio = 0f;
        ratio = Mathf.Clamp01(ratio);

        if (instant)
        {
            p.displayedRatio = ratio; p.ghostRatio = ratio; p.ghostHold = 0f; p.fillVelocity = 0f;
        }
        else if (ratio < p.targetRatio - 0.0001f)
        {
            p.ghostHold = 0.28f;
            p.flashDuration = 0.18f; p.flashTimer = p.flashDuration;
            p.shakeDuration = 0.20f; p.shakeTimer = p.shakeDuration;
            p.shakeAmplitude = p.isHero ? 4f : 3f;
        }
        else if (ratio > p.targetRatio + 0.0001f) p.ghostRatio = ratio;

        p.targetRatio = ratio;
        p.lowHealth = ratio > 0f && ratio <= LowHealthRatio;

        bool dead = ratio <= 0f;
        if (p.koObject.activeSelf != dead) p.koObject.SetActive(dead);

        if (p.hpText == null) return;
        int c = Mathf.Max(0, Mathf.CeilToInt(cur));
        int m = Mathf.Max(0, Mathf.CeilToInt(max));
        if (c != p.lastHp || m != p.lastMaxHp)
        {
            p.lastHp = c; p.lastMaxHp = m;
            p.hpText.text = p.isHero
                ? c + "<size=12><color=#5A6478> / " + m + "</color></size>"
                : c.ToString();
        }
        Color hc = (p.lowHealth || dead) ? DangerColor : (p.isHero ? TextPrimary : TextSecondary);
        if (p.hpText.color != hc) p.hpText.color = hc;
    }

    // ─────────── Tick ───────────
    private void TickPanel(HudPanel p, float dt)
    {
        if (p.spawnT < 1f)
        {
            p.spawnT = Mathf.Min(1f, p.spawnT + dt / SpawnDuration);
            p.group.alpha = 1f - Mathf.Pow(1f - p.spawnT, 5f);
        }

        if (!p.isHero && p.positioned)
        {
            Vector2 n = Vector2.Lerp(p.currentPos, p.targetPos, 1f - Mathf.Exp(-16f * dt));
            if ((n - p.targetPos).sqrMagnitude < 0.01f) n = p.targetPos;
            if (n != p.currentPos) { p.currentPos = n; p.root.anchoredPosition = n; }
        }

        float err = p.displayedRatio - p.targetRatio;
        if (Mathf.Abs(err) > 0.0008f || Mathf.Abs(p.fillVelocity) > 0.02f)
        {
            float acc = -SpringOmega * SpringOmega * err - 2f * SpringZeta * SpringOmega * p.fillVelocity;
            p.fillVelocity += acc * dt;
            p.displayedRatio = Mathf.Clamp(p.displayedRatio + p.fillVelocity * dt, 0f, 1.02f);
        }
        else { p.displayedRatio = p.targetRatio; p.fillVelocity = 0f; }

        if (p.ghostHold > 0f) p.ghostHold -= dt;
        else
        {
            p.ghostRatio = Mathf.Lerp(p.ghostRatio, p.targetRatio, 1f - Mathf.Exp(-8f * dt));
            if (Mathf.Abs(p.ghostRatio - p.targetRatio) < 0.0005f) p.ghostRatio = p.targetRatio;
        }

        RefreshBars(p);

        float flash = 0f;
        if (p.flashTimer > 0f)
        {
            p.flashTimer = Mathf.Max(0f, p.flashTimer - dt);
            flash = (p.flashDuration > 0f ? p.flashTimer / p.flashDuration : 0f);
            flash *= flash;
        }

        Color fillCol = p.lowHealth ? DangerColor : p.playerColor;
        if (flash > 0f) fillCol = Color.Lerp(fillCol, Color.white, flash * 0.35f);
        SetColorIfChanged(p.fillImage, fillCol);

        Color borderCol = p.baseBorderColor;
        if (p.lowHealth)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f);
            borderCol = Color.Lerp(p.baseBorderColor, DangerColor, 0.30f + 0.35f * pulse);
        }
        else if (flash > 0f) borderCol = Color.Lerp(p.baseBorderColor, new Color(0.9f, 0.5f, 0.5f, 0.5f), flash * 0.7f);
        SetColorIfChanged(p.border, borderCol);

        float shakeX = 0f;
        if (p.shakeTimer > 0f)
        {
            p.shakeTimer = Mathf.Max(0f, p.shakeTimer - dt);
            float t = p.shakeDuration > 0f ? p.shakeTimer / p.shakeDuration : 0f;
            shakeX = Mathf.Sin(Time.unscaledTime * 120f) * p.shakeAmplitude * Mathf.Pow(t, 2.4f);
            shakeX = Mathf.Round(shakeX * uiScale) / uiScale;
        }
        if (!Mathf.Approximately(shakeX, p.appliedShakeX))
        {
            p.appliedShakeX = shakeX;
            p.surface.anchoredPosition = new Vector2(shakeX, 0f);
        }
    }

    private void TickTelemetry(TelemetryDashboard td, float dt)
    {
        if (td.spawnT < 1f)
        {
            td.spawnT = Mathf.Min(1f, td.spawnT + dt / SpawnDuration);
            td.group.alpha = 1f - Mathf.Pow(1f - td.spawnT, 5f);
        }

        // ── Tachimetro ──
        float speedMs = 0f, forwardDot = 0f;
        bool drifting = false;

        if (localRigidbody != null && localCar != null)
        {
            Vector3 v = localRigidbody.linearVelocity;
            speedMs = new Vector2(v.x, v.z).magnitude;
            forwardDot = Vector3.Dot(v, localCar.transform.forward);
        }
        if (localController != null) drifting = localController.IsDrifting;

        float rawNorm = Mathf.Clamp01(speedMs / ControllerMaxSpeedMs);
        td.smoothedSpeedNorm = Mathf.Lerp(td.smoothedSpeedNorm, rawNorm, 1f - Mathf.Exp(-18f * dt));

        int kmh = Mathf.RoundToInt(td.smoothedSpeedNorm * DisplayMaxKmh);
        if (kmh != td.lastDisplayedKmh)
        {
            td.lastDisplayedKmh = kmh;
            td.speedNumberText.text = kmh.ToString();
            td.speedNumberText.color = td.smoothedSpeedNorm > 0.85f ? DangerColor : TextPrimary;
        }

        td.speedArcFill.fillAmount = (SpeedoSweepAngle / 360f) * td.smoothedSpeedNorm;
        Color gc = td.smoothedSpeedNorm < 0.60f ? TealAccent
                 : td.smoothedSpeedNorm < 0.85f ? WarmAccent : DangerColor;
        SetColorIfChanged(td.speedArcFill, gc);
        td.needlePivot.localRotation = Quaternion.Euler(0f, 0f, SpeedoStartAngle - SpeedoSweepAngle * td.smoothedSpeedNorm);

        if (forwardDot < -0.5f) { td.gearBadgeText.text = "RETRO"; td.gearBadgeText.color = DangerColor; }
        else if (speedMs < 0.35f) { td.gearBadgeText.text = "STOP"; td.gearBadgeText.color = TextMuted; }
        else { td.gearBadgeText.text = "DRIVE"; td.gearBadgeText.color = TealAccent; }

        if (td.driftChip.activeSelf != drifting) td.driftChip.SetActive(drifting);

        // ── G-Force ──
        td.smoothedG = Vector2.Lerp(td.smoothedG, td.rawG, 1f - Mathf.Exp(-14f * dt));
        Vector2 inertialG = -td.smoothedG;
        float gMag = inertialG.magnitude;

        if (gMag >= td.peakMagnitudeG)
        {
            td.peakMagnitudeG = gMag; td.peakVectorG = inertialG; td.peakHoldTimer = 2.2f;
        }
        else if (td.peakHoldTimer > 0f) td.peakHoldTimer -= dt;
        else
        {
            td.peakVectorG = Vector2.Lerp(td.peakVectorG, inertialG, 1f - Mathf.Exp(-3.0f * dt));
            td.peakMagnitudeG = td.peakVectorG.magnitude;
        }

        Vector2 clampedG = gMag > MaxDisplayedG ? inertialG.normalized * MaxDisplayedG : inertialG;
        Vector2 dotPos = (clampedG / MaxDisplayedG) * td.gMaxRadiusPx;
        td.gDotRect.anchoredPosition = dotPos;

        Color activeGColor = gMag > 2.2f ? DangerColor : gMag > 1.3f ? WarmAccent : TealAccent;
        SetColorIfChanged(td.gDotImage, activeGColor);

        float distPx = dotPos.magnitude;
        bool lineOn = distPx > 2f;
        if (td.gVectorLine.gameObject.activeSelf != lineOn) td.gVectorLine.gameObject.SetActive(lineOn);
        if (lineOn)
        {
            td.gVectorLine.sizeDelta = new Vector2(distPx, 1.3f);
            td.gVectorLine.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dotPos.y, dotPos.x) * Mathf.Rad2Deg);
            SetColorIfChanged(td.gVectorImage, new Color(activeGColor.r, activeGColor.g, activeGColor.b, 0.60f));
        }

        Vector2 clampedPeak = td.peakMagnitudeG > MaxDisplayedG
            ? td.peakVectorG.normalized * MaxDisplayedG : td.peakVectorG;
        td.gPeakDotRect.anchoredPosition = (clampedPeak / MaxDisplayedG) * td.gMaxRadiusPx;
        bool peakOn = td.peakMagnitudeG > 0.25f;
        if (td.gPeakDotRect.gameObject.activeSelf != peakOn) td.gPeakDotRect.gameObject.SetActive(peakOn);

        td.trailTimer += dt;
        if (td.trailTimer >= GTrailInterval)
        {
            td.trailTimer = 0f;
            for (int i = td.trailPositions.Length - 1; i > 0; i--) td.trailPositions[i] = td.trailPositions[i - 1];
            td.trailPositions[0] = dotPos;
        }
        for (int i = 0; i < td.gTrailDots.Length; i++) td.gTrailDots[i].anchoredPosition = td.trailPositions[i];

        // Cache strings: aggiornate solo al cambio del valore (1 decimale).
        int latT = Mathf.RoundToInt(Mathf.Abs(td.smoothedG.x) * 10f);
        if (latT != td.lastLatTenth)
        {
            td.lastLatTenth = latT;
            td.gLatValue.text = "LAT <color=#E5E9F0>" + (latT / 10f).ToString("0.0") + "G</color>";
        }
        int lonT = Mathf.RoundToInt(Mathf.Abs(td.smoothedG.y) * 10f);
        if (lonT != td.lastLonTenth)
        {
            td.lastLonTenth = lonT;
            td.gLonValue.text = "LON <color=#E5E9F0>" + (lonT / 10f).ToString("0.0") + "G</color>";
        }
        int maxT = Mathf.RoundToInt(Mathf.Min(td.peakMagnitudeG, 9.9f) * 10f);
        if (maxT != td.lastMaxTenth)
        {
            td.lastMaxTenth = maxT;
            td.gMaxValue.text = "MAX <color=#E8B44C>" + (maxT / 10f).ToString("0.0") + "G</color>";
        }
    }

    private static void SetColorIfChanged(Graphic g, Color c) { if (g.color != c) g.color = c; }

    private static void RefreshBars(HudPanel p)
    {
        float fw = BarWidth(p.displayedRatio, p.trackWidth, p.barHeight);
        float gw = BarWidth(Mathf.Max(p.ghostRatio, p.displayedRatio), p.trackWidth, p.barHeight);
        ApplyBarWidth(p.fillRect, fw, ref p.appliedFillW);
        ApplyBarWidth(p.ghostRect, gw, ref p.appliedGhostW);
    }

    private static float BarWidth(float r, float tw, float min)
    {
        if (r <= 0.0001f) return 0f;
        return Mathf.Clamp(r * tw, Mathf.Min(min, tw), tw);
    }

    private static void ApplyBarWidth(RectTransform rect, float w, ref float applied)
    {
        if (Mathf.Abs(w - applied) < 0.01f) return;
        applied = w;
        bool vis = w > 0.01f;
        if (rect.gameObject.activeSelf != vis) rect.gameObject.SetActive(vis);
        if (vis) rect.sizeDelta = new Vector2(w, 0f);
    }

    // ─────────── Build Panel ───────────
    private HudPanel BuildPanel(Transform parent, bool hero)
    {
        HudPanel p = new HudPanel
        {
            isHero = hero,
            serial = ++panelSerial,
            height = hero ? HeroHeight : TopCardHeight,
            radius = hero ? 12f : 10f,
            pad = hero ? 16f : 12f,
            barHeight = hero ? 9f : 6f,
            baseBorderColor = hero ? BorderHero : BorderSubtle,
            baseBodyColor = hero ? BgSurfaceElevated : BgSurface
        };

        float rowH = hero ? 24f : 18f;
        float topPad = hero ? 12f : 9f;
        float barBottom = hero ? 14f : 10f;
        float badgeW = hero ? 30f : 26f;
        float badgeH = hero ? 18f : 16f;
        float hpW = hero ? 118f : 38f;

        p.nameLeft = p.pad + badgeW + 8f;
        p.barLeft = p.pad;
        p.nameRightInset = p.pad + hpW + 6f;

        p.root = NewRect(hero ? "LocalPlayerHeroHUD" : "OpponentCard", parent);
        p.root.sizeDelta = new Vector2(220f, p.height);
        if (hero)
        {
            p.root.anchorMin = p.root.anchorMax = new Vector2(0f, 0f);
            p.root.pivot = new Vector2(0f, 0f);
        }
        else
        {
            p.root.anchorMin = p.root.anchorMax = new Vector2(0.5f, 1f);
            p.root.pivot = new Vector2(0.5f, 1f);
        }

        p.group = p.root.gameObject.AddComponent<CanvasGroup>();
        p.group.alpha = 0f; p.group.interactable = false; p.group.blocksRaycasts = false;
        p.root.gameObject.AddComponent<Canvas>();

        p.surface = NewRect("Surface", p.root);
        SetInsets(p.surface, 0, 0, 0, 0);
        AddShadowLayers(p.surface, p.radius, hero ? 11f : 9f);

        RectTransform br = NewRect("Border", p.surface);
        p.border = AddImg(br.gameObject, GetRoundedSprite(p.radius), p.baseBorderColor, true);
        SetInsets(br, 0, 0, 0, 0);

        p.bodyRect = NewRect("Body", p.surface);
        p.body = AddImg(p.bodyRect.gameObject, GetRoundedGradientSprite(p.radius - 1f), p.baseBodyColor, true);
        SetInsets(p.bodyRect, 1, 1, 1, 1);

        RectTransform content = NewRect("Content", p.surface);
        SetInsets(content, 0, 0, 0, 0);

        RectTransform accent = NewRect("ColorAccent", content);
        accent.anchorMin = new Vector2(0f, 0f); accent.anchorMax = new Vector2(0f, 1f);
        accent.pivot = new Vector2(0f, 0.5f);
        accent.offsetMin = new Vector2(1f, hero ? 10f : 8f);
        accent.offsetMax = new Vector2(4f, hero ? -10f : -8f);
        p.accentBar = AddImg(accent.gameObject, GetRoundedSprite(1.5f), Color.white, true);

        RectTransform pill = NewRect(hero ? "YouTag" : "PlayerTag", content);
        AnchorPill(pill, p.pad, topPad + rowH * 0.5f, badgeW, badgeH, false);
        p.badgeBg = AddImg(pill.gameObject, GetRoundedSprite(4f),
            hero ? new Color(GoldBadge.r, GoldBadge.g, GoldBadge.b, 0.14f)
                 : new Color(1f, 1f, 1f, 0.10f), true);
        p.badgeText = MakeText("BadgeText", pill, 10, FontStyle.Bold,
            hero ? GoldBadge : TextSecondary, TextAnchor.MiddleCenter);
        SetInsets(p.badgeText.rectTransform, 0, 0, 0, 0);

        p.nameText = MakeText("PlayerName", content, hero ? 14 : 12, FontStyle.Bold, TextPrimary, TextAnchor.MiddleLeft);
        AnchorTopStretch(p.nameText.rectTransform, p.nameLeft, p.nameRightInset, topPad, rowH);

        p.hpText = MakeText("HpValue", content, hero ? 17 : 12, FontStyle.Bold,
            hero ? TextPrimary : TextSecondary, TextAnchor.MiddleRight);
        p.hpText.supportRichText = hero;
        RectTransform hpR = p.hpText.rectTransform;
        hpR.anchorMin = hpR.anchorMax = new Vector2(1f, 1f);
        hpR.pivot = new Vector2(1f, 1f);
        hpR.anchoredPosition = new Vector2(-p.pad, -topPad);
        hpR.sizeDelta = new Vector2(hpW, rowH);

        RectTransform track = NewRect("HealthTrack", content);
        track.anchorMin = new Vector2(0f, 0f); track.anchorMax = new Vector2(1f, 0f);
        track.pivot = new Vector2(0.5f, 0f);
        track.offsetMin = new Vector2(p.barLeft, barBottom);
        track.offsetMax = new Vector2(-p.pad, barBottom + p.barHeight);
        AddImg(track.gameObject, GetRoundedGradientSprite(p.barHeight * 0.5f), TrackBg, true);

        p.ghostRect = CreateBarLayer("GhostBar", track, p.barHeight, GhostBarColor, out p.ghostImage);
        p.fillRect = CreateBarLayer("FillBar", track, p.barHeight, Color.white, out p.fillImage);

        p.ticks = new RectTransform[3];
        for (int i = 0; i < 3; i++)
        {
            float nx = (i + 1) * 0.25f;
            RectTransform tk = NewRect("Tick_" + (i + 1), track);
            tk.anchorMin = new Vector2(nx, 0f); tk.anchorMax = new Vector2(nx, 1f);
            tk.pivot = new Vector2(0.5f, 0.5f); tk.anchoredPosition = Vector2.zero;
            tk.sizeDelta = new Vector2(1f, 0f);
            AddImg(tk.gameObject, null, new Color(0.02f, 0.03f, 0.05f, 0.70f), false);
            p.ticks[i] = tk;
        }

        p.koRect = NewRect("KO_Overlay", content);
        SetInsets(p.koRect, 1, 1, 1, 1);
        AddImg(p.koRect.gameObject, GetRoundedSprite(p.radius - 1f), new Color(0.32f, 0.06f, 0.10f, 0.94f), true);
        p.koObject = p.koRect.gameObject;

        if (hero)
        {
            Text title = MakeText("KOTitle", p.koRect, 14, FontStyle.Bold, Color.white, TextAnchor.LowerCenter);
            title.rectTransform.anchorMin = new Vector2(0f, 0.5f); title.rectTransform.anchorMax = Vector2.one;
            title.rectTransform.offsetMin = title.rectTransform.offsetMax = Vector2.zero;
            title.text = "ELIMINATO";

            Text sub = MakeText("KOSubtitle", p.koRect, 10, FontStyle.Normal,
                new Color(1f, 0.88f, 0.88f, 0.90f), TextAnchor.UpperCenter);
            sub.rectTransform.anchorMin = Vector2.zero; sub.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            sub.rectTransform.offsetMin = sub.rectTransform.offsetMax = Vector2.zero;
            sub.text = "Respawn in corso" + Ellipsis;
        }
        else
        {
            Text ko = MakeText("KOText", p.koRect, 11, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            SetInsets(ko.rectTransform, 0, 0, 0, 0);
            ko.text = "ELIMINATO";
        }

        p.koObject.SetActive(false);
        p.root.gameObject.SetActive(!hero);
        return p;
    }

    private void AddShadowLayers(RectTransform surface, float radius, float maxExpand)
    {
        for (int i = 3; i >= 0; i--)
        {
            float t = i / 3f;
            float expand = Mathf.Lerp(maxExpand * 0.22f, maxExpand, t);
            float alpha = Mathf.Lerp(0.16f, 0.025f, t);
            RectTransform sh = NewRect("Shadow" + i, surface);
            SetInsets(sh, -expand, -expand - 2f, -expand, -expand + 2f);
            AddImg(sh.gameObject, GetRoundedSprite(radius + expand * 0.6f),
                new Color(0f, 0f, 0f, alpha), true);
        }
    }

    private TelemetryDashboard BuildTelemetryDashboard(Transform parent)
    {
        const float radius = 14f;
        const float radarD = 100f;
        const float speedoD = 124f;

        TelemetryDashboard td = new TelemetryDashboard { gMaxRadiusPx = (radarD * 0.5f) - 8f };

        td.root = NewRect("TelemetryDashboard", parent);
        td.root.anchorMin = td.root.anchorMax = new Vector2(1f, 0f);
        td.root.pivot = new Vector2(1f, 0f);
        td.root.sizeDelta = new Vector2(TelemetryWidth, TelemetryHeight);

        td.group = td.root.gameObject.AddComponent<CanvasGroup>();
        td.group.alpha = 0f; td.group.interactable = false; td.group.blocksRaycasts = false;
        td.root.gameObject.AddComponent<Canvas>();

        AddShadowLayers(td.root, radius, 11f);

        RectTransform br = NewRect("Border", td.root);
        td.border = AddImg(br.gameObject, GetRoundedSprite(radius), BorderHero, true);
        SetInsets(br, 0, 0, 0, 0);

        td.bodyRect = NewRect("Body", td.root);
        td.body = AddImg(td.bodyRect.gameObject, GetRoundedGradientSprite(radius - 1f), BgSurfaceElevated, true);
        SetInsets(td.bodyRect, 1, 1, 1, 1);

        RectTransform content = NewRect("Content", td.root);
        SetInsets(content, 16, 12, 16, 12);

        // ── G-Force ──
        RectTransform gSec = NewRect("GForceSection", content);
        gSec.anchorMin = new Vector2(0f, 0f); gSec.anchorMax = new Vector2(0f, 1f);
        gSec.pivot = new Vector2(0f, 0.5f); gSec.anchoredPosition = Vector2.zero;
        gSec.sizeDelta = new Vector2(196f, 0f);

        Text gTitle = MakeText("GTitle", gSec, 9, FontStyle.Bold, TextMuted, TextAnchor.UpperLeft);
        AnchorTopStretch(gTitle.rectTransform, 0f, 0f, 0f, 14f);
        gTitle.text = "G-FORCE";

        RectTransform radar = NewRect("GRadar", gSec);
        radar.anchorMin = radar.anchorMax = new Vector2(0f, 0f);
        radar.pivot = new Vector2(0f, 0f);
        radar.anchoredPosition = new Vector2(0f, 4f);
        radar.sizeDelta = new Vector2(radarD, radarD);
        AddImg(radar.gameObject, GetGRadarSprite(), Color.white, false);

        Text accL = MakeText("LblAcc", radar, 8, FontStyle.Bold, TextMuted, TextAnchor.UpperCenter);
        accL.rectTransform.anchorMin = accL.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        accL.rectTransform.pivot = new Vector2(0.5f, 1f);
        accL.rectTransform.anchoredPosition = new Vector2(0f, -3f);
        accL.rectTransform.sizeDelta = new Vector2(32f, 12f);
        accL.text = "ACC";

        Text brkL = MakeText("LblBrk", radar, 8, FontStyle.Bold, TextMuted, TextAnchor.LowerCenter);
        brkL.rectTransform.anchorMin = brkL.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        brkL.rectTransform.pivot = new Vector2(0.5f, 0f);
        brkL.rectTransform.anchoredPosition = new Vector2(0f, 3f);
        brkL.rectTransform.sizeDelta = new Vector2(32f, 12f);
        brkL.text = "BRK";

        td.gPlotCenter = NewRect("GPlotCenter", radar);
        td.gPlotCenter.anchorMin = td.gPlotCenter.anchorMax = new Vector2(0.5f, 0.5f);
        td.gPlotCenter.pivot = new Vector2(0.5f, 0.5f);
        td.gPlotCenter.sizeDelta = Vector2.zero;

        td.gVectorLine = NewRect("GVectorLine", td.gPlotCenter);
        td.gVectorLine.anchorMin = td.gVectorLine.anchorMax = new Vector2(0.5f, 0.5f);
        td.gVectorLine.pivot = new Vector2(0f, 0.5f);
        td.gVectorLine.anchoredPosition = Vector2.zero;
        td.gVectorLine.sizeDelta = new Vector2(10f, 1.3f);
        td.gVectorImage = AddImg(td.gVectorLine.gameObject, null, TealAccent, false);
        td.gVectorLine.gameObject.SetActive(false);

        td.gTrailDots = new RectTransform[GTrailLength];
        for (int i = GTrailLength - 1; i >= 0; i--)
        {
            float fade = 1f - (i + 1) / (float)(GTrailLength + 1);
            float size = Mathf.Lerp(2.2f, 5.5f, fade);
            RectTransform d = NewRect("GTrail_" + i, td.gPlotCenter);
            d.sizeDelta = new Vector2(size, size);
            AddImg(d.gameObject, GetRoundedSprite(size * 0.5f),
                new Color(TealAccent.r, TealAccent.g, TealAccent.b, fade * 0.30f), true);
            td.gTrailDots[i] = d;
        }

        td.gPeakDotRect = NewRect("GPeakMarker", td.gPlotCenter);
        td.gPeakDotRect.sizeDelta = new Vector2(7f, 7f);
        td.gPeakDotImage = AddImg(td.gPeakDotRect.gameObject, GetRoundedSprite(3.5f), WarmAccent, true);
        td.gPeakDotRect.gameObject.SetActive(false);

        td.gDotRect = NewRect("GActiveDot", td.gPlotCenter);
        td.gDotRect.sizeDelta = new Vector2(9f, 9f);
        td.gDotImage = AddImg(td.gDotRect.gameObject, GetRoundedSprite(4.5f), TealAccent, true);

        RectTransform stats = NewRect("GStatsColumn", gSec);
        stats.anchorMin = new Vector2(0f, 0f); stats.anchorMax = new Vector2(1f, 1f);
        stats.offsetMin = new Vector2(radarD + 12f, 8f);
        stats.offsetMax = new Vector2(0f, -20f);

        td.gLatValue = MakeText("GLatVal", stats, 11, FontStyle.Bold, TextMuted, TextAnchor.MiddleLeft);
        td.gLatValue.supportRichText = true;
        AnchorTopStretch(td.gLatValue.rectTransform, 0f, 0f, 4f, 18f);
        td.gLatValue.text = "LAT <color=#E5E9F0>0.0G</color>";

        td.gLonValue = MakeText("GLonVal", stats, 11, FontStyle.Bold, TextMuted, TextAnchor.MiddleLeft);
        td.gLonValue.supportRichText = true;
        AnchorTopStretch(td.gLonValue.rectTransform, 0f, 0f, 26f, 18f);
        td.gLonValue.text = "LON <color=#E5E9F0>0.0G</color>";

        RectTransform miniSep = NewRect("MiniSep", stats);
        miniSep.anchorMin = new Vector2(0f, 0f); miniSep.anchorMax = new Vector2(0.85f, 0f);
        miniSep.pivot = new Vector2(0f, 0f);
        miniSep.anchoredPosition = new Vector2(0f, 28f);
        miniSep.sizeDelta = new Vector2(0f, 1f);
        AddImg(miniSep.gameObject, null, DividerLine, false);

        td.gMaxValue = MakeText("GMaxVal", stats, 11, FontStyle.Bold, TextMuted, TextAnchor.LowerLeft);
        td.gMaxValue.supportRichText = true;
        td.gMaxValue.rectTransform.anchorMin = new Vector2(0f, 0f);
        td.gMaxValue.rectTransform.anchorMax = new Vector2(1f, 0f);
        td.gMaxValue.rectTransform.pivot = new Vector2(0.5f, 0f);
        td.gMaxValue.rectTransform.offsetMin = new Vector2(0f, 4f);
        td.gMaxValue.rectTransform.offsetMax = new Vector2(0f, 22f);
        td.gMaxValue.text = "MAX <color=#E8B44C>0.0G</color>";

        RectTransform vDiv = NewRect("SectionDivider", content);
        vDiv.anchorMin = new Vector2(0f, 0.08f); vDiv.anchorMax = new Vector2(0f, 0.92f);
        vDiv.pivot = new Vector2(0.5f, 0.5f);
        vDiv.anchoredPosition = new Vector2(204f, 0f);
        vDiv.sizeDelta = new Vector2(1f, 0f);
        AddImg(vDiv.gameObject, null, DividerLine, false);

        // ── Tachimetro ──
        RectTransform sSec = NewRect("SpeedometerSection", content);
        sSec.anchorMin = new Vector2(0f, 0f); sSec.anchorMax = new Vector2(1f, 1f);
        sSec.offsetMin = new Vector2(214f, 0f); sSec.offsetMax = Vector2.zero;

        RectTransform dial = NewRect("SpeedoDial", sSec);
        dial.anchorMin = dial.anchorMax = new Vector2(0.5f, 0.5f);
        dial.pivot = new Vector2(0.5f, 0.5f);
        dial.anchoredPosition = Vector2.zero;
        dial.sizeDelta = new Vector2(speedoD, speedoD);
        AddImg(dial.gameObject, GetSpeedoDialSprite(), Color.white, false);

        RectTransform arcRect = NewRect("SpeedoProgressArc", dial);
        SetInsets(arcRect, 0, 0, 0, 0);
        td.speedArcFill = arcRect.gameObject.AddComponent<Image>();
        td.speedArcFill.sprite = GetSpeedoArcSprite();
        td.speedArcFill.type = Image.Type.Filled;
        td.speedArcFill.fillMethod = Image.FillMethod.Radial360;
        td.speedArcFill.fillOrigin = (int)Image.Origin360.Bottom;
        td.speedArcFill.fillClockwise = true;
        td.speedArcFill.fillAmount = 0f;
        td.speedArcFill.color = TealAccent;
        td.speedArcFill.raycastTarget = false;
        arcRect.localRotation = Quaternion.Euler(0f, 0f, -60f);

        td.needlePivot = NewRect("NeedlePivot", dial);
        td.needlePivot.anchorMin = td.needlePivot.anchorMax = new Vector2(0.5f, 0.5f);
        td.needlePivot.pivot = new Vector2(0.5f, 0.5f);
        td.needlePivot.sizeDelta = Vector2.zero;
        td.needlePivot.localRotation = Quaternion.Euler(0f, 0f, SpeedoStartAngle);

        RectTransform needle = NewRect("Needle", td.needlePivot);
        needle.anchorMin = needle.anchorMax = new Vector2(0.5f, 0.5f);
        needle.pivot = new Vector2(0.5f, 0f);
        needle.anchoredPosition = new Vector2(0f, 6f);
        needle.sizeDelta = new Vector2(6f, (speedoD * 0.5f) - 18f);
        Image needleImg = needle.gameObject.AddComponent<Image>();
        needleImg.sprite = GetNeedleSprite();
        needleImg.type = Image.Type.Simple;
        needleImg.color = NeedleColor;
        needleImg.raycastTarget = false;

        RectTransform hub = NewRect("NeedleHub", td.needlePivot);
        hub.anchorMin = hub.anchorMax = new Vector2(0.5f, 0.5f);
        hub.pivot = new Vector2(0.5f, 0.5f);
        hub.sizeDelta = new Vector2(10f, 10f);
        AddImg(hub.gameObject, GetRoundedSprite(5f), new Color(0.10f, 0.12f, 0.16f, 1f), true);

        td.speedNumberText = MakeText("SpeedNumber", dial, 30, FontStyle.Bold, TextPrimary, TextAnchor.MiddleCenter);
        td.speedNumberText.rectTransform.anchorMin = new Vector2(0.15f, 0.34f);
        td.speedNumberText.rectTransform.anchorMax = new Vector2(0.85f, 0.74f);
        td.speedNumberText.rectTransform.offsetMin = td.speedNumberText.rectTransform.offsetMax = Vector2.zero;
        td.speedNumberText.text = "0";

        Text kmhUnit = MakeText("KmhLabel", dial, 9, FontStyle.Bold, TextMuted, TextAnchor.UpperCenter);
        kmhUnit.rectTransform.anchorMin = new Vector2(0.2f, 0.21f);
        kmhUnit.rectTransform.anchorMax = new Vector2(0.8f, 0.37f);
        kmhUnit.rectTransform.offsetMin = kmhUnit.rectTransform.offsetMax = Vector2.zero;
        kmhUnit.text = "KM/H";

        td.gearBadgeText = MakeText("GearLabel", dial, 9, FontStyle.Bold, TextMuted, TextAnchor.LowerCenter);
        td.gearBadgeText.rectTransform.anchorMin = new Vector2(0.2f, 0.05f);
        td.gearBadgeText.rectTransform.anchorMax = new Vector2(0.8f, 0.21f);
        td.gearBadgeText.rectTransform.offsetMin = td.gearBadgeText.rectTransform.offsetMax = Vector2.zero;
        td.gearBadgeText.text = "STOP";

        RectTransform drift = NewRect("DriftChip", sSec);
        AnchorPill(drift, 0f, 6f, 42f, 16f, true);
        AddImg(drift.gameObject, GetRoundedSprite(4f),
            new Color(WarmAccent.r, WarmAccent.g, WarmAccent.b, 0.90f), true);
        Text driftTxt = MakeText("DriftTxt", drift, 9, FontStyle.Bold, DarkText, TextAnchor.MiddleCenter);
        SetInsets(driftTxt.rectTransform, 0, 0, 0, 0);
        driftTxt.text = "DRIFT";
        drift.gameObject.SetActive(false);
        td.driftChip = drift.gameObject;

        td.root.gameObject.SetActive(false);
        return td;
    }

    private RectTransform CreateBarLayer(string name, Transform parent, float barH, Color color, out Image img)
    {
        RectTransform r = NewRect(name, parent);
        r.anchorMin = new Vector2(0f, 0f); r.anchorMax = new Vector2(0f, 1f);
        r.pivot = new Vector2(0f, 0.5f);
        r.anchoredPosition = Vector2.zero;
        r.sizeDelta = Vector2.zero;
        img = AddImg(r.gameObject, GetRoundedSprite(barH * 0.5f), color, true);
        return r;
    }

    // ─────────── Helper UI ───────────
    private static RectTransform NewRect(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        RectTransform r = go.GetComponent<RectTransform>();
        r.SetParent(parent, false);
        return r;
    }

    private static void SetInsets(RectTransform r, float l, float b, float rt, float t)
    {
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = new Vector2(l, b);
        r.offsetMax = new Vector2(-rt, -t);
    }

    private static void AnchorTopStretch(RectTransform r, float left, float right, float topInset, float h)
    {
        r.anchorMin = new Vector2(0f, 1f); r.anchorMax = new Vector2(1f, 1f);
        r.pivot = new Vector2(0.5f, 1f);
        r.offsetMin = new Vector2(left, -(topInset + h));
        r.offsetMax = new Vector2(-right, -topInset);
    }

    /// <summary>Pill ancorata in alto (da destra o da sinistra), centrata verticalmente.</summary>
    private static void AnchorPill(RectTransform r, float x, float yFromTop, float w, float h, bool fromRight)
    {
        float ax = fromRight ? 1f : 0f;
        r.anchorMin = r.anchorMax = new Vector2(ax, 1f);
        r.pivot = new Vector2(ax, 0.5f);
        r.anchoredPosition = new Vector2(fromRight ? -x : x, -yFromTop);
        r.sizeDelta = new Vector2(w, h);
    }

    private static Image AddImg(GameObject target, Sprite sprite, Color color, bool sliced)
    {
        Image img = target.AddComponent<Image>();
        img.sprite = sprite;
        img.type = sliced ? Image.Type.Sliced : Image.Type.Simple;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private Text MakeText(string name, Transform parent, int size, FontStyle style, Color color, TextAnchor anchor)
    {
        RectTransform r = NewRect(name, parent);
        Text t = r.gameObject.AddComponent<Text>();
        t.font = uiFont; t.fontSize = size; t.fontStyle = style;
        t.color = color; t.alignment = anchor;
        t.supportRichText = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.resizeTextForBestFit = false;
        t.raycastTarget = false;
        return t;
    }

    private static void SetFittedText(Text label, string value, float maxWidth)
    {
        label.text = value;
        if (maxWidth <= 1f || string.IsNullOrEmpty(value) || label.preferredWidth <= maxWidth) return;

        int lo = 0, hi = value.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            label.text = TrimTo(value, mid) + Ellipsis;
            if (label.preferredWidth <= maxWidth) lo = mid; else hi = mid - 1;
        }
        label.text = lo > 0 ? TrimTo(value, lo) + Ellipsis : Ellipsis;
    }

    private static string TrimTo(string v, int len)
    {
        if (len > 0 && char.IsHighSurrogate(v[len - 1])) len--;
        return v.Substring(0, len).TrimEnd();
    }

    private static Color EnsureCleanVibrantColor(Color c)
    {
        Color.RGBToHSV(c, out float h, out float s, out float v);
        if (s < 0.10f) { v = Mathf.Max(v, 0.82f); return new Color(v, v, v, 1f); }
        s = Mathf.Clamp(s, 0.55f, 0.82f);
        v = Mathf.Clamp(v, 0.78f, 0.95f);
        Color r = Color.HSVToRGB(h, s, v); r.a = 1f; return r;
    }

    // ─────────── Sprite Procedurali ───────────
    private Sprite GetRoundedSprite(float r)
    {
        int k = Mathf.RoundToInt(r * 4f);
        if (roundedSprites.TryGetValue(k, out Sprite s) && s != null) return s;
        s = BuildRoundedSprite(k * 0.25f, false);
        roundedSprites[k] = s;
        return s;
    }

    private Sprite GetRoundedGradientSprite(float r)
    {
        int k = Mathf.RoundToInt(r * 4f);
        if (roundedGradientSprites.TryGetValue(k, out Sprite s) && s != null) return s;
        s = BuildRoundedSprite(k * 0.25f, true);
        roundedGradientSprites[k] = s;
        return s;
    }

    private Sprite GetGRadarSprite() => gRadarSprite ??= BuildGRadarSprite();
    private Sprite GetSpeedoDialSprite() => speedoDialSprite ??= BuildSpeedoDialSprite();
    private Sprite GetSpeedoArcSprite() => speedoArcSprite ??= BuildSpeedoArcSprite();
    private Sprite GetNeedleSprite() => needleSprite ??= BuildNeedleSprite();

    /// <summary>Rounded rect con SDF anti-aliased; opzionalmente gradiente verticale baked-in.</summary>
    private Sprite BuildRoundedSprite(float radiusUnits, bool gradient)
    {
        int rp = Mathf.Max(1, Mathf.RoundToInt(radiusUnits * SpriteScale));
        int size = rp * 2 + 4;
        float half = size * 0.5f;
        float inner = half - rp;
        Color32[] px = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            byte c = 255;
            if (gradient)
            {
                float t = (float)y / (size - 1);
                c = (byte)Mathf.RoundToInt(Mathf.Clamp01(Mathf.Lerp(0.92f, 1.08f, t)) * 255f);
            }
            for (int x = 0; x < size; x++)
            {
                float qx = Mathf.Abs(x + 0.5f - half) - inner;
                float qy = Mathf.Abs(y + 0.5f - half) - inner;
                float ox = Mathf.Max(qx, 0f), oy = Mathf.Max(qy, 0f);
                float d = Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - rp;
                px[y * size + x] = new Color32(c, c, c, (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - d) * 255f));
            }
        }
        return MakeSprite(px, size, size, rp, SpriteScale, gradient ? "HudRoundedGrad" : "HudRounded");
    }

    private Sprite BuildGRadarSprite()
    {
        const int size = 512;
        float center = size * 0.5f;
        float maxR = center - 8f;

        Color32[] px = new Color32[size * size];
        Color bg = new Color(0.035f, 0.044f, 0.062f, 0.98f);
        Color ring = new Color(0.28f, 0.35f, 0.46f, 0.36f);
        Color outer = new Color(0.45f, 0.55f, 0.72f, 0.72f);
        Color axis = new Color(0.32f, 0.40f, 0.52f, 0.30f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) - center, dy = (y + 0.5f) - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float edge = Mathf.Clamp01(maxR - dist + 2f);
                if (edge <= 0f) { px[y * size + x] = new Color32(0, 0, 0, 0); continue; }

                Color c = bg;

                float ad = Mathf.Min(Mathf.Abs(dx), Mathf.Abs(dy));
                if (ad < 1.4f && dist < maxR - 4f) c = Color.Lerp(c, axis, 1f - ad / 1.4f);

                float d1 = Mathf.Abs(dist - maxR * 0.333f);
                float d2 = Mathf.Abs(dist - maxR * 0.666f);
                float d3 = Mathf.Abs(dist - (maxR - 2f));
                if (d1 < 1.4f) c = Color.Lerp(c, ring, 1f - d1 / 1.4f);
                if (d2 < 1.4f) c = Color.Lerp(c, ring, 1f - d2 / 1.4f);
                if (d3 < 2.0f) c = Color.Lerp(c, outer, 1f - d3 / 2.0f);

                c.a *= edge;
                px[y * size + x] = c;
            }
        }
        return MakeSprite(px, size, size, 0, SpriteScale, "GRadar");
    }

    private Sprite BuildSpeedoDialSprite()
    {
        const int size = 512;
        float center = size * 0.5f;
        float outerR = center - 8f;
        float innerTrackR = outerR - 30f;

        Color32[] px = new Color32[size * size];
        Color bg = new Color(0.035f, 0.044f, 0.062f, 0.96f);
        Color track = new Color(0.10f, 0.13f, 0.18f, 0.94f);
        Color tickMajor = new Color(0.75f, 0.80f, 0.88f, 0.80f);
        Color tickMinor = new Color(0.40f, 0.47f, 0.58f, 0.40f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) - center, dy = (y + 0.5f) - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float edge = Mathf.Clamp01(outerR - dist + 2f);
                if (edge <= 0f) { px[y * size + x] = new Color32(0, 0, 0, 0); continue; }

                Color c = bg;
                float ang = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg;
                bool inArc = Mathf.Abs(ang) <= SpeedoSweepAngle * 0.5f;

                if (inArc && dist >= innerTrackR && dist <= outerR - 6f)
                {
                    float m = Mathf.Clamp01(dist - innerTrackR + 1.5f) * Mathf.Clamp01((outerR - 6f) - dist + 1.5f);
                    c = Color.Lerp(c, track, m);
                }
                if (inArc && dist >= innerTrackR - 14f && dist <= innerTrackR - 2f)
                {
                    float step = Mathf.Abs(Mathf.Repeat(ang + 120f + 7.5f, 15f) - 7.5f);
                    bool major = Mathf.Abs(Mathf.Repeat(ang + 120f + 15f, 30f) - 15f) < 2f;
                    float half = major ? 2.2f : 1.2f;
                    float minR = major ? (innerTrackR - 14f) : (innerTrackR - 9f);
                    if (dist >= minR && step < half)
                        c = Color.Lerp(c, major ? tickMajor : tickMinor, 1f - step / half);
                }

                c.a *= edge;
                px[y * size + x] = c;
            }
        }
        return MakeSprite(px, size, size, 0, SpriteScale, "SpeedoDial");
    }

    private Sprite BuildSpeedoArcSprite()
    {
        const int size = 512;
        float center = size * 0.5f;
        float outerR = center - 14f;
        float innerR = outerR - 24f;

        Color32[] px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) - center, dy = (y + 0.5f) - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(dist - innerR + 1.5f) * Mathf.Clamp01(outerR - dist + 1.5f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }
        return MakeSprite(px, size, size, 0, SpriteScale, "SpeedoArc");
    }

    private Sprite BuildNeedleSprite()
    {
        int w = 32, h = 256;
        Color32[] px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        {
            float t = (float)y / (h - 1);
            float width = Mathf.Lerp(w * 0.42f, w * 0.06f, Mathf.Pow(t, 0.65f));
            float centerX = w * 0.5f;
            byte bright = (byte)Mathf.RoundToInt(Mathf.Lerp(0.86f, 1.0f, t) * 255f);
            for (int x = 0; x < w; x++)
            {
                float a = Mathf.Clamp01(width - Mathf.Abs(x + 0.5f - centerX));
                px[y * w + x] = new Color32(bright, bright, bright, (byte)Mathf.RoundToInt(a * 255f));
            }
        }
        return MakeSprite(px, w, h, 0, SpriteScale, "Needle");
    }

    private Sprite MakeSprite(Color32[] pixels, int w, int h, int borderPx, int ppuScale, string name)
    {
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, true, false)
        {
            name = name + "_Tex",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        tex.SetPixels32(pixels);
        tex.Apply(true, true);

        Sprite s = Sprite.Create(tex, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f),
            100f * ppuScale, 0, SpriteMeshType.FullRect,
            new Vector4(borderPx, borderPx, borderPx, borderPx));
        s.name = name;
        ownedSprites.Add(s);
        return s;
    }
}