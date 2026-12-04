using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>
/// HUD runtime completa e 100% procedurale ad alta fedeltà:
///  - In alto: griglia adattiva delle card scuderia/salute di tutti i giocatori.
///  - In basso a sinistra: modulo integrità veicolo ("Hero") con barra segmentata e specular bevel.
///  - In basso a destra: plancia telemetrica FIA/F1 con G-Force Radar vettoriale,
///    Shift-Light LED bar e Tachimetro radiale con redline, scala numerica e lancetta con mozzo.
/// </summary>
[DisallowMultipleComponent]
public class RuntimePlayersHUD : MonoBehaviour
{
    // ───────────────────────── Design Tokens ─────────────────────────

    private const float ReferenceShortSide = 1080f;
    private const float MobileScaleBoost = 1.35f;
    private const float MinUiScale = 0.75f;
    private const float MaxUiScale = 6f;

    // Layout (unità canvas)
    private const float EdgeMargin = 22f;
    private const float TopMargin = 16f;
    private const float BottomMargin = 22f;
    private const float TopCardHeight = 62f;
    private const float CardMinWidth = 188f;
    private const float CardMaxWidth = 248f;
    private const float CardSpacing = 10f;
    private const float RowSpacing = 10f;
    private const float HeroWidth = 368f;
    private const float HeroHeight = 82f;
    private const float TelemetryWidth = 426f;
    private const float TelemetryHeight = 174f;

    // Ombre e supersampling
    private const float ShadowBlur = 18f;
    private const float ShadowOffsetY = 6f;
    private const int SpriteScale = 4;
    private const int ShadowSpriteScale = 2;

    // Taratura fisica (BumperCarController: MaxForwardSpeed = 24 m/s)
    private const float ControllerMaxSpeedMs = 24f;
    private const float DisplayMaxKmh = 160f;
    private const float MaxDisplayedG = 3.0f;
    private const int GTrailLength = 14;
    private const int ShiftLedCount = 10;

    // Tachimetro radiale (arco 240°: da +120° in basso a sinistra a -120° in basso a destra)
    private const float SpeedoStartAngle = 120f;
    private const float SpeedoSweepAngle = 240f;

    // Comportamento
    private const float LowHealthRatio = 0.25f;
    private const float SpawnDuration = 0.28f;
    private const string Ellipsis = "\u2026";

    // Palette Motorsport & Vetro Fumé
    private static readonly Color GoldColor = new Color(1.00f, 0.80f, 0.18f, 1f);
    private static readonly Color CyanAccent = new Color(0.10f, 0.86f, 1.00f, 1f);
    private static readonly Color EmeraldAccent = new Color(0.16f, 0.92f, 0.56f, 1f);
    private static readonly Color AmberAccent = new Color(1.00f, 0.65f, 0.12f, 1f);
    private static readonly Color CrimsonAccent = new Color(1.00f, 0.20f, 0.28f, 1f);

    private static readonly Color BodyRemote = new Color(0.055f, 0.068f, 0.098f, 0.93f);
    private static readonly Color BodyLocal = new Color(0.072f, 0.092f, 0.135f, 0.96f);
    private static readonly Color BodyTelemetry = new Color(0.048f, 0.060f, 0.088f, 0.96f);
    private static readonly Color GlassRimLight = new Color(1.00f, 1.00f, 1.00f, 0.22f);
    private static readonly Color TrackColor = new Color(0.09f, 0.11f, 0.16f, 1f);
    private static readonly Color GhostColor = new Color(1f, 1f, 1f, 0.82f);
    private static readonly Color HitColor = new Color(0.65f, 0.08f, 0.12f, 0.97f);
    private static readonly Color DangerColor = new Color(1f, 0.26f, 0.30f, 1f);

    private static readonly Color TextPrimary = new Color(0.97f, 0.98f, 1f, 1f);
    private static readonly Color TextSecondary = new Color(0.80f, 0.86f, 0.95f, 1f);
    private static readonly Color TextMuted = new Color(0.48f, 0.56f, 0.69f, 1f);
    private static readonly Color HeartColor = new Color(1f, 0.32f, 0.40f, 1f);
    private static readonly Color DarkText = new Color(0.05f, 0.06f, 0.09f, 1f);
    private static readonly Color TickColor = new Color(0.03f, 0.04f, 0.06f, 0.72f);

    private enum PanelKind
    {
        Remote,
        LocalTop,
        Hero
    }

    private sealed class HudPanel
    {
        public PanelKind kind;
        public bool isHero;
        public bool isLocal;
        public int serial;
        public int sortNumber;

        public BumperCarHealth car;
        public string fullName = string.Empty;
        public Color playerColor = Color.white;
        public Color borderColor = Color.white;
        public Color bodyColor = Color.white;

        public RectTransform root;
        public RectTransform surface;
        public RectTransform bodyRect;
        public RectTransform koRect;
        public CanvasGroup group;
        public Image border;
        public Image body;
        public Image sideStripe;
        public Image badgeImage;
        public Text badgeText;
        public Text statusTagText;
        public Text nameText;
        public Text hpText;
        public RectTransform heartRect;
        public Image heartImage;
        public RectTransform ghostRect;
        public RectTransform fillRect;
        public RectTransform leadingEdgeRect;
        public Image ghostImage;
        public Image fillImage;
        public Image leadingEdgeImage;
        public RectTransform[] ticks;
        public GameObject koObject;

        public float height;
        public float radius;
        public float pad;
        public float barHeight;
        public float barLeft;
        public float nameLeft;
        public float nameRightInset;
        public float heartSize;
        public float heartGap = 4f;
        public float width = -1f;
        public float trackWidth = 1f;
        public float nameWidth;
        public float appliedBorderWidth = -1f;
        public float appliedTickWidth = -1f;

        public float targetRatio = 1f;
        public float displayedRatio = 1f;
        public float ghostRatio = 1f;
        public float ghostHold;
        public float flashTimer;
        public float flashDuration = 0.25f;
        public float shakeTimer;
        public float shakeDuration = 0.2f;
        public float shakeAmplitude = 5f;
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

        // Sezione 1: G-Force F1
        public RectTransform gPlotCenter;
        public RectTransform gVectorLineRect;
        public Image gVectorLineImage;
        public RectTransform gDotRect;
        public Image gDotImage;
        public RectTransform gPeakDotRect;
        public Image gPeakDotImage;
        public RectTransform[] gTrailDots;
        public Text gLatValue;
        public Text gLonValue;
        public Text gMaxValue;
        public float gMaxRadiusPx;

        // Sezione 2: Shift Lights + Tachimetro Radiale
        public Image[] shiftLeds;
        public Image speedArcFill;
        public RectTransform needlePivot;
        public Text speedNumberText;
        public Text gearBadgeText;
        public GameObject driftChip;

        // Stato runtime
        public float spawnT;
        public float appliedBorderWidth = -1f;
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

    private readonly Dictionary<BumperCarHealth, HudPanel> entries = new Dictionary<BumperCarHealth, HudPanel>();
    private readonly List<HudPanel> sortBuffer = new List<HudPanel>();
    private readonly List<BumperCarHealth> staleBuffer = new List<BumperCarHealth>();

    private readonly Dictionary<int, Sprite> roundedSprites = new Dictionary<int, Sprite>();
    private readonly Dictionary<int, Sprite> shadowSprites = new Dictionary<int, Sprite>();
    private readonly List<Sprite> ownedSprites = new List<Sprite>();

    private Sprite heartSprite;
    private Sprite f1GRadarSprite;
    private Sprite speedoDialSprite;
    private Sprite speedoArcSprite;
    private Sprite needleCapSprite;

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
        shadowSprites.Clear();
        heartSprite = null;
        f1GRadarSprite = null;
        speedoDialSprite = null;
        speedoArcSprite = null;
        needleCapSprite = null;
    }

    private static void DestroySpriteAndTexture(Sprite sprite)
    {
        if (sprite == null)
            return;

        Texture2D tex = sprite.texture;
        Destroy(sprite);
        if (tex != null)
            Destroy(tex);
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
        if (!isBuilt)
            return;

        bool screenChanged = Screen.width != lastScreenSize.x
                             || Screen.height != lastScreenSize.y
                             || Screen.safeArea != lastSafeArea;
        if (layoutDirty || screenChanged)
            ApplyLayout();

        PruneDestroyedCars();

        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (dt <= 0f)
            return;

        foreach (KeyValuePair<BumperCarHealth, HudPanel> kvp in entries)
            TickPanel(kvp.Value, dt);

        if (heroPanel != null && heroPanel.root.gameObject.activeSelf)
            TickPanel(heroPanel, dt);

        if (telemetry != null && telemetry.root.gameObject.activeSelf)
            TickTelemetry(telemetry, dt);
    }

    private void PruneDestroyedCars()
    {
        staleBuffer.Clear();
        foreach (KeyValuePair<BumperCarHealth, HudPanel> kvp in entries)
        {
            if (kvp.Key == null)
                staleBuffer.Add(kvp.Key);
        }

        for (int i = 0; i < staleBuffer.Count; i++)
            UnregisterCar(staleBuffer[i]);
    }

    // ───────────────────────── Canvas & Layout Responsive ─────────────────────────

    private static Font ResolveFont()
    {
        Font font = Font.CreateDynamicFontFromOSFont(
            new[] { "Bahnschrift", "Segoe UI Semibold", "Roboto", "Helvetica Neue", "Arial" }, 16);
        if (font == null)
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font == null)
            font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return font;
    }

    private void BuildRootCanvas()
    {
        GameObject canvasObj = new GameObject("ResponsivePlayersHUD_Canvas");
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

        topBarContainer = NewRect("TopPlayersBar", safeAreaRect);
        topBarContainer.anchorMin = new Vector2(0.5f, 1f);
        topBarContainer.anchorMax = new Vector2(0.5f, 1f);
        topBarContainer.pivot = new Vector2(0.5f, 1f);

        heroPanel = BuildPanel(safeAreaRect, PanelKind.Hero);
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

    private float SnapUnits(float units)
    {
        float px = Mathf.Max(1f, Mathf.Round(units * uiScale));
        return px / uiScale;
    }

    private void ApplyLayout()
    {
        layoutDirty = false;

        if (Screen.width <= 0 || Screen.height <= 0)
            return;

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

        LayoutTopPanels(usableWidth);

        float bottomGap = 16f;
        bool fitsSideBySide = usableWidth >= (HeroWidth + TelemetryWidth + bottomGap);

        if (heroPanel != null)
        {
            float targetHeroW = fitsSideBySide
                ? Mathf.Min(HeroWidth, (usableWidth - bottomGap) * 0.45f)
                : usableWidth;

            ResizePanel(heroPanel, targetHeroW);
            heroPanel.root.anchoredPosition = new Vector2(EdgeMargin, BottomMargin);
        }

        if (telemetry != null)
        {
            float targetTelW = fitsSideBySide
                ? TelemetryWidth
                : Mathf.Min(TelemetryWidth, usableWidth);
            float telY = fitsSideBySide ? BottomMargin : (BottomMargin + HeroHeight + 12f);

            telemetry.root.sizeDelta = new Vector2(targetTelW, TelemetryHeight);
            telemetry.root.anchoredPosition = new Vector2(-EdgeMargin, telY);

            float bw = SnapUnits(1.5f);
            if (Mathf.Abs(bw - telemetry.appliedBorderWidth) > 0.001f)
            {
                telemetry.appliedBorderWidth = bw;
                SetInsets(telemetry.bodyRect, bw, bw, bw, bw);
            }
        }
    }

    private static int ComparePanels(HudPanel a, HudPanel b)
    {
        if (a.isLocal != b.isLocal)
            return a.isLocal ? -1 : 1;

        int byNumber = a.sortNumber.CompareTo(b.sortNumber);
        return byNumber != 0 ? byNumber : a.serial.CompareTo(b.serial);
    }

    private void LayoutTopPanels(float usableWidth)
    {
        sortBuffer.Clear();
        foreach (KeyValuePair<BumperCarHealth, HudPanel> kvp in entries)
            sortBuffer.Add(kvp.Value);
        sortBuffer.Sort(ComparePanels);

        int count = sortBuffer.Count;
        topBarContainer.anchoredPosition = new Vector2(0f, -TopMargin);

        if (count == 0)
        {
            topBarContainer.sizeDelta = new Vector2(usableWidth, 0f);
            return;
        }

        int maxPerRow = Mathf.Max(1, Mathf.FloorToInt((usableWidth + CardSpacing) / (CardMinWidth + CardSpacing)));
        int rows = Mathf.CeilToInt(count / (float)Mathf.Min(maxPerRow, count));
        int perRow = Mathf.CeilToInt(count / (float)rows);

        float cardWidth = (usableWidth - CardSpacing * (perRow - 1)) / perRow;
        cardWidth = Mathf.Clamp(cardWidth, Mathf.Min(CardMinWidth, usableWidth), CardMaxWidth);

        topBarContainer.sizeDelta = new Vector2(usableWidth, rows * TopCardHeight + (rows - 1) * RowSpacing);

        for (int i = 0; i < count; i++)
        {
            HudPanel p = sortBuffer[i];
            int row = i / perRow;
            int col = i % perRow;
            int inRow = Mathf.Min(perRow, count - row * perRow);
            float rowWidth = inRow * cardWidth + (inRow - 1) * CardSpacing;

            float x = -rowWidth * 0.5f + cardWidth * 0.5f + col * (cardWidth + CardSpacing);
            float y = -row * (TopCardHeight + RowSpacing);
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
            p.root.sizeDelta = new Vector2(width, p.height);
            p.trackWidth = Mathf.Max(1f, width - p.barLeft - p.pad);
            p.nameWidth = Mathf.Max(0f, width - p.nameLeft - p.nameRightInset);
            FitName(p);
            RefreshBars(p);
        }

        ApplyPixelMetrics(p);
    }

    private void ApplyPixelMetrics(HudPanel p)
    {
        float borderWidth = SnapUnits(p.isLocal ? 1.8f : 1.4f);
        if (Mathf.Abs(borderWidth - p.appliedBorderWidth) > 0.001f)
        {
            p.appliedBorderWidth = borderWidth;
            SetInsets(p.bodyRect, borderWidth, borderWidth, borderWidth, borderWidth);
            SetInsets(p.koRect, borderWidth, borderWidth, borderWidth, borderWidth);
        }

        float tickWidth = SnapUnits(1.5f);
        if (Mathf.Abs(tickWidth - p.appliedTickWidth) > 0.001f)
        {
            p.appliedTickWidth = tickWidth;
            for (int i = 0; i < p.ticks.Length; i++)
                p.ticks[i].sizeDelta = new Vector2(tickWidth, 0f);
        }
    }

    // ───────────────────────── Registrazione Veicoli ─────────────────────────

    private void RegisterCar(BumperCarHealth car)
    {
        if (!isBuilt || car == null || entries.ContainsKey(car))
            return;

        HudPanel p = BuildPanel(topBarContainer, car.IsLocalPlayer ? PanelKind.LocalTop : PanelKind.Remote);
        p.car = car;
        ApplyIdentity(p);
        ApplyHealth(p, car.CurrentHealth, car.MaxHealth, true);
        entries.Add(car, p);

        if (car.IsLocalPlayer)
            SetLocalCarReferences(car);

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
        if (ReferenceEquals(car, null))
            return;

        if (entries.TryGetValue(car, out HudPanel p))
        {
            if (p.root != null)
                Destroy(p.root.gameObject);

            entries.Remove(car);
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
        }
    }

    private void RefreshCarRegistration(BumperCarHealth car)
    {
        if (!isBuilt || car == null)
            return;

        if (entries.TryGetValue(car, out HudPanel p) && p.isLocal == car.IsLocalPlayer)
        {
            ApplyIdentity(p);
            if (p.isLocal && ReferenceEquals(localCar, car) && heroPanel != null)
                ApplyIdentity(heroPanel);

            layoutDirty = true;
            return;
        }

        UnregisterCar(car);
        RegisterCar(car);
    }

    private void ActivateLocalHeroBar(BumperCarHealth car)
    {
        if (heroPanel == null)
            return;

        bool wasActive = heroPanel.root.gameObject.activeSelf;
        heroPanel.car = car;
        heroPanel.root.gameObject.SetActive(true);

        if (!wasActive)
        {
            heroPanel.spawnT = 0f;
            heroPanel.group.alpha = 0f;
        }

        ApplyIdentity(heroPanel);
        ApplyHealth(heroPanel, car.CurrentHealth, car.MaxHealth, true);
        layoutDirty = true;
    }

    private void ActivateTelemetryDashboard()
    {
        if (telemetry == null)
            return;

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
        if (!isBuilt || ReferenceEquals(car, null))
            return;

        if (entries.TryGetValue(car, out HudPanel p))
            ApplyHealth(p, current, max, false);

        if (ReferenceEquals(car, localCar) && heroPanel != null && heroPanel.root.gameObject.activeSelf)
            ApplyHealth(heroPanel, current, max, false);
    }

    // ───────────────────────── Dati → UI ─────────────────────────

    private static string ResolveName(BumperCarHealth car)
    {
        string n = car.DisplayName;
        if (string.IsNullOrWhiteSpace(n))
            return "PILOTA " + car.PlayerNumber;

        return n.Trim().Replace('\n', ' ').Replace('\r', ' ').ToUpperInvariant();
    }

    private void ApplyIdentity(HudPanel p)
    {
        BumperCarHealth car = p.car;
        if (car == null)
            return;

        Color col = EnsureVibrantColor(car.PlayerColor);
        p.playerColor = col;
        p.sortNumber = car.PlayerNumber;
        p.fullName = ResolveName(car);
        p.borderColor = p.isLocal
            ? new Color(GoldColor.r, GoldColor.g, GoldColor.b, 0.85f)
            : new Color(col.r, col.g, col.b, 0.42f);
        p.bodyColor = p.isHero ? BodyTelemetry : (p.isLocal ? BodyLocal : BodyRemote);

        if (p.sideStripe != null)
            p.sideStripe.color = col;

        if (!p.isHero)
        {
            p.badgeImage.color = col;
            p.badgeText.color = ContrastText(col);
            p.badgeText.text = "#" + car.PlayerNumber;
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
        if (float.IsNaN(ratio))
            ratio = 0f;
        ratio = Mathf.Clamp01(ratio);

        if (instant)
        {
            p.displayedRatio = ratio;
            p.ghostRatio = ratio;
            p.ghostHold = 0f;
        }
        else if (ratio < p.targetRatio - 0.0001f)
        {
            p.ghostHold = p.isHero ? 0.30f : 0.25f;
            p.flashDuration = p.isHero ? 0.26f : 0.24f;
            p.flashTimer = p.flashDuration;
            p.shakeDuration = p.isHero ? 0.22f : 0.20f;
            p.shakeTimer = p.shakeDuration;
            p.shakeAmplitude = p.isHero ? 7f : 5f;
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

        if (p.isHero && p.statusTagText != null)
        {
            if (dead)
            {
                p.statusTagText.text = "CHASSIS KO";
                p.statusTagText.color = DangerColor;
            }
            else if (p.lowHealth)
            {
                p.statusTagText.text = "CRITICAL";
                p.statusTagText.color = DangerColor;
            }
            else
            {
                p.statusTagText.text = "INTEGRITY";
                p.statusTagText.color = TextMuted;
            }
        }

        if (p.hpText == null)
            return;

        int cur = Mathf.Max(0, Mathf.CeilToInt(current));
        int mx = Mathf.Max(0, Mathf.CeilToInt(max));
        if (cur != p.lastHp || mx != p.lastMaxHp)
        {
            p.lastHp = cur;
            p.lastMaxHp = mx;
            p.hpText.text = p.isHero
                ? cur + "<size=13><color=#7A88A1> / " + mx + "</color></size>"
                : cur.ToString();
            LayoutHeart(p);
        }

        Color hpColor = (p.lowHealth || dead) ? DangerColor : (p.isHero ? TextPrimary : TextSecondary);
        if (p.hpText.color != hpColor)
            p.hpText.color = hpColor;
    }

    private static void LayoutHeart(HudPanel p)
    {
        if (p.heartRect == null || p.hpText == null)
            return;

        float textWidth = Mathf.Ceil(p.hpText.preferredWidth);
        Vector2 pos = p.heartRect.anchoredPosition;
        pos.x = -(p.pad + textWidth + p.heartGap + 2f);
        p.heartRect.anchoredPosition = pos;
    }

    // ───────────────────────── Tick Animazioni & Telemetria FIA/F1 ─────────────────────────

    private void TickPanel(HudPanel p, float dt)
    {
        if (p.spawnT < 1f)
        {
            p.spawnT = Mathf.Min(1f, p.spawnT + dt / SpawnDuration);
            float eased = 1f - Mathf.Pow(1f - p.spawnT, 3f);
            p.group.alpha = eased;
            float s = Mathf.Lerp(0.93f, 1f, eased);
            p.root.localScale = new Vector3(s, s, 1f);
        }

        if (!p.isHero && p.positioned)
        {
            Vector2 next = Vector2.Lerp(p.currentPos, p.targetPos, 1f - Mathf.Exp(-16f * dt));
            if ((next - p.targetPos).sqrMagnitude < 0.01f)
                next = p.targetPos;

            if (next != p.currentPos)
            {
                p.currentPos = next;
                p.root.anchoredPosition = next;
            }
        }

        p.displayedRatio = Mathf.Lerp(p.displayedRatio, p.targetRatio, 1f - Mathf.Exp(-18f * dt));
        if (Mathf.Abs(p.displayedRatio - p.targetRatio) < 0.0005f)
            p.displayedRatio = p.targetRatio;

        if (p.ghostHold > 0f)
        {
            p.ghostHold -= dt;
        }
        else
        {
            p.ghostRatio = Mathf.Lerp(p.ghostRatio, p.targetRatio, 1f - Mathf.Exp(-6f * dt));
            if (Mathf.Abs(p.ghostRatio - p.targetRatio) < 0.0005f)
                p.ghostRatio = p.targetRatio;
        }

        RefreshBars(p);

        float flash = 0f;
        if (p.flashTimer > 0f)
        {
            p.flashTimer = Mathf.Max(0f, p.flashTimer - dt);
            flash = p.flashDuration > 0f ? p.flashTimer / p.flashDuration : 0f;
        }

        SetColorIfChanged(p.body, flash > 0f ? Color.Lerp(p.bodyColor, HitColor, flash) : p.bodyColor);
        Color activeFill = p.lowHealth ? Color.Lerp(p.playerColor, DangerColor, 0.45f) : p.playerColor;
        SetColorIfChanged(p.fillImage, Color.Lerp(activeFill, Color.white, flash * 0.60f));

        Color border = p.borderColor;
        if (p.lowHealth)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 8f);
            border = Color.Lerp(p.borderColor, DangerColor, 0.35f + 0.65f * pulse);
        }

        SetColorIfChanged(p.border, border);

        float shakeX = 0f;
        if (p.shakeTimer > 0f)
        {
            p.shakeTimer = Mathf.Max(0f, p.shakeTimer - dt);
            float t = p.shakeDuration > 0f ? p.shakeTimer / p.shakeDuration : 0f;
            shakeX = Mathf.Sin(Time.unscaledTime * 90f) * p.shakeAmplitude * t * t;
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
            float eased = 1f - Mathf.Pow(1f - td.spawnT, 3f);
            td.group.alpha = eased;
            float s = Mathf.Lerp(0.93f, 1f, eased);
            td.root.localScale = new Vector3(s, s, 1f);
        }

        // ── 1. Tachimetro Radiale + Shift Lights ──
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
        td.smoothedSpeedNorm = Mathf.Lerp(td.smoothedSpeedNorm, rawNormSpeed, 1f - Mathf.Exp(-16f * dt));

        int displayKmh = Mathf.RoundToInt(td.smoothedSpeedNorm * DisplayMaxKmh);
        if (displayKmh != td.lastDisplayedKmh)
        {
            td.lastDisplayedKmh = displayKmh;
            td.speedNumberText.text = displayKmh.ToString();
            td.speedNumberText.color = td.smoothedSpeedNorm > 0.85f ? CrimsonAccent : TextPrimary;
        }

        // Arco luminoso e rotazione lancetta
        float fillFrac = (SpeedoSweepAngle / 360f) * td.smoothedSpeedNorm;
        td.speedArcFill.fillAmount = fillFrac;

        Color gaugeColor = td.smoothedSpeedNorm < 0.58f
            ? CyanAccent
            : (td.smoothedSpeedNorm < 0.82f ? AmberAccent : CrimsonAccent);
        SetColorIfChanged(td.speedArcFill, gaugeColor);

        float needleAngle = SpeedoStartAngle - (SpeedoSweepAngle * td.smoothedSpeedNorm);
        td.needlePivot.localRotation = Quaternion.Euler(0f, 0f, needleAngle);

        // Shift-Light LED sequenziali (stile volante F1)
        bool limiterBlink = td.smoothedSpeedNorm > 0.94f && Mathf.Sin(Time.unscaledTime * 28f) > 0f;
        for (int i = 0; i < td.shiftLeds.Length; i++)
        {
            float threshold = (i + 1) / (float)ShiftLedCount * 0.92f;
            bool lit = td.smoothedSpeedNorm >= threshold;

            Color ledOff = new Color(0.14f, 0.17f, 0.24f, 0.65f);
            Color ledOn = i < 4 ? EmeraldAccent : (i < 7 ? AmberAccent : CrimsonAccent);
            if (limiterBlink)
                ledOn = CyanAccent;

            SetColorIfChanged(td.shiftLeds[i], lit ? ledOn : ledOff);
        }

        // Stato marcia & Drift
        if (forwardDot < -0.5f)
        {
            td.gearBadgeText.text = "R";
            td.gearBadgeText.color = CrimsonAccent;
        }
        else if (speedMs < 0.35f)
        {
            td.gearBadgeText.text = "N";
            td.gearBadgeText.color = TextMuted;
        }
        else
        {
            int simulatedGear = Mathf.Clamp(1 + Mathf.FloorToInt(td.smoothedSpeedNorm * 3.99f), 1, 4);
            td.gearBadgeText.text = "D" + simulatedGear;
            td.gearBadgeText.color = CyanAccent;
        }

        if (td.driftChip.activeSelf != isDrifting)
            td.driftChip.SetActive(isDrifting);

        // ── 2. G-Force Meter stile Telemetria FIA ──
        td.smoothedG = Vector2.Lerp(td.smoothedG, td.rawG, 1f - Mathf.Exp(-14f * dt));

        Vector2 inertialG = -td.smoothedG;
        float gMag = inertialG.magnitude;

        if (gMag >= td.peakMagnitudeG)
        {
            td.peakMagnitudeG = gMag;
            td.peakVectorG = inertialG;
            td.peakHoldTimer = 2.6f;
        }
        else if (td.peakHoldTimer > 0f)
        {
            td.peakHoldTimer -= dt;
        }
        else
        {
            float decay = 1f - Mathf.Exp(-3.5f * dt);
            td.peakVectorG = Vector2.Lerp(td.peakVectorG, inertialG, decay);
            td.peakMagnitudeG = td.peakVectorG.magnitude;
        }

        Vector2 clampedActiveG = gMag > MaxDisplayedG ? inertialG.normalized * MaxDisplayedG : inertialG;
        Vector2 activeDotPos = (clampedActiveG / MaxDisplayedG) * td.gMaxRadiusPx;
        td.gDotRect.anchoredPosition = activeDotPos;

        Color activeGColor = gMag > 2.2f
            ? CrimsonAccent
            : (gMag > 1.3f ? AmberAccent : CyanAccent);
        SetColorIfChanged(td.gDotImage, activeGColor);

        // Linea vettoriale dal centro al punto G attivo
        float distPx = activeDotPos.magnitude;
        td.gVectorLineRect.gameObject.SetActive(distPx > 2f);
        if (distPx > 2f)
        {
            td.gVectorLineRect.sizeDelta = new Vector2(distPx, 2.2f);
            float angleDeg = Mathf.Atan2(activeDotPos.y, activeDotPos.x) * Mathf.Rad2Deg;
            td.gVectorLineRect.localRotation = Quaternion.Euler(0f, 0f, angleDeg);
            SetColorIfChanged(td.gVectorLineImage, new Color(activeGColor.r, activeGColor.g, activeGColor.b, 0.72f));
        }

        // Peak Marker
        Vector2 clampedPeakG = td.peakMagnitudeG > MaxDisplayedG
            ? td.peakVectorG.normalized * MaxDisplayedG
            : td.peakVectorG;
        td.gPeakDotRect.anchoredPosition = (clampedPeakG / MaxDisplayedG) * td.gMaxRadiusPx;
        td.gPeakDotRect.gameObject.SetActive(td.peakMagnitudeG > 0.25f);

        // Scia storica
        td.trailTimer += dt;
        if (td.trailTimer >= 0.018f)
        {
            td.trailTimer = 0f;
            for (int i = td.trailPositions.Length - 1; i > 0; i--)
                td.trailPositions[i] = td.trailPositions[i - 1];
            td.trailPositions[0] = activeDotPos;
        }

        for (int i = 0; i < td.gTrailDots.Length; i++)
            td.gTrailDots[i].anchoredPosition = td.trailPositions[i];

        td.gLatValue.text = $"LAT  <color=#F7FAFF>{Mathf.Abs(td.smoothedG.x):0.0}G</color>";
        td.gLonValue.text = $"LON  <color=#F7FAFF>{Mathf.Abs(td.smoothedG.y):0.0}G</color>";
        td.gMaxValue.text = $"PEAK <color=#FFA61F>{Mathf.Min(td.peakMagnitudeG, 9.9f):0.0}G</color>";
    }

    private static void SetColorIfChanged(Graphic graphic, Color color)
    {
        if (graphic.color != color)
            graphic.color = color;
    }

    private static void RefreshBars(HudPanel p)
    {
        float fillWidth = BarWidth(p.displayedRatio, p.trackWidth, p.barHeight);
        float ghostWidth = BarWidth(Mathf.Max(p.ghostRatio, p.displayedRatio), p.trackWidth, p.barHeight);
        ApplyBarWidth(p.fillRect, fillWidth, ref p.appliedFillW);
        ApplyBarWidth(p.ghostRect, ghostWidth, ref p.appliedGhostW);

        if (p.leadingEdgeRect != null)
        {
            bool showEdge = fillWidth > 6f && p.displayedRatio < 0.995f;
            if (p.leadingEdgeRect.gameObject.activeSelf != showEdge)
                p.leadingEdgeRect.gameObject.SetActive(showEdge);
        }
    }

    private static float BarWidth(float ratio, float trackWidth, float minWidth)
    {
        if (ratio <= 0.0001f)
            return 0f;

        return Mathf.Clamp(ratio * trackWidth, Mathf.Min(minWidth, trackWidth), trackWidth);
    }

    private static void ApplyBarWidth(RectTransform rect, float width, ref float applied)
    {
        if (Mathf.Abs(width - applied) < 0.01f)
            return;

        applied = width;
        bool visible = width > 0.01f;
        if (rect.gameObject.activeSelf != visible)
            rect.gameObject.SetActive(visible);

        if (visible)
            rect.sizeDelta = new Vector2(width, 0f);
    }

    // ───────────────────────── Costruzione Pannelli & Telemetria ─────────────────────────

    private HudPanel BuildPanel(Transform parent, PanelKind kind)
    {
        bool hero = kind == PanelKind.Hero;
        bool local = kind != PanelKind.Remote;

        HudPanel p = new HudPanel
        {
            kind = kind,
            isHero = hero,
            isLocal = local,
            serial = ++panelSerial,
            height = hero ? HeroHeight : TopCardHeight,
            radius = hero ? 16f : 13f,
            pad = hero ? 16f : 11f,
            barHeight = hero ? 14f : 10f,
            heartSize = hero ? 14f : 12f,
            bodyColor = hero ? BodyTelemetry : (local ? BodyLocal : BodyRemote)
        };

        float rowHeight = hero ? 24f : 21f;
        float topPad = hero ? 12f : 10f;
        float barBottom = hero ? 14f : 11f;
        float badgeSize = 34f;
        float leftColumn = hero ? 44f : badgeSize;
        float hpBlockWidth = hero ? 124f : 36f;
        float rightReserve = hero ? 142f : (local ? 42f : 54f);

        p.nameLeft = p.pad + leftColumn + 10f;
        p.barLeft = hero ? p.pad : p.nameLeft;
        p.nameRightInset = p.pad + rightReserve + 6f;

        p.root = NewRect(hero ? "LocalPlayerHeroHUD" : "HUD_Card", parent);
        p.root.sizeDelta = new Vector2(240f, p.height);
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

        // Ombra morbida multilivello
        RectTransform shadowRect = NewRect("Shadow", p.surface);
        AddSliced(shadowRect.gameObject, GetShadowSprite(p.radius, ShadowBlur), new Color(0f, 0f, 0f, hero ? 0.62f : 0.48f));
        SetInsets(shadowRect,
            -ShadowBlur,
            -(ShadowBlur + ShadowOffsetY),
            -ShadowBlur,
            -(ShadowBlur - ShadowOffsetY));

        // Bordo esterno
        RectTransform borderRect = NewRect("Border", p.surface);
        p.border = AddSliced(borderRect.gameObject, GetRoundedSprite(p.radius), Color.white);
        SetInsets(borderRect, 0f, 0f, 0f, 0f);

        // Corpo scuro con sfumatura verticale
        p.bodyRect = NewRect("Body", p.surface);
        p.body = AddSliced(p.bodyRect.gameObject, GetRoundedSprite(p.radius - 1.5f), Color.white);
        p.bodyRect.gameObject.AddComponent<HudGradient>().SetColors(Color.white, new Color(0.74f, 0.77f, 0.84f, 1f));
        SetInsets(p.bodyRect, 1.5f, 1.5f, 1.5f, 1.5f);

        // Riflesso speculare superiore (effetto vetro/carbonio)
        AddTopSpecularRim(p.bodyRect, p.radius - 2f);

        RectTransform content = NewRect("Content", p.surface);
        SetInsets(content, 0f, 0f, 0f, 0f);

        if (hero)
        {
            // Barra accento verticale stile scuderia sul lato sinistro
            RectTransform stripe = NewRect("TeamStripe", content);
            stripe.anchorMin = new Vector2(0f, 0f);
            stripe.anchorMax = new Vector2(0f, 1f);
            stripe.pivot = new Vector2(0f, 0.5f);
            stripe.offsetMin = new Vector2(3f, 12f);
            stripe.offsetMax = new Vector2(7f, -12f);
            p.sideStripe = AddSliced(stripe.gameObject, GetRoundedSprite(2f), GoldColor);

            RectTransform pill = NewRect("YouBadge", content);
            AnchorTopLeftCentered(pill, p.pad, topPad + rowHeight * 0.5f, 40f, 20f);
            p.badgeImage = AddSliced(pill.gameObject, GetRoundedSprite(6f), GoldColor);
            p.badgeText = MakeText("YouText", pill, 11, FontStyle.Bold, DarkText, TextAnchor.MiddleCenter);
            SetInsets(p.badgeText.rectTransform, 0f, 0f, 0f, 0f);
            p.badgeText.text = "PILOT";

            // Sotto-etichetta tecnica (INTEGRITY / CRITICAL)
            p.statusTagText = MakeText("StatusTag", content, 9, FontStyle.Bold, TextMuted, TextAnchor.MiddleLeft);
            p.statusTagText.rectTransform.anchorMin = new Vector2(0f, 0f);
            p.statusTagText.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            p.statusTagText.rectTransform.pivot = new Vector2(0f, 0f);
            p.statusTagText.rectTransform.offsetMin = new Vector2(p.pad, barBottom + p.barHeight + 4f);
            p.statusTagText.rectTransform.offsetMax = new Vector2(0f, barBottom + p.barHeight + 16f);
            p.statusTagText.text = "INTEGRITY";
        }
        else
        {
            RectTransform badge = NewRect("NumberBadge", content);
            badge.anchorMin = new Vector2(0f, 0.5f);
            badge.anchorMax = new Vector2(0f, 0.5f);
            badge.pivot = new Vector2(0f, 0.5f);
            badge.anchoredPosition = new Vector2(p.pad, 0f);
            badge.sizeDelta = new Vector2(badgeSize, badgeSize);
            p.badgeImage = AddSliced(badge.gameObject, GetRoundedSprite(9f), Color.white);
            p.badgeImage.gameObject.AddComponent<HudGradient>().SetColors(Color.white, new Color(0.80f, 0.80f, 0.85f, 1f));
            p.badgeText = MakeText("NumText", badge, 13, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            SetInsets(p.badgeText.rectTransform, 0f, 0f, 0f, 0f);

            if (local)
            {
                RectTransform tag = NewRect("YouBadge", content);
                AnchorTopRightCentered(tag, p.pad, topPad + rowHeight * 0.5f, 34f, 18f);
                AddSliced(tag.gameObject, GetRoundedSprite(5f), GoldColor);
                Text tagText = MakeText("YouText", tag, 10, FontStyle.Bold, DarkText, TextAnchor.MiddleCenter);
                SetInsets(tagText.rectTransform, 0f, 0f, 0f, 0f);
                tagText.text = "TU";
            }
        }

        p.nameText = MakeText("PlayerLabel", content, hero ? 15 : 14, FontStyle.Bold, TextPrimary, TextAnchor.MiddleLeft);
        AnchorTopStretch(p.nameText.rectTransform, p.nameLeft, p.nameRightInset, topPad, rowHeight);

        if (!local || hero)
        {
            p.hpText = MakeText("HpLabel", content, hero ? 18 : 13, FontStyle.Bold, hero ? TextPrimary : TextSecondary, TextAnchor.MiddleRight);
            p.hpText.supportRichText = hero;
            RectTransform hpRect = p.hpText.rectTransform;
            hpRect.anchorMin = new Vector2(1f, 1f);
            hpRect.anchorMax = new Vector2(1f, 1f);
            hpRect.pivot = new Vector2(1f, 1f);
            hpRect.anchoredPosition = new Vector2(-p.pad, -topPad);
            hpRect.sizeDelta = new Vector2(hpBlockWidth, rowHeight);

            p.heartRect = NewRect("HpIcon", content);
            p.heartRect.anchorMin = new Vector2(1f, 1f);
            p.heartRect.anchorMax = new Vector2(1f, 1f);
            p.heartRect.pivot = new Vector2(1f, 0.5f);
            p.heartRect.sizeDelta = new Vector2(p.heartSize, p.heartSize);
            p.heartRect.anchoredPosition = new Vector2(-(p.pad + 24f + p.heartGap), -(topPad + rowHeight * 0.5f));
            p.heartImage = AddSimple(p.heartRect.gameObject, GetHeartSprite(), HeartColor);
        }

        // Binario barra salute con cornice interna
        RectTransform track = NewRect("HealthTrack", content);
        track.anchorMin = new Vector2(0f, 0f);
        track.anchorMax = new Vector2(1f, 0f);
        track.pivot = new Vector2(0.5f, 0f);
        track.offsetMin = new Vector2(p.barLeft, barBottom);
        track.offsetMax = new Vector2(-p.pad, barBottom + p.barHeight);
        AddSliced(track.gameObject, GetRoundedSprite(p.barHeight * 0.42f), TrackColor);

        p.ghostRect = CreateBarLayer("GhostBar", track, p.barHeight, GhostColor, out p.ghostImage);
        p.fillRect = CreateBarLayer("MainBar", track, p.barHeight, Color.white, out p.fillImage);
        p.fillImage.gameObject.AddComponent<HudGradient>().SetColors(Color.white, new Color(0.68f, 0.70f, 0.76f, 1f));

        // Bagliore lucido superiore sulla barra
        float glossHeight = Mathf.Max(2f, Mathf.Round(p.barHeight * 0.34f));
        float glossInset = p.barHeight * 0.35f;
        RectTransform gloss = NewRect("Gloss", p.fillRect);
        gloss.anchorMin = new Vector2(0f, 1f);
        gloss.anchorMax = new Vector2(1f, 1f);
        gloss.pivot = new Vector2(0.5f, 1f);
        gloss.offsetMin = new Vector2(glossInset, -(1.2f + glossHeight));
        gloss.offsetMax = new Vector2(-glossInset, -1.2f);
        AddSliced(gloss.gameObject, GetRoundedSprite(glossHeight * 0.5f), new Color(1f, 1f, 1f, 0.34f));

        // Fronte luminoso (leading edge glow)
        p.leadingEdgeRect = NewRect("LeadingEdge", p.fillRect);
        p.leadingEdgeRect.anchorMin = new Vector2(1f, 0f);
        p.leadingEdgeRect.anchorMax = new Vector2(1f, 1f);
        p.leadingEdgeRect.pivot = new Vector2(1f, 0.5f);
        p.leadingEdgeRect.anchoredPosition = new Vector2(-1f, 0f);
        p.leadingEdgeRect.sizeDelta = new Vector2(3f, -2f);
        p.leadingEdgeImage = AddSimple(p.leadingEdgeRect.gameObject, null, new Color(1f, 1f, 1f, 0.85f));

        // Tacche di segmentazione (7 tacche per Hero, 3 per card superiori)
        int tickCount = hero ? 7 : 3;
        p.ticks = new RectTransform[tickCount];
        for (int i = 0; i < tickCount; i++)
        {
            float nx = (i + 1) / (float)(tickCount + 1);
            RectTransform tick = NewRect("Tick_" + (i + 1), track);
            tick.anchorMin = new Vector2(nx, 0f);
            tick.anchorMax = new Vector2(nx, 1f);
            tick.pivot = new Vector2(0.5f, 0.5f);
            tick.anchoredPosition = Vector2.zero;
            tick.sizeDelta = new Vector2(1.5f, 0f);
            AddSimple(tick.gameObject, null, TickColor);
            p.ticks[i] = tick;
        }

        // Overlay Eliminato
        p.koRect = NewRect("KO_Overlay", content);
        SetInsets(p.koRect, 1.5f, 1.5f, 1.5f, 1.5f);
        AddSliced(p.koRect.gameObject, GetRoundedSprite(p.radius - 1.5f),
            hero ? new Color(0.50f, 0.05f, 0.09f, 0.94f) : new Color(0.42f, 0.04f, 0.08f, 0.90f));
        p.koObject = p.koRect.gameObject;

        if (hero)
        {
            Text title = MakeText("KOTitle", p.koRect, 16, FontStyle.Bold, Color.white, TextAnchor.LowerCenter);
            SetBox(title.rectTransform, new Vector2(0f, 0.5f), Vector2.one);
            title.text = "VEICOLO ELIMINATO";

            Text sub = MakeText("KOSubtitle", p.koRect, 11, FontStyle.Normal, new Color(1f, 0.85f, 0.85f, 0.95f), TextAnchor.UpperCenter);
            SetBox(sub.rectTransform, Vector2.zero, new Vector2(1f, 0.5f));
            sub.text = "Ripristino telemetria e respawn" + Ellipsis;
        }
        else
        {
            Text ko = MakeText("KOText", p.koRect, 14, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            SetInsets(ko.rectTransform, 0f, 0f, 0f, 0f);
            ko.text = "ELIMINATO";
        }

        p.koObject.SetActive(false);
        p.root.gameObject.SetActive(!hero);
        return p;
    }

    private TelemetryDashboard BuildTelemetryDashboard(Transform parent)
    {
        const float radius = 18f;
        const float radarDiameter = 112f;
        const float speedoDiameter = 132f;

        TelemetryDashboard td = new TelemetryDashboard
        {
            gMaxRadiusPx = (radarDiameter * 0.5f) - 10f
        };

        td.root = NewRect("F1TelemetryDashboard", parent);
        td.root.anchorMin = new Vector2(1f, 0f);
        td.root.anchorMax = new Vector2(1f, 0f);
        td.root.pivot = new Vector2(1f, 0f);
        td.root.sizeDelta = new Vector2(TelemetryWidth, TelemetryHeight);

        td.group = td.root.gameObject.AddComponent<CanvasGroup>();
        td.group.alpha = 0f;
        td.group.interactable = false;
        td.group.blocksRaycasts = false;
        td.root.gameObject.AddComponent<Canvas>();

        RectTransform shadowRect = NewRect("Shadow", td.root);
        AddSliced(shadowRect.gameObject, GetShadowSprite(radius, ShadowBlur), new Color(0f, 0f, 0f, 0.64f));
        SetInsets(shadowRect, -ShadowBlur, -(ShadowBlur + ShadowOffsetY), -ShadowBlur, -(ShadowBlur - ShadowOffsetY));

        RectTransform borderRect = NewRect("Border", td.root);
        td.border = AddSliced(borderRect.gameObject, GetRoundedSprite(radius), new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.36f));
        SetInsets(borderRect, 0f, 0f, 0f, 0f);

        td.bodyRect = NewRect("Body", td.root);
        td.body = AddSliced(td.bodyRect.gameObject, GetRoundedSprite(radius - 1.5f), BodyTelemetry);
        td.bodyRect.gameObject.AddComponent<HudGradient>().SetColors(Color.white, new Color(0.72f, 0.75f, 0.82f, 1f));
        SetInsets(td.bodyRect, 1.5f, 1.5f, 1.5f, 1.5f);

        AddTopSpecularRim(td.bodyRect, radius - 2f);

        RectTransform content = NewRect("Content", td.root);
        SetInsets(content, 16f, 12f, 16f, 12f);

        // ══════════════════════════════════════════════════════════════════════
        // SINISTRA: G-FORCE METER STILE TELEMETRIA FIA / F1
        // ══════════════════════════════════════════════════════════════════════
        RectTransform gSection = NewRect("F1_GForceSection", content);
        gSection.anchorMin = new Vector2(0f, 0f);
        gSection.anchorMax = new Vector2(0f, 1f);
        gSection.pivot = new Vector2(0f, 0.5f);
        gSection.anchoredPosition = Vector2.zero;
        gSection.sizeDelta = new Vector2(214f, 0f);

        Text gTitle = MakeText("GTitle", gSection, 10, FontStyle.Bold, GoldColor, TextAnchor.UpperLeft);
        AnchorTopStretch(gTitle.rectTransform, 2f, 0f, 0f, 14f);
        gTitle.text = "FIA G-FORCE TELEMETRY";

        // Radar circolare F1
        RectTransform radarRect = NewRect("F1Radar", gSection);
        radarRect.anchorMin = new Vector2(0f, 0f);
        radarRect.anchorMax = new Vector2(0f, 0f);
        radarRect.pivot = new Vector2(0f, 0f);
        radarRect.anchoredPosition = new Vector2(0f, 4f);
        radarRect.sizeDelta = new Vector2(radarDiameter, radarDiameter);
        AddSimple(radarRect.gameObject, GetF1GRadarSprite(), Color.white);

        // Etichette cardinali sul radar
        Text accLabel = MakeText("LblAcc", radarRect, 8, FontStyle.Bold, TextMuted, TextAnchor.UpperCenter);
        accLabel.rectTransform.anchorMin = new Vector2(0.5f, 1f);
        accLabel.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        accLabel.rectTransform.pivot = new Vector2(0.5f, 1f);
        accLabel.rectTransform.anchoredPosition = new Vector2(0f, -4f);
        accLabel.rectTransform.sizeDelta = new Vector2(36f, 12f);
        accLabel.text = "ACC";

        Text brkLabel = MakeText("LblBrk", radarRect, 8, FontStyle.Bold, TextMuted, TextAnchor.LowerCenter);
        brkLabel.rectTransform.anchorMin = new Vector2(0.5f, 0f);
        brkLabel.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        brkLabel.rectTransform.pivot = new Vector2(0.5f, 0f);
        brkLabel.rectTransform.anchoredPosition = new Vector2(0f, 4f);
        brkLabel.rectTransform.sizeDelta = new Vector2(36f, 12f);
        brkLabel.text = "BRK";

        Text ring1Tag = MakeText("Ring1Tag", radarRect, 8, FontStyle.Bold, new Color(0.55f, 0.65f, 0.80f, 0.80f), TextAnchor.MiddleLeft);
        ring1Tag.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
        ring1Tag.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        ring1Tag.rectTransform.pivot = new Vector2(0f, 0.5f);
        ring1Tag.rectTransform.anchoredPosition = new Vector2(td.gMaxRadiusPx * 0.34f + 2f, 6f);
        ring1Tag.rectTransform.sizeDelta = new Vector2(24f, 12f);
        ring1Tag.text = "1G";

        Text ring2Tag = MakeText("Ring2Tag", radarRect, 8, FontStyle.Bold, new Color(0.55f, 0.65f, 0.80f, 0.65f), TextAnchor.MiddleLeft);
        ring2Tag.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
        ring2Tag.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        ring2Tag.rectTransform.pivot = new Vector2(0f, 0.5f);
        ring2Tag.rectTransform.anchoredPosition = new Vector2(td.gMaxRadiusPx * 0.67f + 2f, 6f);
        ring2Tag.rectTransform.sizeDelta = new Vector2(24f, 12f);
        ring2Tag.text = "2G";

        // Origine vettore G
        td.gPlotCenter = NewRect("GPlotCenter", radarRect);
        td.gPlotCenter.anchorMin = new Vector2(0.5f, 0.5f);
        td.gPlotCenter.anchorMax = new Vector2(0.5f, 0.5f);
        td.gPlotCenter.pivot = new Vector2(0.5f, 0.5f);
        td.gPlotCenter.sizeDelta = Vector2.zero;

        // Linea vettoriale dal centro al pallino attivo
        td.gVectorLineRect = NewRect("GVectorLine", td.gPlotCenter);
        td.gVectorLineRect.anchorMin = new Vector2(0.5f, 0.5f);
        td.gVectorLineRect.anchorMax = new Vector2(0.5f, 0.5f);
        td.gVectorLineRect.pivot = new Vector2(0f, 0.5f);
        td.gVectorLineRect.anchoredPosition = Vector2.zero;
        td.gVectorLineRect.sizeDelta = new Vector2(10f, 2.2f);
        td.gVectorLineImage = AddSimple(td.gVectorLineRect.gameObject, null, CyanAccent);
        td.gVectorLineRect.gameObject.SetActive(false);

        // Scia storica
        td.gTrailDots = new RectTransform[GTrailLength];
        for (int i = GTrailLength - 1; i >= 0; i--)
        {
            float fade = 1f - ((float)(i + 1) / (GTrailLength + 1));
            float size = Mathf.Lerp(2.5f, 6.5f, fade);
            RectTransform trDot = NewRect("GTrail_" + i, td.gPlotCenter);
            trDot.sizeDelta = new Vector2(size, size);
            AddSliced(trDot.gameObject, GetRoundedSprite(size * 0.5f), new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, fade * 0.40f));
            td.gTrailDots[i] = trDot;
        }

        // Ghost Peak Marker
        td.gPeakDotRect = NewRect("GPeakMarker", td.gPlotCenter);
        td.gPeakDotRect.sizeDelta = new Vector2(9f, 9f);
        td.gPeakDotImage = AddSliced(td.gPeakDotRect.gameObject, GetRoundedSprite(4.5f), new Color(AmberAccent.r, AmberAccent.g, AmberAccent.b, 0.90f));
        td.gPeakDotRect.gameObject.SetActive(false);

        // Pallino attivo G con alone
        td.gDotRect = NewRect("GActiveDot", td.gPlotCenter);
        td.gDotRect.sizeDelta = new Vector2(11f, 11f);
        td.gDotImage = AddSliced(td.gDotRect.gameObject, GetRoundedSprite(5.5f), CyanAccent);

        // Valori numerici a destra del radar
        RectTransform gStatsCol = NewRect("GStatsColumn", gSection);
        gStatsCol.anchorMin = new Vector2(0f, 0f);
        gStatsCol.anchorMax = new Vector2(1f, 1f);
        gStatsCol.offsetMin = new Vector2(radarDiameter + 12f, 8f);
        gStatsCol.offsetMax = new Vector2(0f, -22f);

        td.gLatValue = MakeText("GLatVal", gStatsCol, 12, FontStyle.Bold, TextMuted, TextAnchor.MiddleLeft);
        td.gLatValue.supportRichText = true;
        AnchorTopStretch(td.gLatValue.rectTransform, 0f, 0f, 4f, 22f);
        td.gLatValue.text = "LAT  <color=#F7FAFF>0.0G</color>";

        td.gLonValue = MakeText("GLonVal", gStatsCol, 12, FontStyle.Bold, TextMuted, TextAnchor.MiddleLeft);
        td.gLonValue.supportRichText = true;
        AnchorTopStretch(td.gLonValue.rectTransform, 0f, 0f, 32f, 22f);
        td.gLonValue.text = "LON  <color=#F7FAFF>0.0G</color>";

        RectTransform miniSep = NewRect("MiniSep", gStatsCol);
        miniSep.anchorMin = new Vector2(0f, 0f);
        miniSep.anchorMax = new Vector2(0.90f, 0f);
        miniSep.pivot = new Vector2(0f, 0f);
        miniSep.anchoredPosition = new Vector2(0f, 32f);
        miniSep.sizeDelta = new Vector2(0f, 1f);
        AddSimple(miniSep.gameObject, null, new Color(1f, 1f, 1f, 0.14f));

        td.gMaxValue = MakeText("GMaxVal", gStatsCol, 12, FontStyle.Bold, TextMuted, TextAnchor.LowerLeft);
        td.gMaxValue.supportRichText = true;
        td.gMaxValue.rectTransform.anchorMin = new Vector2(0f, 0f);
        td.gMaxValue.rectTransform.anchorMax = new Vector2(1f, 0f);
        td.gMaxValue.rectTransform.pivot = new Vector2(0.5f, 0f);
        td.gMaxValue.rectTransform.offsetMin = new Vector2(0f, 4f);
        td.gMaxValue.rectTransform.offsetMax = new Vector2(0f, 26f);
        td.gMaxValue.text = "PEAK <color=#FFA61F>0.0G</color>";

        // Divisore verticale
        RectTransform vDiv = NewRect("SectionDivider", content);
        vDiv.anchorMin = new Vector2(0f, 0.06f);
        vDiv.anchorMax = new Vector2(0f, 0.94f);
        vDiv.pivot = new Vector2(0.5f, 0.5f);
        vDiv.anchoredPosition = new Vector2(222f, 0f);
        vDiv.sizeDelta = new Vector2(1.5f, 0f);
        AddSimple(vDiv.gameObject, null, new Color(1f, 1f, 1f, 0.12f));

        // ══════════════════════════════════════════════════════════════════════
        // DESTRA: SHIFT-LIGHTS + TACHIMETRO RADIALE MOTORSPORT
        // ══════════════════════════════════════════════════════════════════════
        RectTransform speedSection = NewRect("SpeedometerSection", content);
        speedSection.anchorMin = new Vector2(0f, 0f);
        speedSection.anchorMax = new Vector2(1f, 1f);
        speedSection.offsetMin = new Vector2(232f, 0f);
        speedSection.offsetMax = Vector2.zero;

        // Barra LED Shift-Light in cima al tachimetro
        RectTransform ledRow = NewRect("ShiftLightBar", speedSection);
        ledRow.anchorMin = new Vector2(0.5f, 1f);
        ledRow.anchorMax = new Vector2(0.5f, 1f);
        ledRow.pivot = new Vector2(0.5f, 1f);
        ledRow.anchoredPosition = new Vector2(0f, -1f);
        ledRow.sizeDelta = new Vector2(138f, 6f);

        td.shiftLeds = new Image[ShiftLedCount];
        float ledSpacing = 3f;
        float ledW = (138f - ledSpacing * (ShiftLedCount - 1)) / ShiftLedCount;
        for (int i = 0; i < ShiftLedCount; i++)
        {
            RectTransform led = NewRect("ShiftLed_" + i, ledRow);
            led.anchorMin = new Vector2(0f, 0.5f);
            led.anchorMax = new Vector2(0f, 0.5f);
            led.pivot = new Vector2(0f, 0.5f);
            led.anchoredPosition = new Vector2(i * (ledW + ledSpacing), 0f);
            led.sizeDelta = new Vector2(ledW, 5f);
            td.shiftLeds[i] = AddSliced(led.gameObject, GetRoundedSprite(2f), new Color(0.14f, 0.17f, 0.24f, 0.65f));
        }

        // Quadrante circolare con tacche e redline
        RectTransform dialRect = NewRect("SpeedoDial", speedSection);
        dialRect.anchorMin = new Vector2(0.5f, 0.5f);
        dialRect.anchorMax = new Vector2(0.5f, 0.5f);
        dialRect.pivot = new Vector2(0.5f, 0.5f);
        dialRect.anchoredPosition = new Vector2(0f, -5f);
        dialRect.sizeDelta = new Vector2(speedoDiameter, speedoDiameter);
        AddSimple(dialRect.gameObject, GetSpeedoDialSprite(), Color.white);

        // Etichette numeriche radiali (0, 40, 80, 120, 160)
        BuildSpeedoScaleLabels(dialRect, speedoDiameter * 0.5f - 28f);

        // Arco luminoso di riempimento
        RectTransform arcRect = NewRect("SpeedoProgressArc", dialRect);
        StretchFull(arcRect);
        td.speedArcFill = arcRect.gameObject.AddComponent<Image>();
        td.speedArcFill.sprite = GetSpeedoArcSprite();
        td.speedArcFill.type = Image.Type.Filled;
        td.speedArcFill.fillMethod = Image.FillMethod.Radial360;
        td.speedArcFill.fillOrigin = (int)Image.Origin360.Bottom;
        td.speedArcFill.fillClockwise = true;
        td.speedArcFill.fillAmount = 0f;
        td.speedArcFill.color = CyanAccent;
        td.speedArcFill.raycastTarget = false;
        arcRect.localRotation = Quaternion.Euler(0f, 0f, -60f);

        // Lancetta con asta affusolata e mozzo centrale
        td.needlePivot = NewRect("NeedlePivot", dialRect);
        td.needlePivot.anchorMin = new Vector2(0.5f, 0.5f);
        td.needlePivot.anchorMax = new Vector2(0.5f, 0.5f);
        td.needlePivot.pivot = new Vector2(0.5f, 0.5f);
        td.needlePivot.sizeDelta = Vector2.zero;
        td.needlePivot.localRotation = Quaternion.Euler(0f, 0f, SpeedoStartAngle);

        RectTransform needleStem = NewRect("NeedleStem", td.needlePivot);
        needleStem.anchorMin = new Vector2(0.5f, 0.5f);
        needleStem.anchorMax = new Vector2(0.5f, 0.5f);
        needleStem.pivot = new Vector2(0.5f, 0f);
        needleStem.anchoredPosition = new Vector2(0f, (speedoDiameter * 0.5f) - 26f);
        needleStem.sizeDelta = new Vector2(2.8f, 21f);
        AddSliced(needleStem.gameObject, GetRoundedSprite(1.4f), CrimsonAccent);

        // Numero velocità centrale
        td.speedNumberText = MakeText("SpeedNumber", dialRect, 32, FontStyle.Bold, TextPrimary, TextAnchor.MiddleCenter);
        td.speedNumberText.rectTransform.anchorMin = new Vector2(0.18f, 0.34f);
        td.speedNumberText.rectTransform.anchorMax = new Vector2(0.82f, 0.72f);
        td.speedNumberText.rectTransform.offsetMin = Vector2.zero;
        td.speedNumberText.rectTransform.offsetMax = Vector2.zero;
        td.speedNumberText.text = "0";

        // Unità KM/H
        Text kmhUnit = MakeText("KmhLabel", dialRect, 9, FontStyle.Bold, TextMuted, TextAnchor.UpperCenter);
        kmhUnit.rectTransform.anchorMin = new Vector2(0.2f, 0.21f);
        kmhUnit.rectTransform.anchorMax = new Vector2(0.8f, 0.37f);
        kmhUnit.rectTransform.offsetMin = Vector2.zero;
        kmhUnit.rectTransform.offsetMax = Vector2.zero;
        kmhUnit.text = "KM/H";

        // Indicatore marcia in basso sul quadrante (N / D1..D4 / R)
        RectTransform gearBox = NewRect("GearPill", dialRect);
        gearBox.anchorMin = new Vector2(0.5f, 0.04f);
        gearBox.anchorMax = new Vector2(0.5f, 0.04f);
        gearBox.pivot = new Vector2(0.5f, 0f);
        gearBox.anchoredPosition = Vector2.zero;
        gearBox.sizeDelta = new Vector2(30f, 16f);
        AddSliced(gearBox.gameObject, GetRoundedSprite(5f), new Color(0.11f, 0.14f, 0.21f, 0.95f));

        td.gearBadgeText = MakeText("GearLabel", gearBox, 10, FontStyle.Bold, TextMuted, TextAnchor.MiddleCenter);
        SetInsets(td.gearBadgeText.rectTransform, 0f, 0f, 0f, 0f);
        td.gearBadgeText.text = "N";

        // Badge DRIFT in alto a destra
        RectTransform driftObj = NewRect("DriftChip", speedSection);
        AnchorTopRightCentered(driftObj, 0f, 20f, 42f, 15f);
        AddSliced(driftObj.gameObject, GetRoundedSprite(4f), AmberAccent);
        Text driftTxt = MakeText("DriftTxt", driftObj, 9, FontStyle.Bold, DarkText, TextAnchor.MiddleCenter);
        SetInsets(driftTxt.rectTransform, 0f, 0f, 0f, 0f);
        driftTxt.text = "DRIFT";
        driftObj.gameObject.SetActive(false);
        td.driftChip = driftObj.gameObject;

        td.root.gameObject.SetActive(false);
        return td;
    }

    private void BuildSpeedoScaleLabels(RectTransform dialRect, float labelRadius)
    {
        int[] marks = { 0, 40, 80, 120, 160 };
        for (int i = 0; i < marks.Length; i++)
        {
            float t = i / (float)(marks.Length - 1);
            // Angolo da -120° (sinistra) a +120° (destra) rispetto allo Zenit (0° = alto)
            float angleFromTopDeg = Mathf.Lerp(-SpeedoSweepAngle * 0.5f, SpeedoSweepAngle * 0.5f, t);
            float rad = angleFromTopDeg * Mathf.Deg2Rad;
            Vector2 pos = new Vector2(Mathf.Sin(rad) * labelRadius, Mathf.Cos(rad) * labelRadius);

            Text lbl = MakeText("Scale_" + marks[i], dialRect, 8, FontStyle.Bold,
                i == marks.Length - 1 ? CrimsonAccent : new Color(0.58f, 0.66f, 0.78f, 0.85f),
                TextAnchor.MiddleCenter);
            lbl.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            lbl.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            lbl.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            lbl.rectTransform.anchoredPosition = pos;
            lbl.rectTransform.sizeDelta = new Vector2(24f, 12f);
            lbl.text = marks[i].ToString();
        }
    }

    private void AddTopSpecularRim(RectTransform parent, float cornerRadius)
    {
        RectTransform rim = NewRect("TopSpecularRim", parent);
        rim.anchorMin = new Vector2(0f, 1f);
        rim.anchorMax = new Vector2(1f, 1f);
        rim.pivot = new Vector2(0.5f, 1f);
        rim.offsetMin = new Vector2(cornerRadius * 0.65f, -1.5f);
        rim.offsetMax = new Vector2(-cornerRadius * 0.65f, 0f);
        Image img = AddSimple(rim.gameObject, null, GlassRimLight);
        img.gameObject.AddComponent<HudHorizontalFade>();
    }

    private RectTransform CreateBarLayer(string layerName, Transform parent, float barHeight, Color color, out Image image)
    {
        RectTransform rect = NewRect(layerName, parent);
        rect.anchorMin = new Vector2(0f, 0f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
        image = AddSliced(rect.gameObject, GetRoundedSprite(barHeight * 0.42f), color);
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
            if (label.preferredWidth <= maxWidth)
                lo = mid;
            else
                hi = mid - 1;
        }

        label.text = lo > 0 ? TrimTo(value, lo) + Ellipsis : Ellipsis;
    }

    private static string TrimTo(string value, int length)
    {
        if (length > 0 && char.IsHighSurrogate(value[length - 1]))
            length--;

        return value.Substring(0, length).TrimEnd();
    }

    // ───────────────────────── Colori ─────────────────────────

    private static Color EnsureVibrantColor(Color c)
    {
        Color.RGBToHSV(c, out float h, out float s, out float v);

        if (s >= 0.12f)
            s = Mathf.Max(s, 0.65f);
        v = Mathf.Max(v, 0.90f);

        Color result = Color.HSVToRGB(h, s, v);
        result.a = 1f;
        return result;
    }

    private static Color ContrastText(Color background)
    {
        float luminance = 0.299f * background.r + 0.587f * background.g + 0.114f * background.b;
        return luminance > 0.62f ? DarkText : Color.white;
    }

    // ───────────────────────── Sprite Procedurali Ad Alta Definizione ─────────────────────────

    private Sprite GetRoundedSprite(float radiusUnits)
    {
        int key = Mathf.RoundToInt(radiusUnits * 2f);
        if (roundedSprites.TryGetValue(key, out Sprite cached) && cached != null)
            return cached;

        Sprite sprite = BuildRoundedSprite(key * 0.5f);
        roundedSprites[key] = sprite;
        return sprite;
    }

    private Sprite GetShadowSprite(float radiusUnits, float blurUnits)
    {
        int key = Mathf.RoundToInt(radiusUnits * 2f) * 1000 + Mathf.RoundToInt(blurUnits * 2f);
        if (shadowSprites.TryGetValue(key, out Sprite cached) && cached != null)
            return cached;

        Sprite sprite = BuildShadowSprite(radiusUnits, blurUnits);
        shadowSprites[key] = sprite;
        return sprite;
    }

    private Sprite GetHeartSprite()
    {
        if (heartSprite == null)
            heartSprite = BuildHeartSprite();
        return heartSprite;
    }

    private Sprite GetF1GRadarSprite()
    {
        if (f1GRadarSprite == null)
            f1GRadarSprite = BuildF1GRadarSprite();
        return f1GRadarSprite;
    }

    private Sprite GetSpeedoDialSprite()
    {
        if (speedoDialSprite == null)
            speedoDialSprite = BuildSpeedoDialSprite();
        return speedoDialSprite;
    }

    private Sprite GetSpeedoArcSprite()
    {
        if (speedoArcSprite == null)
            speedoArcSprite = BuildSpeedoArcSprite();
        return speedoArcSprite;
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

    private Sprite BuildShadowSprite(float radiusUnits, float blurUnits)
    {
        int radiusPx = Mathf.Max(1, Mathf.RoundToInt(radiusUnits * ShadowSpriteScale));
        int blurPx = Mathf.Max(1, Mathf.RoundToInt(blurUnits * ShadowSpriteScale));
        int border = radiusPx + blurPx;
        int size = border * 2 + 4;
        float half = size * 0.5f;
        float inner = half - blurPx - radiusPx;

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

                float t = Mathf.Clamp01(d / blurPx);
                float s = 1f - t;
                float a = s * s * (3f - 2f * s);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }

        return MakeSprite(pixels, size, size, border, ShadowSpriteScale, "HudShadow");
    }

    private Sprite BuildHeartSprite()
    {
        const int size = 128;
        const int sub = 4;

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int hits = 0;
                for (int sy = 0; sy < sub; sy++)
                {
                    for (int sx = 0; sx < sub; sx++)
                    {
                        float u = (x + (sx + 0.5f) / sub) / size;
                        float v = (y + (sy + 0.5f) / sub) / size;
                        float hx = (u - 0.5f) * 2.4f;
                        float hy = (v - 0.5f) * 2.4f + 0.1f;
                        float a = hx * hx + hy * hy - 1f;
                        if (a * a * a - hx * hx * hy * hy * hy <= 0f)
                            hits++;
                    }
                }

                byte alpha = (byte)(hits * 255 / (sub * sub));
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
        }

        return MakeSprite(pixels, size, size, 0, SpriteScale, "HudHeart");
    }

    /// <summary>Radar telemetrico FIA con ghiera metallica, riflesso ottico curvo, assi graduati e cerchi 1G/2G/3G.</summary>
    private Sprite BuildF1GRadarSprite()
    {
        const int size = 256;
        float center = size * 0.5f;
        float maxR = center - 4f;

        Color32[] pixels = new Color32[size * size];
        Color bgCenter = new Color(0.032f, 0.044f, 0.072f, 0.98f);
        Color bgEdge = new Color(0.068f, 0.090f, 0.145f, 0.98f);
        Color ringCol = new Color(0.28f, 0.38f, 0.54f, 0.55f);
        Color outerRimCol = new Color(0.45f, 0.58f, 0.78f, 0.92f);
        Color axisCol = new Color(0.35f, 0.45f, 0.62f, 0.45f);
        Color tickCol = new Color(0.62f, 0.74f, 0.92f, 0.72f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) - center;
                float dy = (y + 0.5f) - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);

                float edgeAlpha = Mathf.Clamp01(maxR - dist + 1.5f);
                if (edgeAlpha <= 0f)
                {
                    pixels[y * size + x] = new Color32(0, 0, 0, 0);
                    continue;
                }

                float radialShade = Mathf.Clamp01(dist / maxR);
                Color c = Color.Lerp(bgCenter, bgEdge, radialShade * radialShade);

                // Riflesso ottico vetroso nella calotta superiore sinistra
                float glossDist = Mathf.Sqrt(dx * dx + (dy - maxR * 0.42f) * (dy - maxR * 0.42f));
                if (dy > 0f && glossDist < maxR * 0.75f)
                {
                    float gFactor = (1f - glossDist / (maxR * 0.75f)) * (dy / maxR);
                    c = Color.Lerp(c, new Color(0.55f, 0.72f, 1.0f, 1f), gFactor * 0.08f);
                }

                // Assi X e Y
                float axisDist = Mathf.Min(Mathf.Abs(dx), Mathf.Abs(dy));
                if (axisDist < 1.15f && dist < maxR - 4f)
                    c = Color.Lerp(c, axisCol, 1f - (axisDist / 1.15f));

                // Tacche goniometriche ogni 15° (major ogni 45°)
                if (dist >= maxR - 9f && dist <= maxR - 2.5f)
                {
                    float angleDeg = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
                    if (angleDeg < 0f) angleDeg += 360f;
                    float mod15 = Mathf.Abs(Mathf.Repeat(angleDeg + 7.5f, 15f) - 7.5f);
                    bool isMajor = Mathf.Abs(Mathf.Repeat(angleDeg + 22.5f, 45f) - 22.5f) < 2f;
                    float minR = isMajor ? maxR - 9f : maxR - 6f;
                    if (dist >= minR && mod15 < 1.5f)
                        c = Color.Lerp(c, tickCol, (1f - mod15 / 1.5f) * (isMajor ? 1f : 0.55f));
                }

                // Anelli concentrici 1G, 2G e ghiera esterna 3G
                float d1 = Mathf.Abs(dist - maxR * 0.333f);
                float d2 = Mathf.Abs(dist - maxR * 0.666f);
                float d3 = Mathf.Abs(dist - (maxR - 1.8f));

                if (d1 < 1.25f) c = Color.Lerp(c, ringCol, 1f - d1 / 1.25f);
                if (d2 < 1.25f) c = Color.Lerp(c, ringCol, 1f - d2 / 1.25f);
                if (d3 < 2.0f) c = Color.Lerp(c, outerRimCol, 1f - d3 / 2.0f);

                c.a *= edgeAlpha;
                pixels[y * size + x] = c;
            }
        }

        return MakeSprite(pixels, size, size, 0, SpriteScale, "F1GRadarSprite");
    }

    /// <summary>Sfondo quadrante tachimetro con ghiera metallica, pista arco, zona rossa (Redline) e tacche graduate.</summary>
    private Sprite BuildSpeedoDialSprite()
    {
        const int size = 256;
        float center = size * 0.5f;
        float outerR = center - 4f;
        float innerTrackR = outerR - 18f;

        Color32[] pixels = new Color32[size * size];
        Color bgDisc = new Color(0.032f, 0.044f, 0.072f, 0.96f);
        Color rimMetallic = new Color(0.32f, 0.40f, 0.54f, 0.70f);
        Color trackBg = new Color(0.12f, 0.15f, 0.22f, 0.90f);
        Color redlineTrack = new Color(0.45f, 0.08f, 0.12f, 0.85f);
        Color tickMajor = new Color(0.82f, 0.88f, 0.98f, 0.92f);
        Color tickRed = new Color(1.00f, 0.28f, 0.34f, 0.95f);
        Color tickMinor = new Color(0.45f, 0.54f, 0.68f, 0.55f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) - center;
                float dy = (y + 0.5f) - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);

                float edgeAlpha = Mathf.Clamp01(outerR - dist + 1.5f);
                if (edgeAlpha <= 0f)
                {
                    pixels[y * size + x] = new Color32(0, 0, 0, 0);
                    continue;
                }

                float radial = Mathf.Clamp01(dist / outerR);
                Color c = Color.Lerp(bgDisc, new Color(0.06f, 0.08f, 0.13f, 0.96f), radial * radial);

                // Ghiera esterna sottile
                float rimDist = Mathf.Abs(dist - (outerR - 1.2f));
                if (rimDist < 1.4f)
                    c = Color.Lerp(c, rimMetallic, 1f - rimDist / 1.4f);

                // Angolo rispetto all'alto (-120° a +120°)
                float angleFromTop = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg;
                float halfSweep = SpeedoSweepAngle * 0.5f;
                bool inArcRange = Mathf.Abs(angleFromTop) <= halfSweep;
                float normArc = (angleFromTop + halfSweep) / SpeedoSweepAngle;
                bool isRedline = normArc >= 0.80f;

                // Pista circolare scura con zona rossa finale
                if (inArcRange && dist >= innerTrackR && dist <= outerR - 3.5f)
                {
                    float ringMask = Mathf.Clamp01(dist - innerTrackR + 1f) * Mathf.Clamp01((outerR - 3.5f) - dist + 1f);
                    c = Color.Lerp(c, isRedline ? redlineTrack : trackBg, ringMask);
                }

                // Tacche graduate ogni 12° (major ogni 24° / 30°)
                if (inArcRange && dist >= innerTrackR - 8f && dist <= innerTrackR - 1f)
                {
                    float step = Mathf.Abs(Mathf.Repeat(angleFromTop + 120f + 6f, 12f) - 6f);
                    bool isMajor = Mathf.Abs(Mathf.Repeat(angleFromTop + 120f + 15f, 30f) - 15f) < 2f;
                    float halfThick = isMajor ? 1.5f : 0.85f;
                    float minTickR = isMajor ? (innerTrackR - 8f) : (innerTrackR - 5f);

                    if (dist >= minTickR && step < halfThick)
                    {
                        Color tCol = isRedline ? tickRed : (isMajor ? tickMajor : tickMinor);
                        c = Color.Lerp(c, tCol, 1f - (step / halfThick));
                    }
                }

                c.a *= edgeAlpha;
                pixels[y * size + x] = c;
            }
        }

        return MakeSprite(pixels, size, size, 0, SpriteScale, "SpeedoDialSprite");
    }

    /// <summary>Anello bianco puro per il riempimento radiale progressivo del tachimetro.</summary>
    private Sprite BuildSpeedoArcSprite()
    {
        const int size = 256;
        float center = size * 0.5f;
        float outerR = center - 7f;
        float innerR = outerR - 14f;

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) - center;
                float dy = (y + 0.5f) - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);

                float alpha = Mathf.Clamp01(dist - innerR + 1f) * Mathf.Clamp01(outerR - dist + 1f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }

        return MakeSprite(pixels, size, size, 0, SpriteScale, "SpeedoArcSprite");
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

internal sealed class HudGradient : BaseMeshEffect
{
    private Color topColor = Color.white;
    private Color bottomColor = Color.white;

    public void SetColors(Color top, Color bottom)
    {
        topColor = top;
        bottomColor = bottom;
        if (graphic != null)
            graphic.SetVerticesDirty();
    }

    public override void ModifyMesh(VertexHelper vh)
    {
        if (!IsActive() || vh.currentVertCount == 0)
            return;

        Rect rect = graphic.rectTransform.rect;
        float height = Mathf.Max(rect.height, 0.0001f);

        UIVertex vertex = default;
        for (int i = 0; i < vh.currentVertCount; i++)
        {
            vh.PopulateUIVertex(ref vertex, i);

            float t = Mathf.Clamp01((vertex.position.y - rect.yMin) / height);
            Color g = Color.Lerp(bottomColor, topColor, t);
            Color32 c = vertex.color;
            vertex.color = new Color32(
                (byte)(c.r * g.r),
                (byte)(c.g * g.g),
                (byte)(c.b * g.b),
                (byte)(c.a * g.a));

            vh.SetUIVertex(vertex, i);
        }
    }
}

internal sealed class HudHorizontalFade : BaseMeshEffect
{
    public override void ModifyMesh(VertexHelper vh)
    {
        if (!IsActive() || vh.currentVertCount == 0)
            return;

        Rect rect = graphic.rectTransform.rect;
        float width = Mathf.Max(rect.width, 0.0001f);

        UIVertex vertex = default;
        for (int i = 0; i < vh.currentVertCount; i++)
        {
            vh.PopulateUIVertex(ref vertex, i);

            float nx = Mathf.Clamp01((vertex.position.x - rect.xMin) / width);
            float bell = Mathf.Sin(nx * Mathf.PI);
            Color32 c = vertex.color;
            vertex.color = new Color32(c.r, c.g, c.b, (byte)(c.a * bell));

            vh.SetUIVertex(vertex, i);
        }
    }
}