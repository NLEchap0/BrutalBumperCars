using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>
/// HUD runtime procedurale con estetica "cockpit":
///  - Palette desaturata, ombre a strati, gradienti verticali sui pannelli.
///  - Opponenti in alto (badge discreto), hero in basso a sinistra, telemetria in basso a destra.
///  - Animazioni: EaseOutQuint per lo spawn, spring per le barre, ghost-bar con decay.
///  - Tachimetro radiale con lancetta a sprite + mozzo centrale.
///  - G-meter con radar pulito, trail denso, marker di picco.
/// </summary>
[DisallowMultipleComponent]
public class RuntimePlayersHUD : MonoBehaviour
{
    // ───────────────────────── Configurazione & Metriche ─────────────────────────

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

    // Taratura fisica
    private const float ControllerMaxSpeedMs = 24f;
    private const float DisplayMaxKmh = 160f;
    private const float MaxDisplayedG = 3.0f;
    private const int GTrailLength = 14;
    private const float GTrailInterval = 0.016f;

    // Tachimetro radiale (arco 240°)
    private const float SpeedoStartAngle = 120f;
    private const float SpeedoSweepAngle = 240f;

    // Animazioni
    private const float LowHealthRatio = 0.25f;
    private const float SpawnDuration = 0.42f;
    private const float SpringOmega = 22f;
    private const float SpringZeta = 0.70f;
    private const string Ellipsis = "\u2026";

    // ───────────────────────── Palette desaturata e fisica ─────────────────────────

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

    // Accenti "maturi": niente neon
    private static readonly Color TealAccent = new Color(0.56f, 0.76f, 0.85f, 1f);
    private static readonly Color WarmAccent = new Color(0.92f, 0.79f, 0.54f, 1f);
    private static readonly Color DangerColor = new Color(0.90f, 0.38f, 0.42f, 1f);
    private static readonly Color GoldBadge = new Color(0.90f, 0.79f, 0.55f, 1f);
    private static readonly Color NeedleColor = new Color(0.94f, 0.95f, 0.98f, 0.94f);

    private static readonly Color ShadowBase = new Color(0f, 0f, 0f, 1f);

    // ───────────────────────── Classi interne ─────────────────────────

    private sealed class HudPanel
    {
        public bool isHero;
        public int serial;
        public int rawPlayerNumber;
        public int displayIndex;

        public BumperCarHealth car;
        public string fullName = string.Empty;
        public Color playerColor = Color.white;
        public Color baseBorderColor = BorderSubtle;
        public Color baseBodyColor = BgSurface;

        public RectTransform root;
        public RectTransform surface;
        public RectTransform bodyRect;
        public RectTransform koRect;
        public CanvasGroup group;
        public Image border;
        public Image body;
        public Image accentBar;
        public Image badgeBg;
        public Text badgeText;
        public Text nameText;
        public Text hpText;
        public RectTransform ghostRect;
        public RectTransform fillRect;
        public Image ghostImage;
        public Image fillImage;
        public RectTransform[] ticks;
        public GameObject koObject;

        public float height;
        public float radius;
        public float pad;
        public float barHeight;
        public float barLeft;
        public float nameLeft;
        public float nameRightInset;
        public float width = -1f;
        public float trackWidth = 1f;
        public float nameWidth;
        public float appliedBorderW = -1f;
        public float appliedTickW = -1f;

        public float targetRatio = 1f;
        public float displayedRatio = 1f;
        public float fillVelocity;
        public float ghostRatio = 1f;
        public float ghostHold;
        public float flashTimer;
        public float flashDuration = 0.18f;
        public float shakeTimer;
        public float shakeDuration = 0.20f;
        public float shakeAmplitude = 3.5f;
        public float spawnT;
        public bool lowHealth;
        public int lastHp = -1;
        public int lastMaxHp = -1;

        public float appliedFillW = -1f;
        public float appliedGhostW = -1f;
        public float appliedShakeX;

        public bool positioned;
        public Vector2 currentPos;
        public Vector2 targetPos;
    }

    private sealed class TelemetryDashboard
    {
        public RectTransform root;
        public CanvasGroup group;
        public RectTransform bodyRect;
        public Image border;
        public Image body;

        public RectTransform gPlotCenter;
        public RectTransform gVectorLine;
        public Image gVectorImage;
        public RectTransform gDotRect;
        public Image gDotImage;
        public RectTransform gPeakDotRect;
        public Image gPeakDotImage;
        public RectTransform[] gTrailDots;
        public Text gLatValue;
        public Text gLonValue;
        public Text gMaxValue;
        public float gMaxRadiusPx;

        public Image speedArcFill;
        public RectTransform needlePivot;
        public Text speedNumberText;
        public Text gearBadgeText;
        public GameObject driftChip;

        public float spawnT;
        public float appliedBorderW = -1f;
        public Vector2 rawG;
        public Vector2 smoothedG;
        public Vector2 peakVectorG;
        public float peakMagnitudeG;
        public float peakHoldTimer;
        public float trailTimer;
        public readonly Vector2[] trailPositions = new Vector2[GTrailLength];
        public float smoothedSpeedNorm;
        public int lastDisplayedKmh = -1;
    }

    // ───────────────────────── Stato ─────────────────────────

    private readonly Dictionary<BumperCarHealth, HudPanel> remoteEntries = new Dictionary<BumperCarHealth, HudPanel>();
    private readonly List<HudPanel> sortBuffer = new List<HudPanel>();
    private readonly List<BumperCarHealth> allCarsSortBuffer = new List<BumperCarHealth>();
    private readonly List<BumperCarHealth> staleBuffer = new List<BumperCarHealth>();

    private readonly Dictionary<int, Sprite> roundedSprites = new Dictionary<int, Sprite>();
    private readonly Dictionary<int, Sprite> roundedGradientSprites = new Dictionary<int, Sprite>();
    private readonly List<Sprite> ownedSprites = new List<Sprite>();

    private Sprite gRadarSprite;
    private Sprite speedoDialSprite;
    private Sprite speedoArcSprite;
    private Sprite needleSprite;

    private Canvas rootCanvas;
    private CanvasScaler scaler;
    private RectTransform safeAreaRect;
    private RectTransform topBarContainer;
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
    private bool layoutDirty = true;
    private bool isBuilt;
    private int panelSerial;

    // ───────────────────────── Ciclo di Vita ─────────────────────────

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoBootstrap()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            return;
        if (FindFirstObjectByType<RuntimePlayersHUD>() != null)
            return;

        GameObject go = new GameObject("RuntimePlayersHUD");
        DontDestroyOnLoad(go);
        go.AddComponent<RuntimePlayersHUD>();
    }

    private void Awake()
    {
        uiFont = ResolveFont();
        BuildRootCanvas();
    }

    private void OnEnable()
    {
        foreach (BumperCarHealth car in BumperCarHealth.AllCars)
            RegisterCar(car);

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
        for (int i = 0; i < ownedSprites.Count; i++)
            DestroySpriteAndTexture(ownedSprites[i]);

        ownedSprites.Clear();
        roundedSprites.Clear();
        roundedGradientSprites.Clear();
        gRadarSprite = null;
        speedoDialSprite = null;
        speedoArcSprite = null;
        needleSprite = null;
    }

    private static void DestroySpriteAndTexture(Sprite sprite)
    {
        if (sprite == null) return;
        Texture2D tex = sprite.texture;
        Destroy(sprite);
        if (tex != null) Destroy(tex);
    }

    private void FixedUpdate()
    {
        if (localCar == null || localRigidbody == null || telemetry == null)
        {
            hasVelocitySample = false;
            return;
        }

        Vector3 currentVel = localRigidbody.linearVelocity;
        float fdt = Time.fixedDeltaTime;

        if (hasVelocitySample && fdt > 0.0001f)
        {
            Vector3 worldAccel = (currentVel - lastFixedVelocity) / fdt;
            Transform carTr = localCar.transform;
            float latG = Vector3.Dot(worldAccel, carTr.right) / 9.81f;
            float lonG = Vector3.Dot(worldAccel, carTr.forward) / 9.81f;
            telemetry.rawG = new Vector2(latG, lonG);
        }

        lastFixedVelocity = currentVel;
        hasVelocitySample = true;
    }

    private void Update()
    {
        if (!isBuilt) return;

        bool screenChanged = Screen.width != lastScreenSize.x
                             || Screen.height != lastScreenSize.y
                             || Screen.safeArea != lastSafeArea;
        if (layoutDirty || screenChanged)
            ApplyLayout();

        PruneDestroyedCars();

        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (dt <= 0f) return;

        foreach (KeyValuePair<BumperCarHealth, HudPanel> kvp in remoteEntries)
            TickPanel(kvp.Value, dt);

        if (heroPanel != null && heroPanel.root.gameObject.activeSelf)
            TickPanel(heroPanel, dt);

        if (telemetry != null && telemetry.root.gameObject.activeSelf)
            TickTelemetry(telemetry, dt);
    }

    private void PruneDestroyedCars()
    {
        staleBuffer.Clear();
        foreach (KeyValuePair<BumperCarHealth, HudPanel> kvp in remoteEntries)
        {
            if (kvp.Key == null) staleBuffer.Add(kvp.Key);
        }
        for (int i = 0; i < staleBuffer.Count; i++)
            UnregisterCar(staleBuffer[i]);
    }

    // ───────────────────────── Canvas & Layout ─────────────────────────

    private static Font ResolveFont()
    {
        Font font = Font.CreateDynamicFontFromOSFont(
            new[] { "Segoe UI", "Inter", "Roboto", "Helvetica Neue", "Arial" }, 16);
        if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return font;
    }

    private void BuildRootCanvas()
    {
        GameObject canvasObj = new GameObject("RuntimePlayersHUD_Canvas");
        canvasObj.transform.SetParent(transform, false);

        rootCanvas = canvasObj.AddComponent<Canvas>();
        rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        rootCanvas.sortingOrder = 100;
        rootCanvas.pixelPerfect = true;

        scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.referencePixelsPerUnit = 100f;

        safeAreaRect = NewRect("SafeAreaRoot", canvasObj.transform);
        SetInsets(safeAreaRect, 0f, 0f, 0f, 0f);

        topBarContainer = NewRect("TopOpponentsBar", safeAreaRect);
        topBarContainer.anchorMin = new Vector2(0.5f, 1f);
        topBarContainer.anchorMax = new Vector2(0.5f, 1f);
        topBarContainer.pivot = new Vector2(0.5f, 1f);

        heroPanel = BuildPanel(safeAreaRect, true);
        telemetry = BuildTelemetryDashboard(safeAreaRect);

        isBuilt = true;
        ApplyLayout();
    }

    private static float ComputeUiScale()
    {
        float scale = Mathf.Min(Screen.width, Screen.height) / ReferenceShortSide;
        if (Application.isMobilePlatform)
            scale *= MobileScaleBoost;
        return Mathf.Clamp(scale, MinUiScale, MaxUiScale);
    }

    private float Snap(float units) => Mathf.Round(units * uiScale) / uiScale;
    private float SnapThickness(float units) => Mathf.Max(1f, Mathf.Round(units * uiScale)) / uiScale;

    private void ApplyLayout()
    {
        layoutDirty = false;
        if (Screen.width <= 0 || Screen.height <= 0) return;

        lastSafeArea = Screen.safeArea;
        lastScreenSize = new Vector2Int(Screen.width, Screen.height);

        Rect safe = lastSafeArea;
        if (safe.width < 1f || safe.height < 1f)
            safe = new Rect(0f, 0f, Screen.width, Screen.height);

        uiScale = ComputeUiScale();
        scaler.scaleFactor = uiScale;
        rootCanvas.scaleFactor = uiScale;

        safeAreaRect.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
        safeAreaRect.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
        safeAreaRect.offsetMin = Vector2.zero;
        safeAreaRect.offsetMax = Vector2.zero;

        float usableWidth = Mathf.Max(140f, safe.width / uiScale - EdgeMargin * 2f);

        RecomputeNormalizedPlayerNumbers();
        LayoutTopOpponents(usableWidth);

        float bottomGap = 16f;
        bool fitsSideBySide = usableWidth >= (HeroWidth + TelemetryWidth + bottomGap);

        if (heroPanel != null)
        {
            float targetHeroW = fitsSideBySide
                ? Mathf.Min(HeroWidth, (usableWidth - bottomGap) * 0.45f)
                : usableWidth;

            ResizePanel(heroPanel, Snap(targetHeroW));
            heroPanel.root.anchoredPosition = new Vector2(Snap(EdgeMargin), Snap(BottomMargin));
        }

        if (telemetry != null)
        {
            float targetTelW = fitsSideBySide ? TelemetryWidth : Mathf.Min(TelemetryWidth, usableWidth);
            float telY = fitsSideBySide ? BottomMargin : (BottomMargin + HeroHeight + 12f);

            telemetry.root.sizeDelta = new Vector2(Snap(targetTelW), Snap(TelemetryHeight));
            telemetry.root.anchoredPosition = new Vector2(-Snap(EdgeMargin), Snap(telY));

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
        int byNum = a.rawPlayerNumber.CompareTo(b.rawPlayerNumber);
        return byNum != 0 ? byNum : a.serial.CompareTo(b.serial);
    }

    private static int CompareCars(BumperCarHealth a, BumperCarHealth b)
    {
        int byNum = a.PlayerNumber.CompareTo(b.PlayerNumber);
        return byNum != 0 ? byNum : a.GetInstanceID().CompareTo(b.GetInstanceID());
    }

    private void RecomputeNormalizedPlayerNumbers()
    {
        allCarsSortBuffer.Clear();
        foreach (BumperCarHealth car in BumperCarHealth.AllCars)
            if (car != null) allCarsSortBuffer.Add(car);

        allCarsSortBuffer.Sort(CompareCars);

        for (int i = 0; i < allCarsSortBuffer.Count; i++)
        {
            BumperCarHealth car = allCarsSortBuffer[i];
            int cleanNumber = i + 1;

            if (ReferenceEquals(car, localCar) && heroPanel != null)
            {
                if (heroPanel.displayIndex != cleanNumber)
                {
                    heroPanel.displayIndex = cleanNumber;
                    ApplyIdentity(heroPanel, cleanNumber);
                }
            }
            else if (remoteEntries.TryGetValue(car, out HudPanel p))
            {
                if (p.displayIndex != cleanNumber)
                {
                    p.displayIndex = cleanNumber;
                    ApplyIdentity(p, cleanNumber);
                }
            }
        }
    }

    private void LayoutTopOpponents(float usableWidth)
    {
        sortBuffer.Clear();
        foreach (KeyValuePair<BumperCarHealth, HudPanel> kvp in remoteEntries)
            sortBuffer.Add(kvp.Value);
        sortBuffer.Sort(ComparePanels);

        int count = sortBuffer.Count;
        topBarContainer.anchoredPosition = new Vector2(0f, -Snap(TopMargin));

        if (count == 0)
        {
            topBarContainer.sizeDelta = new Vector2(Snap(usableWidth), 0f);
            return;
        }

        int maxPerRow = Mathf.Max(1, Mathf.FloorToInt((usableWidth + CardSpacing) / (CardMinWidth + CardSpacing)));
        int rows = Mathf.CeilToInt(count / (float)Mathf.Min(maxPerRow, count));
        int perRow = Mathf.CeilToInt(count / (float)rows);

        float cardWidth = (usableWidth - CardSpacing * (perRow - 1)) / perRow;
        cardWidth = Snap(Mathf.Clamp(cardWidth, Mathf.Min(CardMinWidth, usableWidth), CardMaxWidth));
        float spacing = Snap(CardSpacing);
        float cardH = Snap(TopCardHeight);
        float rowStep = Snap(TopCardHeight + RowSpacing);

        topBarContainer.sizeDelta = new Vector2(Snap(usableWidth), rows * cardH + (rows - 1) * Snap(RowSpacing));

        for (int i = 0; i < count; i++)
        {
            HudPanel p = sortBuffer[i];
            int row = i / perRow;
            int col = i % perRow;
            int inRow = Mathf.Min(perRow, count - row * perRow);
            float rowWidth = inRow * cardWidth + (inRow - 1) * spacing;

            float x = Snap(-rowWidth * 0.5f + cardWidth * 0.5f + col * (cardWidth + spacing));
            float y = Snap(-row * rowStep);
            p.targetPos = new Vector2(x, y);

            ResizePanel(p, cardWidth);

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

        float borderW = SnapThickness(1f);
        if (Mathf.Abs(borderW - p.appliedBorderW) > 0.0001f)
        {
            p.appliedBorderW = borderW;
            SetInsets(p.bodyRect, borderW, borderW, borderW, borderW);
            SetInsets(p.koRect, borderW, borderW, borderW, borderW);
        }

        float tickW = SnapThickness(1f);
        if (Mathf.Abs(tickW - p.appliedTickW) > 0.0001f)
        {
            p.appliedTickW = tickW;
            for (int i = 0; i < p.ticks.Length; i++)
                p.ticks[i].sizeDelta = new Vector2(tickW, 0f);
        }
    }

    // ───────────────────────── Registrazione Veicoli ─────────────────────────

    private void RegisterCar(BumperCarHealth car)
    {
        if (!isBuilt || car == null) return;

        if (car.IsLocalPlayer)
        {
            if (remoteEntries.TryGetValue(car, out HudPanel oldRemote))
            {
                if (oldRemote.root != null) Destroy(oldRemote.root.gameObject);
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

        if (car != null)
        {
            ActivateLocalHeroBar(car);
            ActivateTelemetryDashboard();
        }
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
            localCar = null;
            localRigidbody = null;
            localController = null;
            hasVelocitySample = false;

            if (heroPanel != null)
            {
                heroPanel.car = null;
                heroPanel.root.gameObject.SetActive(false);
            }
            if (telemetry != null)
                telemetry.root.gameObject.SetActive(false);

            layoutDirty = true;
        }
    }

    private void RefreshCarRegistration(BumperCarHealth car)
    {
        if (!isBuilt || car == null) return;

        bool isCurrentlyRemote = remoteEntries.ContainsKey(car);
        bool isCurrentlyLocal = ReferenceEquals(localCar, car);

        if ((car.IsLocalPlayer && !isCurrentlyLocal) || (!car.IsLocalPlayer && !isCurrentlyRemote))
        {
            UnregisterCar(car);
            RegisterCar(car);
            return;
        }

        if (isCurrentlyLocal && heroPanel != null)
        {
            heroPanel.rawPlayerNumber = car.PlayerNumber;
            ApplyIdentity(heroPanel, heroPanel.displayIndex > 0 ? heroPanel.displayIndex : car.PlayerNumber);
        }
        else if (remoteEntries.TryGetValue(car, out HudPanel p))
        {
            p.rawPlayerNumber = car.PlayerNumber;
            ApplyIdentity(p, p.displayIndex > 0 ? p.displayIndex : car.PlayerNumber);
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

        if (!wasActive)
        {
            heroPanel.spawnT = 0f;
            heroPanel.group.alpha = 0f;
        }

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
            telemetry.spawnT = 0f;
            telemetry.group.alpha = 0f;
            telemetry.rawG = Vector2.zero;
            telemetry.smoothedG = Vector2.zero;
            telemetry.peakVectorG = Vector2.zero;
            telemetry.peakMagnitudeG = 0f;
            telemetry.smoothedSpeedNorm = 0f;
            for (int i = 0; i < telemetry.trailPositions.Length; i++)
                telemetry.trailPositions[i] = Vector2.zero;
        }
    }

    private void HandleHealthChanged(BumperCarHealth car, float current, float max)
    {
        if (!isBuilt || ReferenceEquals(car, null)) return;

        if (remoteEntries.TryGetValue(car, out HudPanel p))
            ApplyHealth(p, current, max, false);

        if (ReferenceEquals(car, localCar) && heroPanel != null && heroPanel.root.gameObject.activeSelf)
            ApplyHealth(heroPanel, current, max, false);
    }

    // ───────────────────────── Dati → UI ─────────────────────────

    private static string ResolveName(BumperCarHealth car, int cleanNumber)
    {
        string n = car.DisplayName;
        if (string.IsNullOrWhiteSpace(n))
            return "Player " + cleanNumber;
        return n.Trim().Replace('\n', ' ').Replace('\r', ' ');
    }

    private void ApplyIdentity(HudPanel p, int cleanNumber)
    {
        BumperCarHealth car = p.car;
        if (car == null) return;

        Color col = EnsureCleanVibrantColor(car.PlayerColor);
        p.playerColor = col;
        p.rawPlayerNumber = car.PlayerNumber;
        p.displayIndex = cleanNumber;
        p.fullName = ResolveName(car, cleanNumber);

        p.baseBorderColor = p.isHero ? BorderHero : BorderSubtle;
        p.baseBodyColor = p.isHero ? BgSurfaceElevated : BgSurface;

        if (p.accentBar != null)
            p.accentBar.color = col;

        if (p.badgeBg != null)
        {
            Color badgeCol = p.isHero ? GoldBadge : col;
            p.badgeBg.color = new Color(badgeCol.r, badgeCol.g, badgeCol.b, p.isHero ? 0.14f : 0.16f);
            p.badgeText.color = badgeCol;
            p.badgeText.text = p.isHero ? "TU" : "P" + cleanNumber;
        }

        FitName(p);
    }

    private static void FitName(HudPanel p)
    {
        if (p.nameText != null)
            SetFittedText(p.nameText, p.fullName, p.nameWidth);
    }

    private static void ApplyHealth(HudPanel p, float current, float max, bool instant)
    {
        float ratio = max > 0f ? current / max : (instant ? 1f : 0f);
        if (float.IsNaN(ratio)) ratio = 0f;
        ratio = Mathf.Clamp01(ratio);

        if (instant)
        {
            p.displayedRatio = ratio;
            p.ghostRatio = ratio;
            p.ghostHold = 0f;
            p.fillVelocity = 0f;
        }
        else if (ratio < p.targetRatio - 0.0001f)
        {
            p.ghostHold = 0.28f;
            p.flashDuration = 0.18f;
            p.flashTimer = p.flashDuration;
            p.shakeDuration = 0.20f;
            p.shakeTimer = p.shakeDuration;
            p.shakeAmplitude = p.isHero ? 4f : 3f;
        }
        else if (ratio > p.targetRatio + 0.0001f)
        {
            p.ghostRatio = ratio;
        }

        p.targetRatio = ratio;
        p.lowHealth = ratio > 0f && ratio <= LowHealthRatio;

        bool dead = ratio <= 0f;
        if (p.koObject.activeSelf != dead)
            p.koObject.SetActive(dead);

        if (p.hpText == null) return;

        int cur = Mathf.Max(0, Mathf.CeilToInt(current));
        int mx = Mathf.Max(0, Mathf.CeilToInt(max));
        if (cur != p.lastHp || mx != p.lastMaxHp)
        {
            p.lastHp = cur;
            p.lastMaxHp = mx;
            p.hpText.text = p.isHero
                ? cur + "<size=12><color=#5A6478> / " + mx + "</color></size>"
                : cur.ToString();
        }

        Color hpColor = (p.lowHealth || dead) ? DangerColor : (p.isHero ? TextPrimary : TextSecondary);
        if (p.hpText.color != hpColor)
            p.hpText.color = hpColor;
    }

    // ───────────────────────── Tick Animazioni ─────────────────────────

    private void TickPanel(HudPanel p, float dt)
    {
        if (p.spawnT < 1f)
        {
            p.spawnT = Mathf.Min(1f, p.spawnT + dt / SpawnDuration);
            float eased = 1f - Mathf.Pow(1f - p.spawnT, 5f); // EaseOutQuint
            p.group.alpha = eased;
        }

        if (!p.isHero && p.positioned)
        {
            Vector2 next = Vector2.Lerp(p.currentPos, p.targetPos, 1f - Mathf.Exp(-16f * dt));
            if ((next - p.targetPos).sqrMagnitude < 0.01f) next = p.targetPos;
            if (next != p.currentPos)
            {
                p.currentPos = next;
                p.root.anchoredPosition = next;
            }
        }

        // Spring per la barra principale: risposta rapida al danno, overshoot controllato.
        float err = p.displayedRatio - p.targetRatio;
        if (Mathf.Abs(err) > 0.0008f || Mathf.Abs(p.fillVelocity) > 0.02f)
        {
            float acc = -SpringOmega * SpringOmega * err - 2f * SpringZeta * SpringOmega * p.fillVelocity;
            p.fillVelocity += acc * dt;
            p.displayedRatio += p.fillVelocity * dt;
            p.displayedRatio = Mathf.Clamp(p.displayedRatio, 0f, 1.02f);
        }
        else
        {
            p.displayedRatio = p.targetRatio;
            p.fillVelocity = 0f;
        }

        // Ghost bar: hold + decay esponenziale.
        if (p.ghostHold > 0f)
        {
            p.ghostHold -= dt;
        }
        else
        {
            p.ghostRatio = Mathf.Lerp(p.ghostRatio, p.targetRatio, 1f - Mathf.Exp(-8f * dt));
            if (Mathf.Abs(p.ghostRatio - p.targetRatio) < 0.0005f)
                p.ghostRatio = p.targetRatio;
        }

        RefreshBars(p);

        float flash = 0f;
        if (p.flashTimer > 0f)
        {
            p.flashTimer = Mathf.Max(0f, p.flashTimer - dt);
            flash = p.flashDuration > 0f ? p.flashTimer / p.flashDuration : 0f;
            flash *= flash; // curva più morbida, meno "strobe"
        }

        // Flash: leggero schiarimento del fill, non flash del body.
        Color targetFill = p.lowHealth ? DangerColor : p.playerColor;
        Color fillCol = flash > 0f ? Color.Lerp(targetFill, Color.white, flash * 0.35f) : targetFill;
        SetColorIfChanged(p.fillImage, fillCol);

        // Bordo: pulse sottile su low-health.
        Color borderCol = p.baseBorderColor;
        if (p.lowHealth)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f);
            borderCol = Color.Lerp(p.baseBorderColor, DangerColor, 0.30f + 0.35f * pulse);
        }
        else if (flash > 0f)
        {
            borderCol = Color.Lerp(p.baseBorderColor, new Color(0.9f, 0.5f, 0.5f, 0.5f), flash * 0.7f);
        }
        SetColorIfChanged(p.border, borderCol);

        // Shake più rapido e più corto.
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
            float eased = 1f - Mathf.Pow(1f - td.spawnT, 5f);
            td.group.alpha = eased;
        }

        // ── Tachimetro ──
        float speedMs = 0f;
        float forwardDot = 0f;
        bool isDrifting = false;

        if (localRigidbody != null && localCar != null)
        {
            Vector3 vel = localRigidbody.linearVelocity;
            speedMs = new Vector2(vel.x, vel.z).magnitude;
            forwardDot = Vector3.Dot(vel, localCar.transform.forward);
        }
        if (localController != null)
            isDrifting = localController.IsDrifting;

        float rawNormSpeed = Mathf.Clamp01(speedMs / ControllerMaxSpeedMs);
        td.smoothedSpeedNorm = Mathf.Lerp(td.smoothedSpeedNorm, rawNormSpeed, 1f - Mathf.Exp(-18f * dt));

        int displayKmh = Mathf.RoundToInt(td.smoothedSpeedNorm * DisplayMaxKmh);
        if (displayKmh != td.lastDisplayedKmh)
        {
            td.lastDisplayedKmh = displayKmh;
            td.speedNumberText.text = displayKmh.ToString();
            td.speedNumberText.color = td.smoothedSpeedNorm > 0.85f ? DangerColor : TextPrimary;
        }

        td.speedArcFill.fillAmount = (SpeedoSweepAngle / 360f) * td.smoothedSpeedNorm;

        Color gaugeColor = td.smoothedSpeedNorm < 0.60f
            ? TealAccent
            : (td.smoothedSpeedNorm < 0.85f ? WarmAccent : DangerColor);
        SetColorIfChanged(td.speedArcFill, gaugeColor);

        float needleAngle = SpeedoStartAngle - (SpeedoSweepAngle * td.smoothedSpeedNorm);
        td.needlePivot.localRotation = Quaternion.Euler(0f, 0f, needleAngle);

        if (forwardDot < -0.5f)
        {
            td.gearBadgeText.text = "RETRO";
            td.gearBadgeText.color = DangerColor;
        }
        else if (speedMs < 0.35f)
        {
            td.gearBadgeText.text = "STOP";
            td.gearBadgeText.color = TextMuted;
        }
        else
        {
            td.gearBadgeText.text = "DRIVE";
            td.gearBadgeText.color = TealAccent;
        }

        if (td.driftChip.activeSelf != isDrifting)
            td.driftChip.SetActive(isDrifting);

        // ── G-Force ──
        td.smoothedG = Vector2.Lerp(td.smoothedG, td.rawG, 1f - Mathf.Exp(-14f * dt));

        Vector2 inertialG = -td.smoothedG;
        float gMag = inertialG.magnitude;

        if (gMag >= td.peakMagnitudeG)
        {
            td.peakMagnitudeG = gMag;
            td.peakVectorG = inertialG;
            td.peakHoldTimer = 2.2f;
        }
        else if (td.peakHoldTimer > 0f)
        {
            td.peakHoldTimer -= dt;
        }
        else
        {
            float decay = 1f - Mathf.Exp(-3.0f * dt);
            td.peakVectorG = Vector2.Lerp(td.peakVectorG, inertialG, decay);
            td.peakMagnitudeG = td.peakVectorG.magnitude;
        }

        Vector2 clampedActiveG = gMag > MaxDisplayedG ? inertialG.normalized * MaxDisplayedG : inertialG;
        Vector2 activeDotPos = (clampedActiveG / MaxDisplayedG) * td.gMaxRadiusPx;
        td.gDotRect.anchoredPosition = activeDotPos;

        Color activeGColor = gMag > 2.2f
            ? DangerColor
            : (gMag > 1.3f ? WarmAccent : TealAccent);
        SetColorIfChanged(td.gDotImage, activeGColor);

        float distPx = activeDotPos.magnitude;
        td.gVectorLine.gameObject.SetActive(distPx > 2f);
        if (distPx > 2f)
        {
            td.gVectorLine.sizeDelta = new Vector2(distPx, 1.3f);
            float angleDeg = Mathf.Atan2(activeDotPos.y, activeDotPos.x) * Mathf.Rad2Deg;
            td.gVectorLine.localRotation = Quaternion.Euler(0f, 0f, angleDeg);
            SetColorIfChanged(td.gVectorImage, new Color(activeGColor.r, activeGColor.g, activeGColor.b, 0.60f));
        }

        Vector2 clampedPeakG = td.peakMagnitudeG > MaxDisplayedG
            ? td.peakVectorG.normalized * MaxDisplayedG
            : td.peakVectorG;
        td.gPeakDotRect.anchoredPosition = (clampedPeakG / MaxDisplayedG) * td.gMaxRadiusPx;
        td.gPeakDotRect.gameObject.SetActive(td.peakMagnitudeG > 0.25f);

        td.trailTimer += dt;
        if (td.trailTimer >= GTrailInterval)
        {
            td.trailTimer = 0f;
            for (int i = td.trailPositions.Length - 1; i > 0; i--)
                td.trailPositions[i] = td.trailPositions[i - 1];
            td.trailPositions[0] = activeDotPos;
        }

        for (int i = 0; i < td.gTrailDots.Length; i++)
            td.gTrailDots[i].anchoredPosition = td.trailPositions[i];

        td.gLatValue.text = $"LAT <color=#E5E9F0>{Mathf.Abs(td.smoothedG.x):0.0}G</color>";
        td.gLonValue.text = $"LON <color=#E5E9F0>{Mathf.Abs(td.smoothedG.y):0.0}G</color>";
        td.gMaxValue.text = $"MAX <color=#E8B44C>{Mathf.Min(td.peakMagnitudeG, 9.9f):0.0}G</color>";
    }

    private static void SetColorIfChanged(Graphic graphic, Color color)
    {
        if (graphic.color != color) graphic.color = color;
    }

    private static void RefreshBars(HudPanel p)
    {
        float fillWidth = BarWidth(p.displayedRatio, p.trackWidth, p.barHeight);
        float ghostWidth = BarWidth(Mathf.Max(p.ghostRatio, p.displayedRatio), p.trackWidth, p.barHeight);
        ApplyBarWidth(p.fillRect, fillWidth, ref p.appliedFillW);
        ApplyBarWidth(p.ghostRect, ghostWidth, ref p.appliedGhostW);
    }

    private static float BarWidth(float ratio, float trackWidth, float minWidth)
    {
        if (ratio <= 0.0001f) return 0f;
        return Mathf.Clamp(ratio * trackWidth, Mathf.Min(minWidth, trackWidth), trackWidth);
    }

    private static void ApplyBarWidth(RectTransform rect, float width, ref float applied)
    {
        if (Mathf.Abs(width - applied) < 0.01f) return;
        applied = width;
        bool visible = width > 0.01f;
        if (rect.gameObject.activeSelf != visible)
            rect.gameObject.SetActive(visible);
        if (visible)
            rect.sizeDelta = new Vector2(width, 0f);
    }

    // ───────────────────────── Costruzione Pannelli ─────────────────────────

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

        float rowHeight = hero ? 24f : 18f;
        float topPad = hero ? 12f : 9f;
        float barBottom = hero ? 14f : 10f;
        float badgeW = hero ? 30f : 26f;
        float badgeH = hero ? 18f : 16f;
        float hpBlockWidth = hero ? 118f : 38f;

        p.nameLeft = p.pad + badgeW + 8f;
        p.barLeft = p.pad;
        p.nameRightInset = p.pad + hpBlockWidth + 6f;

        p.root = NewRect(hero ? "LocalPlayerHeroHUD" : "OpponentCard", parent);
        p.root.sizeDelta = new Vector2(220f, p.height);
        if (hero)
        {
            p.root.anchorMin = new Vector2(0f, 0f);
            p.root.anchorMax = new Vector2(0f, 0f);
            p.root.pivot = new Vector2(0f, 0f);
        }
        else
        {
            p.root.anchorMin = new Vector2(0.5f, 1f);
            p.root.anchorMax = new Vector2(0.5f, 1f);
            p.root.pivot = new Vector2(0.5f, 1f);
        }

        p.group = p.root.gameObject.AddComponent<CanvasGroup>();
        p.group.alpha = 0f;
        p.group.interactable = false;
        p.group.blocksRaycasts = false;
        p.root.gameObject.AddComponent<Canvas>();

        p.surface = NewRect("Surface", p.root);
        SetInsets(p.surface, 0f, 0f, 0f, 0f);

        // Ombre a strati (dietro a tutto). Alfa decrescente verso l'esterno.
        AddShadowLayers(p.surface, p.radius, hero ? 11f : 9f);

        // Bordo sottile 1px.
        RectTransform borderRect = NewRect("Border", p.surface);
        p.border = AddSliced(borderRect.gameObject, GetRoundedSprite(p.radius), p.baseBorderColor);
        SetInsets(borderRect, 0f, 0f, 0f, 0f);

        // Corpo con gradiente verticale (più chiaro in alto, più scuro in basso).
        p.bodyRect = NewRect("Body", p.surface);
        p.body = AddSliced(p.bodyRect.gameObject, GetRoundedGradientSprite(p.radius - 1f), p.baseBodyColor);
        SetInsets(p.bodyRect, 1f, 1f, 1f, 1f);

        RectTransform content = NewRect("Content", p.surface);
        SetInsets(content, 0f, 0f, 0f, 0f);

        // Accento verticale (identità colore veicolo).
        RectTransform accent = NewRect("ColorAccent", content);
        accent.anchorMin = new Vector2(0f, 0f);
        accent.anchorMax = new Vector2(0f, 1f);
        accent.pivot = new Vector2(0f, 0.5f);
        accent.offsetMin = new Vector2(1f, hero ? 10f : 8f);
        accent.offsetMax = new Vector2(4f, hero ? -10f : -8f);
        p.accentBar = AddSliced(accent.gameObject, GetRoundedSprite(1.5f), Color.white);

        // Badge discreto (bg leggerissimo, testo colorato).
        RectTransform pill = NewRect(hero ? "YouTag" : "PlayerTag", content);
        AnchorTopLeftCentered(pill, p.pad, topPad + rowHeight * 0.5f, badgeW, badgeH);
        p.badgeBg = AddSliced(pill.gameObject, GetRoundedSprite(4f),
            hero ? new Color(GoldBadge.r, GoldBadge.g, GoldBadge.b, 0.14f)
                 : new Color(1f, 1f, 1f, 0.10f));
        p.badgeText = MakeText("BadgeText", pill, 10, FontStyle.Bold,
            hero ? GoldBadge : TextSecondary, TextAnchor.MiddleCenter);
        SetInsets(p.badgeText.rectTransform, 0f, 0f, 0f, 0f);

        p.nameText = MakeText("PlayerName", content, hero ? 14 : 12, FontStyle.Bold,
            TextPrimary, TextAnchor.MiddleLeft);
        AnchorTopStretch(p.nameText.rectTransform, p.nameLeft, p.nameRightInset, topPad, rowHeight);

        p.hpText = MakeText("HpValue", content, hero ? 17 : 12, FontStyle.Bold,
            hero ? TextPrimary : TextSecondary, TextAnchor.MiddleRight);
        p.hpText.supportRichText = hero;
        RectTransform hpRect = p.hpText.rectTransform;
        hpRect.anchorMin = new Vector2(1f, 1f);
        hpRect.anchorMax = new Vector2(1f, 1f);
        hpRect.pivot = new Vector2(1f, 1f);
        hpRect.anchoredPosition = new Vector2(-p.pad, -topPad);
        hpRect.sizeDelta = new Vector2(hpBlockWidth, rowHeight);

        // Traccia salute: recessed (gradiente invertito = inset look).
        RectTransform track = NewRect("HealthTrack", content);
        track.anchorMin = new Vector2(0f, 0f);
        track.anchorMax = new Vector2(1f, 0f);
        track.pivot = new Vector2(0.5f, 0f);
        track.offsetMin = new Vector2(p.barLeft, barBottom);
        track.offsetMax = new Vector2(-p.pad, barBottom + p.barHeight);
        AddSliced(track.gameObject, GetRoundedGradientSprite(p.barHeight * 0.5f), TrackBg);

        p.ghostRect = CreateBarLayer("GhostBar", track, p.barHeight, GhostBarColor, out p.ghostImage);
        p.fillRect = CreateBarLayer("FillBar", track, p.barHeight, Color.white, out p.fillImage);

        int tickCount = 3;
        p.ticks = new RectTransform[tickCount];
        for (int i = 0; i < tickCount; i++)
        {
            float nx = (i + 1) * 0.25f;
            RectTransform tick = NewRect("Tick_" + (i + 1), track);
            tick.anchorMin = new Vector2(nx, 0f);
            tick.anchorMax = new Vector2(nx, 1f);
            tick.pivot = new Vector2(0.5f, 0.5f);
            tick.anchoredPosition = Vector2.zero;
            tick.sizeDelta = new Vector2(1f, 0f);
            AddSimple(tick.gameObject, null, new Color(0.02f, 0.03f, 0.05f, 0.70f));
            p.ticks[i] = tick;
        }

        // KO overlay: vetro rosso scuro, testo pulito.
        p.koRect = NewRect("KO_Overlay", content);
        SetInsets(p.koRect, 1f, 1f, 1f, 1f);
        AddSliced(p.koRect.gameObject, GetRoundedSprite(p.radius - 1f), new Color(0.32f, 0.06f, 0.10f, 0.94f));
        p.koObject = p.koRect.gameObject;

        if (hero)
        {
            Text title = MakeText("KOTitle", p.koRect, 14, FontStyle.Bold, Color.white, TextAnchor.LowerCenter);
            SetBox(title.rectTransform, new Vector2(0f, 0.5f), Vector2.one);
            title.text = "ELIMINATO";

            Text sub = MakeText("KOSubtitle", p.koRect, 10, FontStyle.Normal,
                new Color(1f, 0.88f, 0.88f, 0.90f), TextAnchor.UpperCenter);
            SetBox(sub.rectTransform, Vector2.zero, new Vector2(1f, 0.5f));
            sub.text = "Respawn in corso" + Ellipsis;
        }
        else
        {
            Text ko = MakeText("KOText", p.koRect, 11, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            SetInsets(ko.rectTransform, 0f, 0f, 0f, 0f);
            ko.text = "ELIMINATO";
        }

        p.koObject.SetActive(false);
        p.root.gameObject.SetActive(!hero);
        return p;
    }

    private void AddShadowLayers(RectTransform surface, float radius, float maxExpand)
    {
        // Più layer = più morbida la transizione.
        int layers = 4;
        for (int i = layers - 1; i >= 0; i--)
        {
            float t = layers > 1 ? (float)i / (layers - 1) : 1f; // 1 = ext, 0 = near
            float expand = Mathf.Lerp(maxExpand * 0.22f, maxExpand, t);
            float alpha = Mathf.Lerp(0.16f, 0.025f, t);
            RectTransform sh = NewRect("Shadow" + i, surface);
            // Shift leggermente verso il basso (luce dall'alto).
            SetInsets(sh, -expand, -expand - 2f, -expand, -expand + 2f);
            AddSliced(sh.gameObject, GetRoundedSprite(radius + expand * 0.6f),
                new Color(ShadowBase.r, ShadowBase.g, ShadowBase.b, alpha));
        }
    }

    private TelemetryDashboard BuildTelemetryDashboard(Transform parent)
    {
        const float radius = 14f;
        const float radarDiameter = 100f;
        const float speedoDiameter = 124f;

        TelemetryDashboard td = new TelemetryDashboard
        {
            gMaxRadiusPx = (radarDiameter * 0.5f) - 8f
        };

        td.root = NewRect("TelemetryDashboard", parent);
        td.root.anchorMin = new Vector2(1f, 0f);
        td.root.anchorMax = new Vector2(1f, 0f);
        td.root.pivot = new Vector2(1f, 0f);
        td.root.sizeDelta = new Vector2(TelemetryWidth, TelemetryHeight);

        td.group = td.root.gameObject.AddComponent<CanvasGroup>();
        td.group.alpha = 0f;
        td.group.interactable = false;
        td.group.blocksRaycasts = false;
        td.root.gameObject.AddComponent<Canvas>();

        AddShadowLayers(td.root, radius, 11f);

        RectTransform borderRect = NewRect("Border", td.root);
        td.border = AddSliced(borderRect.gameObject, GetRoundedSprite(radius), BorderHero);
        SetInsets(borderRect, 0f, 0f, 0f, 0f);

        td.bodyRect = NewRect("Body", td.root);
        td.body = AddSliced(td.bodyRect.gameObject, GetRoundedGradientSprite(radius - 1f), BgSurfaceElevated);
        SetInsets(td.bodyRect, 1f, 1f, 1f, 1f);

        RectTransform content = NewRect("Content", td.root);
        SetInsets(content, 16f, 12f, 16f, 12f);

        // ── G-Force ──
        RectTransform gSection = NewRect("GForceSection", content);
        gSection.anchorMin = new Vector2(0f, 0f);
        gSection.anchorMax = new Vector2(0f, 1f);
        gSection.pivot = new Vector2(0f, 0.5f);
        gSection.anchoredPosition = Vector2.zero;
        gSection.sizeDelta = new Vector2(196f, 0f);

        Text gTitle = MakeText("GTitle", gSection, 9, FontStyle.Bold, TextMuted, TextAnchor.UpperLeft);
        AnchorTopStretch(gTitle.rectTransform, 0f, 0f, 0f, 14f);
        gTitle.text = "G-FORCE";

        RectTransform radarRect = NewRect("GRadar", gSection);
        radarRect.anchorMin = new Vector2(0f, 0f);
        radarRect.anchorMax = new Vector2(0f, 0f);
        radarRect.pivot = new Vector2(0f, 0f);
        radarRect.anchoredPosition = new Vector2(0f, 4f);
        radarRect.sizeDelta = new Vector2(radarDiameter, radarDiameter);
        AddSimple(radarRect.gameObject, GetGRadarSprite(), Color.white);

        Text accLabel = MakeText("LblAcc", radarRect, 8, FontStyle.Bold, TextMuted, TextAnchor.UpperCenter);
        accLabel.rectTransform.anchorMin = new Vector2(0.5f, 1f);
        accLabel.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        accLabel.rectTransform.pivot = new Vector2(0.5f, 1f);
        accLabel.rectTransform.anchoredPosition = new Vector2(0f, -3f);
        accLabel.rectTransform.sizeDelta = new Vector2(32f, 12f);
        accLabel.text = "ACC";

        Text brkLabel = MakeText("LblBrk", radarRect, 8, FontStyle.Bold, TextMuted, TextAnchor.LowerCenter);
        brkLabel.rectTransform.anchorMin = new Vector2(0.5f, 0f);
        brkLabel.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        brkLabel.rectTransform.pivot = new Vector2(0.5f, 0f);
        brkLabel.rectTransform.anchoredPosition = new Vector2(0f, 3f);
        brkLabel.rectTransform.sizeDelta = new Vector2(32f, 12f);
        brkLabel.text = "BRK";

        td.gPlotCenter = NewRect("GPlotCenter", radarRect);
        td.gPlotCenter.anchorMin = new Vector2(0.5f, 0.5f);
        td.gPlotCenter.anchorMax = new Vector2(0.5f, 0.5f);
        td.gPlotCenter.pivot = new Vector2(0.5f, 0.5f);
        td.gPlotCenter.sizeDelta = Vector2.zero;

        td.gVectorLine = NewRect("GVectorLine", td.gPlotCenter);
        td.gVectorLine.anchorMin = new Vector2(0.5f, 0.5f);
        td.gVectorLine.anchorMax = new Vector2(0.5f, 0.5f);
        td.gVectorLine.pivot = new Vector2(0f, 0.5f);
        td.gVectorLine.anchoredPosition = Vector2.zero;
        td.gVectorLine.sizeDelta = new Vector2(10f, 1.3f);
        td.gVectorImage = AddSimple(td.gVectorLine.gameObject, null, TealAccent);
        td.gVectorLine.gameObject.SetActive(false);

        td.gTrailDots = new RectTransform[GTrailLength];
        for (int i = GTrailLength - 1; i >= 0; i--)
        {
            float fade = 1f - ((float)(i + 1) / (GTrailLength + 1));
            float size = Mathf.Lerp(2.2f, 5.5f, fade);
            RectTransform trDot = NewRect("GTrail_" + i, td.gPlotCenter);
            trDot.sizeDelta = new Vector2(size, size);
            AddSliced(trDot.gameObject, GetRoundedSprite(size * 0.5f),
                new Color(TealAccent.r, TealAccent.g, TealAccent.b, fade * 0.30f));
            td.gTrailDots[i] = trDot;
        }

        td.gPeakDotRect = NewRect("GPeakMarker", td.gPlotCenter);
        td.gPeakDotRect.sizeDelta = new Vector2(7f, 7f);
        td.gPeakDotImage = AddSliced(td.gPeakDotRect.gameObject, GetRoundedSprite(3.5f), WarmAccent);
        td.gPeakDotRect.gameObject.SetActive(false);

        td.gDotRect = NewRect("GActiveDot", td.gPlotCenter);
        td.gDotRect.sizeDelta = new Vector2(9f, 9f);
        td.gDotImage = AddSliced(td.gDotRect.gameObject, GetRoundedSprite(4.5f), TealAccent);

        RectTransform gStatsCol = NewRect("GStatsColumn", gSection);
        gStatsCol.anchorMin = new Vector2(0f, 0f);
        gStatsCol.anchorMax = new Vector2(1f, 1f);
        gStatsCol.offsetMin = new Vector2(radarDiameter + 12f, 8f);
        gStatsCol.offsetMax = new Vector2(0f, -20f);

        td.gLatValue = MakeText("GLatVal", gStatsCol, 11, FontStyle.Bold, TextMuted, TextAnchor.MiddleLeft);
        td.gLatValue.supportRichText = true;
        AnchorTopStretch(td.gLatValue.rectTransform, 0f, 0f, 4f, 18f);
        td.gLatValue.text = "LAT <color=#E5E9F0>0.0G</color>";

        td.gLonValue = MakeText("GLonVal", gStatsCol, 11, FontStyle.Bold, TextMuted, TextAnchor.MiddleLeft);
        td.gLonValue.supportRichText = true;
        AnchorTopStretch(td.gLonValue.rectTransform, 0f, 0f, 26f, 18f);
        td.gLonValue.text = "LON <color=#E5E9F0>0.0G</color>";

        RectTransform miniSep = NewRect("MiniSep", gStatsCol);
        miniSep.anchorMin = new Vector2(0f, 0f);
        miniSep.anchorMax = new Vector2(0.85f, 0f);
        miniSep.pivot = new Vector2(0f, 0f);
        miniSep.anchoredPosition = new Vector2(0f, 28f);
        miniSep.sizeDelta = new Vector2(0f, 1f);
        AddSimple(miniSep.gameObject, null, DividerLine);

        td.gMaxValue = MakeText("GMaxVal", gStatsCol, 11, FontStyle.Bold, TextMuted, TextAnchor.LowerLeft);
        td.gMaxValue.supportRichText = true;
        td.gMaxValue.rectTransform.anchorMin = new Vector2(0f, 0f);
        td.gMaxValue.rectTransform.anchorMax = new Vector2(1f, 0f);
        td.gMaxValue.rectTransform.pivot = new Vector2(0.5f, 0f);
        td.gMaxValue.rectTransform.offsetMin = new Vector2(0f, 4f);
        td.gMaxValue.rectTransform.offsetMax = new Vector2(0f, 22f);
        td.gMaxValue.text = "MAX <color=#E8B44C>0.0G</color>";

        // Divisore verticale.
        RectTransform vDiv = NewRect("SectionDivider", content);
        vDiv.anchorMin = new Vector2(0f, 0.08f);
        vDiv.anchorMax = new Vector2(0f, 0.92f);
        vDiv.pivot = new Vector2(0.5f, 0.5f);
        vDiv.anchoredPosition = new Vector2(204f, 0f);
        vDiv.sizeDelta = new Vector2(1f, 0f);
        AddSimple(vDiv.gameObject, null, DividerLine);

        // ── Tachimetro ──
        RectTransform speedSection = NewRect("SpeedometerSection", content);
        speedSection.anchorMin = new Vector2(0f, 0f);
        speedSection.anchorMax = new Vector2(1f, 1f);
        speedSection.offsetMin = new Vector2(214f, 0f);
        speedSection.offsetMax = Vector2.zero;

        RectTransform dialRect = NewRect("SpeedoDial", speedSection);
        dialRect.anchorMin = new Vector2(0.5f, 0.5f);
        dialRect.anchorMax = new Vector2(0.5f, 0.5f);
        dialRect.pivot = new Vector2(0.5f, 0.5f);
        dialRect.anchoredPosition = Vector2.zero;
        dialRect.sizeDelta = new Vector2(speedoDiameter, speedoDiameter);
        AddSimple(dialRect.gameObject, GetSpeedoDialSprite(), Color.white);

        RectTransform arcRect = NewRect("SpeedoProgressArc", dialRect);
        StretchFull(arcRect);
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

        // Lancetta: sprite conica + mozzo.
        td.needlePivot = NewRect("NeedlePivot", dialRect);
        td.needlePivot.anchorMin = new Vector2(0.5f, 0.5f);
        td.needlePivot.anchorMax = new Vector2(0.5f, 0.5f);
        td.needlePivot.pivot = new Vector2(0.5f, 0.5f);
        td.needlePivot.sizeDelta = Vector2.zero;
        td.needlePivot.localRotation = Quaternion.Euler(0f, 0f, SpeedoStartAngle);

        RectTransform needle = NewRect("Needle", td.needlePivot);
        needle.anchorMin = new Vector2(0.5f, 0.5f);
        needle.anchorMax = new Vector2(0.5f, 0.5f);
        needle.pivot = new Vector2(0.5f, 0f);
        needle.anchoredPosition = new Vector2(0f, 6f);
        needle.sizeDelta = new Vector2(6f, (speedoDiameter * 0.5f) - 18f);
        Image needleImg = needle.gameObject.AddComponent<Image>();
        needleImg.sprite = GetNeedleSprite();
        needleImg.type = Image.Type.Simple;
        needleImg.color = NeedleColor;
        needleImg.raycastTarget = false;

        RectTransform hub = NewRect("NeedleHub", td.needlePivot);
        hub.anchorMin = new Vector2(0.5f, 0.5f);
        hub.anchorMax = new Vector2(0.5f, 0.5f);
        hub.pivot = new Vector2(0.5f, 0.5f);
        hub.sizeDelta = new Vector2(10f, 10f);
        AddSliced(hub.gameObject, GetRoundedSprite(5f), new Color(0.10f, 0.12f, 0.16f, 1f));

        td.speedNumberText = MakeText("SpeedNumber", dialRect, 30, FontStyle.Bold,
            TextPrimary, TextAnchor.MiddleCenter);
        td.speedNumberText.rectTransform.anchorMin = new Vector2(0.15f, 0.34f);
        td.speedNumberText.rectTransform.anchorMax = new Vector2(0.85f, 0.74f);
        td.speedNumberText.rectTransform.offsetMin = Vector2.zero;
        td.speedNumberText.rectTransform.offsetMax = Vector2.zero;
        td.speedNumberText.text = "0";

        Text kmhUnit = MakeText("KmhLabel", dialRect, 9, FontStyle.Bold, TextMuted, TextAnchor.UpperCenter);
        kmhUnit.rectTransform.anchorMin = new Vector2(0.2f, 0.21f);
        kmhUnit.rectTransform.anchorMax = new Vector2(0.8f, 0.37f);
        kmhUnit.rectTransform.offsetMin = Vector2.zero;
        kmhUnit.rectTransform.offsetMax = Vector2.zero;
        kmhUnit.text = "KM/H";

        td.gearBadgeText = MakeText("GearLabel", dialRect, 9, FontStyle.Bold, TextMuted, TextAnchor.LowerCenter);
        td.gearBadgeText.rectTransform.anchorMin = new Vector2(0.2f, 0.05f);
        td.gearBadgeText.rectTransform.anchorMax = new Vector2(0.8f, 0.21f);
        td.gearBadgeText.rectTransform.offsetMin = Vector2.zero;
        td.gearBadgeText.rectTransform.offsetMax = Vector2.zero;
        td.gearBadgeText.text = "STOP";

        RectTransform driftObj = NewRect("DriftChip", speedSection);
        AnchorTopRightCentered(driftObj, 0f, 6f, 42f, 16f);
        AddSliced(driftObj.gameObject, GetRoundedSprite(4f), new Color(WarmAccent.r, WarmAccent.g, WarmAccent.b, 0.90f));
        Text driftTxt = MakeText("DriftTxt", driftObj, 9, FontStyle.Bold, DarkText, TextAnchor.MiddleCenter);
        SetInsets(driftTxt.rectTransform, 0f, 0f, 0f, 0f);
        driftTxt.text = "DRIFT";
        driftObj.gameObject.SetActive(false);
        td.driftChip = driftObj.gameObject;

        td.root.gameObject.SetActive(false);
        return td;
    }

    private RectTransform CreateBarLayer(string layerName, Transform parent, float barHeight, Color color, out Image image)
    {
        RectTransform rect = NewRect(layerName, parent);
        rect.anchorMin = new Vector2(0f, 0f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
        image = AddSliced(rect.gameObject, GetRoundedSprite(barHeight * 0.5f), color);
        return rect;
    }

    // ───────────────────────── Helper UI ─────────────────────────

    private static RectTransform NewRect(string objectName, Transform parent)
    {
        GameObject go = new GameObject(objectName, typeof(RectTransform));
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    private static void StretchFull(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void SetInsets(RectTransform rect, float left, float bottom, float right, float top)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(-right, -top);
    }

    private static void SetBox(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void AnchorTopStretch(RectTransform rect, float left, float right, float topInset, float height)
    {
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.offsetMin = new Vector2(left, -(topInset + height));
        rect.offsetMax = new Vector2(-right, -topInset);
    }

    private static void AnchorTopLeftCentered(RectTransform rect, float x, float yFromTop, float width, float height)
    {
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = new Vector2(x, -yFromTop);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static void AnchorTopRightCentered(RectTransform rect, float x, float yFromTop, float width, float height)
    {
        rect.anchorMin = new Vector2(1f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(1f, 0.5f);
        rect.anchoredPosition = new Vector2(-x, -yFromTop);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static Image AddSliced(GameObject target, Sprite sprite, Color color)
    {
        Image img = target.AddComponent<Image>();
        img.sprite = sprite;
        img.type = Image.Type.Sliced;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private static Image AddSimple(GameObject target, Sprite sprite, Color color)
    {
        Image img = target.AddComponent<Image>();
        img.sprite = sprite;
        img.type = Image.Type.Simple;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private Text MakeText(string objectName, Transform parent, int size, FontStyle style, Color color, TextAnchor anchor)
    {
        RectTransform rect = NewRect(objectName, parent);
        Text txt = rect.gameObject.AddComponent<Text>();
        txt.font = uiFont;
        txt.fontSize = size;
        txt.fontStyle = style;
        txt.color = color;
        txt.alignment = anchor;
        txt.supportRichText = false;
        txt.horizontalOverflow = HorizontalWrapMode.Overflow;
        txt.verticalOverflow = VerticalWrapMode.Overflow;
        txt.resizeTextForBestFit = false;
        txt.raycastTarget = false;
        return txt;
    }

    private static void SetFittedText(Text label, string value, float maxWidth)
    {
        label.text = value;
        if (maxWidth <= 1f || string.IsNullOrEmpty(value) || label.preferredWidth <= maxWidth)
            return;

        int lo = 0;
        int hi = value.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            label.text = TrimTo(value, mid) + Ellipsis;
            if (label.preferredWidth <= maxWidth) lo = mid;
            else hi = mid - 1;
        }
        label.text = lo > 0 ? TrimTo(value, lo) + Ellipsis : Ellipsis;
    }

    private static string TrimTo(string value, int length)
    {
        if (length > 0 && char.IsHighSurrogate(value[length - 1]))
            length--;
        return value.Substring(0, length).TrimEnd();
    }

    private static Color EnsureCleanVibrantColor(Color c)
    {
        Color.RGBToHSV(c, out float h, out float s, out float v);
        if (s < 0.10f)
        {
            v = Mathf.Max(v, 0.82f);
            return new Color(v, v, v, 1f);
        }
        s = Mathf.Clamp(s, 0.55f, 0.82f);
        v = Mathf.Clamp(v, 0.78f, 0.95f);
        Color result = Color.HSVToRGB(h, s, v);
        result.a = 1f;
        return result;
    }

    // ───────────────────────── Sprite Procedurali ─────────────────────────

    private Sprite GetRoundedSprite(float radiusUnits)
    {
        int key = Mathf.RoundToInt(radiusUnits * 4f);
        if (roundedSprites.TryGetValue(key, out Sprite cached) && cached != null)
            return cached;
        Sprite sprite = BuildRoundedSprite(key * 0.25f);
        roundedSprites[key] = sprite;
        return sprite;
    }

    private Sprite GetRoundedGradientSprite(float radiusUnits)
    {
        int key = Mathf.RoundToInt(radiusUnits * 4f);
        if (roundedGradientSprites.TryGetValue(key, out Sprite cached) && cached != null)
            return cached;
        Sprite sprite = BuildRoundedGradientSprite(key * 0.25f);
        roundedGradientSprites[key] = sprite;
        return sprite;
    }

    private Sprite GetGRadarSprite()
    {
        if (gRadarSprite == null) gRadarSprite = BuildGRadarSprite();
        return gRadarSprite;
    }

    private Sprite GetSpeedoDialSprite()
    {
        if (speedoDialSprite == null) speedoDialSprite = BuildSpeedoDialSprite();
        return speedoDialSprite;
    }

    private Sprite GetSpeedoArcSprite()
    {
        if (speedoArcSprite == null) speedoArcSprite = BuildSpeedoArcSprite();
        return speedoArcSprite;
    }

    private Sprite GetNeedleSprite()
    {
        if (needleSprite == null) needleSprite = BuildNeedleSprite();
        return needleSprite;
    }

    private Sprite BuildRoundedSprite(float radiusUnits)
    {
        int radiusPx = Mathf.Max(1, Mathf.RoundToInt(radiusUnits * SpriteScale));
        int size = radiusPx * 2 + 4;
        float half = size * 0.5f;
        float inner = half - radiusPx;

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float qx = Mathf.Abs(x + 0.5f - half) - inner;
                float qy = Mathf.Abs(y + 0.5f - half) - inner;
                float ox = Mathf.Max(qx, 0f);
                float oy = Mathf.Max(qy, 0f);
                float d = Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - radiusPx;
                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - d) * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }

        return MakeSprite(pixels, size, size, radiusPx, SpriteScale, "HudRounded");
    }

    /// <summary>
    /// Rounded rect con gradiente verticale baked-in: più chiaro in alto, più scuro in basso.
    /// Il tint moltiplicativo manterrà la profondità (usato per il "glass" dei pannelli).
    /// </summary>
    private Sprite BuildRoundedGradientSprite(float radiusUnits)
    {
        int radiusPx = Mathf.Max(1, Mathf.RoundToInt(radiusUnits * SpriteScale));
        int size = radiusPx * 2 + 4;
        float half = size * 0.5f;
        float inner = half - radiusPx;

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            float t = (float)y / (size - 1); // 0 bottom, 1 top
            // Highlight in alto, leggera caduta verso il basso.
            float brightness = Mathf.Lerp(0.92f, 1.08f, t);
            byte c = (byte)Mathf.RoundToInt(Mathf.Clamp01(brightness) * 255f);

            for (int x = 0; x < size; x++)
            {
                float qx = Mathf.Abs(x + 0.5f - half) - inner;
                float qy = Mathf.Abs(y + 0.5f - half) - inner;
                float ox = Mathf.Max(qx, 0f);
                float oy = Mathf.Max(qy, 0f);
                float d = Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - radiusPx;
                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - d) * 255f);
                pixels[y * size + x] = new Color32(c, c, c, a);
            }
        }

        return MakeSprite(pixels, size, size, radiusPx, SpriteScale, "HudRoundedGrad");
    }

    private Sprite BuildGRadarSprite()
    {
        const int size = 512;
        float center = size * 0.5f;
        float maxR = center - 8f;

        Color32[] pixels = new Color32[size * size];
        Color bgCol = new Color(0.035f, 0.044f, 0.062f, 0.98f);
        Color ringCol = new Color(0.28f, 0.35f, 0.46f, 0.36f);
        Color outerRimCol = new Color(0.45f, 0.55f, 0.72f, 0.72f);
        Color axisCol = new Color(0.32f, 0.40f, 0.52f, 0.30f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) - center;
                float dy = (y + 0.5f) - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);

                float edgeAlpha = Mathf.Clamp01(maxR - dist + 2f);
                if (edgeAlpha <= 0f)
                {
                    pixels[y * size + x] = new Color32(0, 0, 0, 0);
                    continue;
                }

                Color c = bgCol;

                // Crosshair
                float axisDist = Mathf.Min(Mathf.Abs(dx), Mathf.Abs(dy));
                if (axisDist < 1.4f && dist < maxR - 4f)
                    c = Color.Lerp(c, axisCol, 1f - (axisDist / 1.4f));

                // Ring 33% / 66% / 100%
                float d1 = Mathf.Abs(dist - maxR * 0.333f);
                float d2 = Mathf.Abs(dist - maxR * 0.666f);
                float d3 = Mathf.Abs(dist - (maxR - 2f));
                if (d1 < 1.4f) c = Color.Lerp(c, ringCol, 1f - d1 / 1.4f);
                if (d2 < 1.4f) c = Color.Lerp(c, ringCol, 1f - d2 / 1.4f);
                if (d3 < 2.0f) c = Color.Lerp(c, outerRimCol, 1f - d3 / 2.0f);

                c.a *= edgeAlpha;
                pixels[y * size + x] = c;
            }
        }

        return MakeSprite(pixels, size, size, 0, SpriteScale, "GRadar");
    }

    private Sprite BuildSpeedoDialSprite()
    {
        const int size = 512;
        float center = size * 0.5f;
        float outerR = center - 8f;
        float innerTrackR = outerR - 30f;

        Color32[] pixels = new Color32[size * size];
        Color bgDisc = new Color(0.035f, 0.044f, 0.062f, 0.96f);
        Color trackBg = new Color(0.10f, 0.13f, 0.18f, 0.94f);
        Color tickMajor = new Color(0.75f, 0.80f, 0.88f, 0.80f);
        Color tickMinor = new Color(0.40f, 0.47f, 0.58f, 0.40f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) - center;
                float dy = (y + 0.5f) - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);

                float edgeAlpha = Mathf.Clamp01(outerR - dist + 2f);
                if (edgeAlpha <= 0f)
                {
                    pixels[y * size + x] = new Color32(0, 0, 0, 0);
                    continue;
                }

                Color c = bgDisc;

                float angleFromTop = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg;
                bool inArcRange = Mathf.Abs(angleFromTop) <= (SpeedoSweepAngle * 0.5f);

                if (inArcRange && dist >= innerTrackR && dist <= outerR - 6f)
                {
                    float ringMask = Mathf.Clamp01(dist - innerTrackR + 1.5f) * Mathf.Clamp01((outerR - 6f) - dist + 1.5f);
                    c = Color.Lerp(c, trackBg, ringMask);
                }

                if (inArcRange && dist >= innerTrackR - 14f && dist <= innerTrackR - 2f)
                {
                    float step = Mathf.Abs(Mathf.Repeat(angleFromTop + 120f + 7.5f, 15f) - 7.5f);
                    bool isMajor = Mathf.Abs(Mathf.Repeat(angleFromTop + 120f + 15f, 30f) - 15f) < 2f;
                    float halfThick = isMajor ? 2.2f : 1.2f;
                    float minTickR = isMajor ? (innerTrackR - 14f) : (innerTrackR - 9f);

                    if (dist >= minTickR && step < halfThick)
                        c = Color.Lerp(c, isMajor ? tickMajor : tickMinor, 1f - (step / halfThick));
                }

                c.a *= edgeAlpha;
                pixels[y * size + x] = c;
            }
        }

        return MakeSprite(pixels, size, size, 0, SpriteScale, "SpeedoDial");
    }

    private Sprite BuildSpeedoArcSprite()
    {
        const int size = 512;
        float center = size * 0.5f;
        float outerR = center - 14f;
        float innerR = outerR - 24f;

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) - center;
                float dy = (y + 0.5f) - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(dist - innerR + 1.5f) * Mathf.Clamp01(outerR - dist + 1.5f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }

        return MakeSprite(pixels, size, size, 0, SpriteScale, "SpeedoArc");
    }

    /// <summary>
    /// Lancetta affusolata: larga alla base, sottile alla punta, con leggera anti-alias sui bordi.
    /// </summary>
    private Sprite BuildNeedleSprite()
    {
        int w = 32;
        int h = 256;
        Color32[] pixels = new Color32[w * h];

        for (int y = 0; y < h; y++)
        {
            float t = (float)y / (h - 1); // 0 = base (bottom), 1 = punta (top)
            float width = Mathf.Lerp(w * 0.42f, w * 0.06f, Mathf.Pow(t, 0.65f));
            float centerX = w * 0.5f;
            // Leggero "glow" del corpo: brightness scala verso la punta.
            float brightness = Mathf.Lerp(0.86f, 1.0f, t);

            for (int x = 0; x < w; x++)
            {
                float dx = Mathf.Abs(x + 0.5f - centerX);
                float a = Mathf.Clamp01(width - dx);
                byte alpha = (byte)Mathf.RoundToInt(a * 255f);
                byte c = (byte)Mathf.RoundToInt(brightness * 255f);
                pixels[y * w + x] = new Color32(c, c, c, alpha);
            }
        }

        return MakeSprite(pixels, w, h, 0, SpriteScale, "Needle");
    }

    private Sprite MakeSprite(Color32[] pixels, int width, int height, int borderPx, int pixelsPerUnitScale, string spriteName)
    {
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, true, false);
        tex.name = spriteName + "_Tex";
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        tex.SetPixels32(pixels);
        tex.Apply(true, true);

        Sprite sprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, width, height),
            new Vector2(0.5f, 0.5f),
            100f * pixelsPerUnitScale,
            0,
            SpriteMeshType.FullRect,
            new Vector4(borderPx, borderPx, borderPx, borderPx));
        sprite.name = spriteName;

        ownedSprites.Add(sprite);
        return sprite;
    }
}