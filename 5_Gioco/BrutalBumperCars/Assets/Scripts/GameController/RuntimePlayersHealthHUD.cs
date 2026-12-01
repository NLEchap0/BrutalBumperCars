using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class RuntimePlayersHealthHUD : MonoBehaviour
{
    private class CarHudEntry
    {
        public BumperCarHealth car;
        public GameObject wrapperObj;
        public LayoutElement layoutElement;
        public RectTransform cardRect;
        public Image cardBgImage;
        public Text hpLabel;
        public RectTransform ghostFillRect;
        public RectTransform mainFillRect;
        public GameObject koOverlay;

        public float targetRatio = 1f;
        public float displayedRatio = 1f;
        public float ghostRatio = 1f;
        public float ghostHoldTimer;
        public float damageFlashTimer;
        public float shakeTimer;
    }

    private class LocalHeroBar
    {
        public GameObject root;
        public RectTransform panelRect;
        public Image panelBg;
        public Text titleLabel;
        public Text hpValueLabel;
        public RectTransform ghostFillRect;
        public RectTransform mainFillRect;
        public Image mainFillImage;
        public GameObject koBanner;

        public float targetRatio = 1f;
        public float displayedRatio = 1f;
        public float ghostRatio = 1f;
        public float ghostHoldTimer;
        public float damageFlashTimer;
        public float shakeTimer;
    }

    private RectTransform safeAreaRect;
    private RectTransform topBarContainer;
    private HorizontalLayoutGroup topLayoutGroup;
    private Font uiFont;

    private Sprite cardRoundedSprite;
    private Sprite barRoundedSprite;
    private Sprite glossGradientSprite;

    private readonly Dictionary<BumperCarHealth, CarHudEntry> entries = new Dictionary<BumperCarHealth, CarHudEntry>();
    private LocalHeroBar heroBar;
    private BumperCarHealth localCar;
    private Rect lastSafeArea;
    private Vector2Int lastScreenSize;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoBootstrap()
    {
        if (FindFirstObjectByType<RuntimePlayersHealthHUD>() != null)
            return;

        GameObject go = new GameObject("RuntimePlayersHealthHUD");
        DontDestroyOnLoad(go);
        go.AddComponent<RuntimePlayersHealthHUD>();
    }

    private void Awake()
    {
        uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (uiFont == null)
            uiFont = Resources.GetBuiltinResource<Font>("Arial.ttf");

        cardRoundedSprite = CreateRoundedRectSprite(96, 96, 22);
        barRoundedSprite = CreateRoundedRectSprite(48, 48, 12);
        glossGradientSprite = CreateVerticalGlossSprite(8, 64);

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
        DestroySpriteAndTexture(cardRoundedSprite);
        DestroySpriteAndTexture(barRoundedSprite);
        DestroySpriteAndTexture(glossGradientSprite);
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

    private void Update()
    {
        UpdateResponsiveLayoutIfNeeded();

        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;

        foreach (var kvp in entries)
            AnimateTopEntry(kvp.Value, dt);

        if (heroBar != null && heroBar.root.activeSelf)
            AnimateHeroBar(heroBar, dt);
    }

    private void BuildRootCanvas()
    {
        GameObject canvasObj = new GameObject("ResponsivePlayersHUD_Canvas");
        canvasObj.transform.SetParent(transform, false);

        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        GameObject safeObj = new GameObject("SafeAreaRoot");
        safeObj.transform.SetParent(canvasObj.transform, false);
        safeAreaRect = safeObj.AddComponent<RectTransform>();
        StretchFull(safeAreaRect);

        GameObject topObj = new GameObject("TopPlayersBar");
        topObj.transform.SetParent(safeAreaRect, false);
        topBarContainer = topObj.AddComponent<RectTransform>();
        topBarContainer.anchorMin = new Vector2(0.03f, 1f);
        topBarContainer.anchorMax = new Vector2(0.97f, 1f);
        topBarContainer.pivot = new Vector2(0.5f, 1f);
        topBarContainer.anchoredPosition = new Vector2(0f, -18f);
        topBarContainer.sizeDelta = new Vector2(0f, 84f);

        topLayoutGroup = topObj.AddComponent<HorizontalLayoutGroup>();
        topLayoutGroup.spacing = 14f;
        topLayoutGroup.childAlignment = TextAnchor.UpperCenter;
        topLayoutGroup.childControlWidth = true;
        topLayoutGroup.childControlHeight = true;
        topLayoutGroup.childForceExpandWidth = false;
        topLayoutGroup.childForceExpandHeight = false;

        BuildBottomLocalHeroBar();
        ApplySafeAreaAndScale();
    }

    private void UpdateResponsiveLayoutIfNeeded()
    {
        if (Screen.safeArea != lastSafeArea || Screen.width != lastScreenSize.x || Screen.height != lastScreenSize.y)
            ApplySafeAreaAndScale();
    }

    private void ApplySafeAreaAndScale()
    {
        lastSafeArea = Screen.safeArea;
        lastScreenSize = new Vector2Int(Screen.width, Screen.height);

        if (Screen.width <= 0 || Screen.height <= 0)
            return;

        Vector2 anchorMin = lastSafeArea.position;
        Vector2 anchorMax = lastSafeArea.position + lastSafeArea.size;
        anchorMin.x /= Screen.width;
        anchorMin.y /= Screen.height;
        anchorMax.x /= Screen.width;
        anchorMax.y /= Screen.height;

        safeAreaRect.anchorMin = anchorMin;
        safeAreaRect.anchorMax = anchorMax;

        float aspect = (float)Screen.width / Screen.height;
        float availableWidth = Mathf.Clamp(1920f * (aspect / (16f / 9f)), 960f, 2400f) * 0.92f;
        int count = Mathf.Max(1, entries.Count);
        float spacingTotal = topLayoutGroup.spacing * (count - 1);
        float slotBudget = (availableWidth - spacingTotal) / count;

        foreach (var kvp in entries)
        {
            CarHudEntry entry = kvp.Value;
            float targetMax = entry.car.IsLocalPlayer ? 310f : 250f;
            float computedWidth = Mathf.Clamp(slotBudget, 145f, targetMax);
            entry.layoutElement.preferredWidth = computedWidth;
            entry.layoutElement.flexibleWidth = 1f;
        }
    }

    private void RefreshCarRegistration(BumperCarHealth car)
    {
        UnregisterCar(car);
        RegisterCar(car);
    }

    private void RegisterCar(BumperCarHealth car)
    {
        if (car == null || entries.ContainsKey(car))
            return;

        CarHudEntry entry = CreateTopPlayerCard(car);
        entries.Add(car, entry);

        if (car.IsLocalPlayer)
        {
            localCar = car;
            ActivateLocalHeroBar(car);
        }

        ReorderTopCards();
        ApplySafeAreaAndScale();
    }

    private void UnregisterCar(BumperCarHealth car)
    {
        if (car == null)
            return;

        if (entries.TryGetValue(car, out CarHudEntry entry))
        {
            if (entry.wrapperObj != null)
                Destroy(entry.wrapperObj);

            entries.Remove(car);
        }

        if (localCar == car)
        {
            localCar = null;
            if (heroBar != null)
                heroBar.root.SetActive(false);
        }

        ApplySafeAreaAndScale();
    }

    private void ReorderTopCards()
    {
        List<CarHudEntry> sorted = new List<CarHudEntry>(entries.Values);
        sorted.Sort((a, b) =>
        {
            if (a.car.IsLocalPlayer != b.car.IsLocalPlayer)
                return a.car.IsLocalPlayer ? -1 : 1;

            return a.car.PlayerNumber.CompareTo(b.car.PlayerNumber);
        });

        for (int i = 0; i < sorted.Count; i++)
            sorted[i].wrapperObj.transform.SetSiblingIndex(i);
    }

    private CarHudEntry CreateTopPlayerCard(BumperCarHealth car)
    {
        bool isLocal = car.IsLocalPlayer;
        Color playerCol = EnsureVibrantColor(car.PlayerColor);

        GameObject wrapperObj = new GameObject($"HUD_Player_{car.PlayerNumber}");
        wrapperObj.transform.SetParent(topBarContainer, false);

        RectTransform wrapperRect = wrapperObj.AddComponent<RectTransform>();
        wrapperRect.sizeDelta = new Vector2(isLocal ? 300f : 240f, isLocal ? 84f : 74f);

        LayoutElement layoutElem = wrapperObj.AddComponent<LayoutElement>();
        layoutElem.preferredWidth = isLocal ? 300f : 240f;
        layoutElem.preferredHeight = isLocal ? 84f : 74f;
        layoutElem.minWidth = 140f;

        GameObject cardObj = new GameObject("CardSurface");
        cardObj.transform.SetParent(wrapperObj.transform, false);
        Image cardBg = CreateSlicedImage(cardObj, cardRoundedSprite, isLocal
            ? new Color(0.09f, 0.12f, 0.18f, 0.94f)
            : new Color(0.06f, 0.07f, 0.10f, 0.86f));
        RectTransform cardRect = cardObj.GetComponent<RectTransform>();
        StretchFull(cardRect);

        Shadow shadow = cardObj.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.6f);
        shadow.effectDistance = new Vector2(0f, -5f);

        Outline outline = cardObj.AddComponent<Outline>();
        outline.effectColor = isLocal
            ? new Color(1f, 0.84f, 0.22f, 0.9f)
            : new Color(playerCol.r, playerCol.g, playerCol.b, 0.45f);
        outline.effectDistance = isLocal ? new Vector2(2f, -2f) : new Vector2(1.2f, -1.2f);

        GameObject topGloss = new GameObject("TopHighlight");
        topGloss.transform.SetParent(cardObj.transform, false);
        CreateSimpleImage(topGloss, glossGradientSprite, new Color(1f, 1f, 1f, isLocal ? 0.09f : 0.04f));
        RectTransform glossRect = topGloss.GetComponent<RectTransform>();
        glossRect.anchorMin = new Vector2(0f, 0.5f);
        glossRect.anchorMax = Vector2.one;
        glossRect.offsetMin = Vector2.zero;
        glossRect.offsetMax = Vector2.zero;

        GameObject badgeNumObj = new GameObject("NumberBadge");
        badgeNumObj.transform.SetParent(cardObj.transform, false);
        CreateSlicedImage(badgeNumObj, barRoundedSprite, playerCol);
        RectTransform badgeNumRect = badgeNumObj.GetComponent<RectTransform>();
        badgeNumRect.anchorMin = new Vector2(0f, 0.5f);
        badgeNumRect.anchorMax = new Vector2(0f, 0.5f);
        badgeNumRect.pivot = new Vector2(0f, 0.5f);
        badgeNumRect.anchoredPosition = new Vector2(12f, 0f);
        badgeNumRect.sizeDelta = new Vector2(36f, 36f);

        Text numText = CreateText("NumText", badgeNumObj.transform, TextAnchor.MiddleCenter, 17, FontStyle.Bold, Color.white);
        StretchFull(numText.rectTransform);
        numText.text = $"P{car.PlayerNumber}";

        Text nameText = CreateText("PlayerLabel", cardObj.transform, TextAnchor.MiddleLeft, isLocal ? 16 : 15, FontStyle.Bold, Color.white);
        RectTransform nameRect = nameText.rectTransform;
        nameRect.anchorMin = new Vector2(0f, 0.50f);
        nameRect.anchorMax = new Vector2(0.72f, 0.92f);
        nameRect.offsetMin = new Vector2(56f, 0f);
        nameRect.offsetMax = new Vector2(0f, 0f);
        nameText.text = car.DisplayName;

        Text hpLabelRef = null;
        if (isLocal)
        {
            GameObject youTagObj = new GameObject("YouBadge");
            youTagObj.transform.SetParent(cardObj.transform, false);
            CreateSlicedImage(youTagObj, barRoundedSprite, new Color(1f, 0.80f, 0.14f, 1f));
            RectTransform youRect = youTagObj.GetComponent<RectTransform>();
            youRect.anchorMin = new Vector2(1f, 0.72f);
            youRect.anchorMax = new Vector2(1f, 0.72f);
            youRect.pivot = new Vector2(1f, 0.5f);
            youRect.anchoredPosition = new Vector2(-12f, 0f);
            youRect.sizeDelta = new Vector2(44f, 22f);

            Text youTxt = CreateText("YouText", youTagObj.transform, TextAnchor.MiddleCenter, 12, FontStyle.Bold, new Color(0.08f, 0.08f, 0.1f, 1f), false);
            StretchFull(youTxt.rectTransform);
            youTxt.text = "TU";
        }
        else
        {
            hpLabelRef = CreateText("HpLabel", cardObj.transform, TextAnchor.MiddleRight, 13, FontStyle.Bold, new Color(0.78f, 0.83f, 0.92f, 1f));
            RectTransform hpRect = hpLabelRef.rectTransform;
            hpRect.anchorMin = new Vector2(0.65f, 0.50f);
            hpRect.anchorMax = new Vector2(1f, 0.92f);
            hpRect.offsetMin = new Vector2(0f, 0f);
            hpRect.offsetMax = new Vector2(-12f, 0f);
        }

        GameObject trackObj = new GameObject("HealthTrack");
        trackObj.transform.SetParent(cardObj.transform, false);
        CreateSlicedImage(trackObj, barRoundedSprite, new Color(0.14f, 0.16f, 0.22f, 1f));
        RectTransform trackRect = trackObj.GetComponent<RectTransform>();
        trackRect.anchorMin = new Vector2(0f, 0.16f);
        trackRect.anchorMax = new Vector2(1f, 0.42f);
        trackRect.offsetMin = new Vector2(56f, 0f);
        trackRect.offsetMax = new Vector2(-12f, 0f);

        RectTransform ghostRect = CreateBarLayer("GhostBar", trackObj.transform, new Color(1f, 1f, 1f, 0.8f));
        RectTransform fillRect = CreateBarLayer("MainBar", trackObj.transform, playerCol);

        GameObject barGloss = new GameObject("BarGloss");
        barGloss.transform.SetParent(trackObj.transform, false);
        CreateSimpleImage(barGloss, glossGradientSprite, new Color(1f, 1f, 1f, 0.22f));
        StretchFull(barGloss.GetComponent<RectTransform>());

        CreateBarSegments(trackObj.transform, 4);

        GameObject koObj = new GameObject("KO_Overlay");
        koObj.transform.SetParent(cardObj.transform, false);
        CreateSlicedImage(koObj, cardRoundedSprite, new Color(0.55f, 0.06f, 0.10f, 0.82f));
        StretchFull(koObj.GetComponent<RectTransform>());

        Text koTxt = CreateText("KOText", koObj.transform, TextAnchor.MiddleCenter, 18, FontStyle.Bold, Color.white);
        StretchFull(koTxt.rectTransform);
        koTxt.text = "ELIMINATO";
        koObj.SetActive(false);

        float ratio = car.MaxHealth > 0f ? Mathf.Clamp01(car.CurrentHealth / car.MaxHealth) : 1f;

        CarHudEntry entry = new CarHudEntry
        {
            car = car,
            wrapperObj = wrapperObj,
            layoutElement = layoutElem,
            cardRect = cardRect,
            cardBgImage = cardBg,
            hpLabel = hpLabelRef,
            ghostFillRect = ghostRect,
            mainFillRect = fillRect,
            koOverlay = koObj,
            targetRatio = ratio,
            displayedRatio = ratio,
            ghostRatio = ratio
        };

        if (hpLabelRef != null)
            hpLabelRef.text = $"{Mathf.CeilToInt(car.CurrentHealth)}";

        koObj.SetActive(ratio <= 0f);
        return entry;
    }

    private void BuildBottomLocalHeroBar()
    {
        GameObject rootObj = new GameObject("LocalPlayerHeroHUD");
        rootObj.transform.SetParent(safeAreaRect, false);

        Image panelBg = CreateSlicedImage(rootObj, cardRoundedSprite, new Color(0.06f, 0.08f, 0.12f, 0.92f));
        RectTransform rootRect = rootObj.GetComponent<RectTransform>();
        rootRect.anchorMin = new Vector2(0.5f, 0f);
        rootRect.anchorMax = new Vector2(0.5f, 0f);
        rootRect.pivot = new Vector2(0.5f, 0f);
        rootRect.anchoredPosition = new Vector2(0f, 26f);
        rootRect.sizeDelta = new Vector2(460f, 68f);

        Shadow shadow = rootObj.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
        shadow.effectDistance = new Vector2(0f, -6f);

        Outline outline = rootObj.AddComponent<Outline>();
        outline.effectColor = new Color(1f, 0.84f, 0.22f, 0.85f);
        outline.effectDistance = new Vector2(2f, -2f);

        Text title = CreateText("HeroTitle", rootObj.transform, TextAnchor.MiddleLeft, 16, FontStyle.Bold, new Color(1f, 0.86f, 0.28f, 1f));
        RectTransform titleRect = title.rectTransform;
        titleRect.anchorMin = new Vector2(0f, 0.52f);
        titleRect.anchorMax = new Vector2(0.65f, 0.94f);
        titleRect.offsetMin = new Vector2(18f, 0f);
        titleRect.offsetMax = new Vector2(0f, 0f);

        Text hpVal = CreateText("HeroHP", rootObj.transform, TextAnchor.MiddleRight, 18, FontStyle.Bold, Color.white);
        RectTransform hpRect = hpVal.rectTransform;
        hpRect.anchorMin = new Vector2(0.55f, 0.52f);
        hpRect.anchorMax = new Vector2(1f, 0.94f);
        hpRect.offsetMin = new Vector2(0f, 0f);
        hpRect.offsetMax = new Vector2(-18f, 0f);

        GameObject trackObj = new GameObject("HeroTrack");
        trackObj.transform.SetParent(rootObj.transform, false);
        CreateSlicedImage(trackObj, barRoundedSprite, new Color(0.14f, 0.16f, 0.22f, 1f));
        RectTransform trackRect = trackObj.GetComponent<RectTransform>();
        trackRect.anchorMin = new Vector2(0f, 0.15f);
        trackRect.anchorMax = new Vector2(1f, 0.46f);
        trackRect.offsetMin = new Vector2(18f, 0f);
        trackRect.offsetMax = new Vector2(-18f, 0f);

        RectTransform ghostRect = CreateBarLayer("HeroGhost", trackObj.transform, new Color(1f, 1f, 1f, 0.85f));
        RectTransform fillRect = CreateBarLayer("HeroFill", trackObj.transform, new Color(0.16f, 0.72f, 1f, 1f));

        GameObject glossObj = new GameObject("HeroGloss");
        glossObj.transform.SetParent(trackObj.transform, false);
        CreateSimpleImage(glossObj, glossGradientSprite, new Color(1f, 1f, 1f, 0.25f));
        StretchFull(glossObj.GetComponent<RectTransform>());

        CreateBarSegments(trackObj.transform, 4);

        GameObject koObj = new GameObject("HeroKO");
        koObj.transform.SetParent(rootObj.transform, false);
        CreateSlicedImage(koObj, cardRoundedSprite, new Color(0.75f, 0.08f, 0.12f, 0.90f));
        StretchFull(koObj.GetComponent<RectTransform>());

        Text koTxt = CreateText("HeroKOText", koObj.transform, TextAnchor.MiddleCenter, 20, FontStyle.Bold, Color.white);
        StretchFull(koTxt.rectTransform);
        koTxt.text = "SEI STATO ELIMINATO — RESPAWN IN CORSO...";
        koObj.SetActive(false);

        heroBar = new LocalHeroBar
        {
            root = rootObj,
            panelRect = rootRect,
            panelBg = panelBg,
            titleLabel = title,
            hpValueLabel = hpVal,
            ghostFillRect = ghostRect,
            mainFillRect = fillRect,
            mainFillImage = fillRect.GetComponent<Image>(),
            koBanner = koObj
        };

        rootObj.SetActive(false);
    }

    private void ActivateLocalHeroBar(BumperCarHealth car)
    {
        if (heroBar == null)
            return;

        Color vibrant = EnsureVibrantColor(car.PlayerColor);
        heroBar.root.SetActive(true);
        heroBar.titleLabel.text = $"★ TU  •  {car.DisplayName}";
        heroBar.mainFillImage.color = vibrant;

        float ratio = car.MaxHealth > 0f ? Mathf.Clamp01(car.CurrentHealth / car.MaxHealth) : 1f;
        heroBar.targetRatio = ratio;
        heroBar.displayedRatio = ratio;
        heroBar.ghostRatio = ratio;
        heroBar.hpValueLabel.text = $"{Mathf.CeilToInt(car.CurrentHealth)} <size=13><color=#9AA4B8>/ {Mathf.CeilToInt(car.MaxHealth)}</color></size>";
        heroBar.koBanner.SetActive(ratio <= 0f);
    }

    private void HandleHealthChanged(BumperCarHealth car, float current, float max)
    {
        float ratio = max > 0f ? Mathf.Clamp01(current / max) : 0f;

        if (entries.TryGetValue(car, out CarHudEntry entry))
        {
            bool damaged = ratio < entry.targetRatio;
            if (damaged)
            {
                entry.ghostHoldTimer = 0.25f;
                entry.damageFlashTimer = 0.24f;
                entry.shakeTimer = 0.20f;
            }
            else if (ratio > entry.targetRatio)
            {
                entry.ghostRatio = ratio;
                entry.ghostFillRect.anchorMax = new Vector2(ratio, 1f);
            }

            entry.targetRatio = ratio;
            if (entry.hpLabel != null)
                entry.hpLabel.text = $"{Mathf.CeilToInt(current)}";

            entry.koOverlay.SetActive(ratio <= 0f);
        }

        if (car == localCar && heroBar != null && heroBar.root.activeSelf)
        {
            bool damaged = ratio < heroBar.targetRatio;
            if (damaged)
            {
                heroBar.ghostHoldTimer = 0.28f;
                heroBar.damageFlashTimer = 0.26f;
                heroBar.shakeTimer = 0.22f;
            }
            else if (ratio > heroBar.targetRatio)
            {
                heroBar.ghostRatio = ratio;
                heroBar.ghostFillRect.anchorMax = new Vector2(ratio, 1f);
            }

            heroBar.targetRatio = ratio;
            heroBar.hpValueLabel.text = $"{Mathf.CeilToInt(current)} <size=13><color=#9AA4B8>/ {Mathf.CeilToInt(max)}</color></size>";
            heroBar.koBanner.SetActive(ratio <= 0f);
        }
    }

    private void AnimateTopEntry(CarHudEntry item, float dt)
    {
        item.displayedRatio = Mathf.Lerp(item.displayedRatio, item.targetRatio, 1f - Mathf.Exp(-18f * dt));
        item.mainFillRect.anchorMax = new Vector2(item.displayedRatio, 1f);

        if (item.ghostHoldTimer > 0f)
            item.ghostHoldTimer -= dt;
        else
        {
            item.ghostRatio = Mathf.Lerp(item.ghostRatio, item.targetRatio, 1f - Mathf.Exp(-6f * dt));
            item.ghostFillRect.anchorMax = new Vector2(item.ghostRatio, 1f);
        }

        Color baseBg = item.car.IsLocalPlayer
            ? new Color(0.09f, 0.12f, 0.18f, 0.94f)
            : new Color(0.06f, 0.07f, 0.10f, 0.86f);

        if (item.damageFlashTimer > 0f)
        {
            item.damageFlashTimer = Mathf.Max(0f, item.damageFlashTimer - dt);
            item.cardBgImage.color = Color.Lerp(baseBg, new Color(0.55f, 0.08f, 0.12f, 0.96f), item.damageFlashTimer / 0.24f);
        }
        else
        {
            item.cardBgImage.color = baseBg;
        }

        if (item.shakeTimer > 0f)
        {
            item.shakeTimer = Mathf.Max(0f, item.shakeTimer - dt);
            float offset = Mathf.Sin(Time.time * 80f) * (item.shakeTimer * 26f);
            item.cardRect.anchoredPosition = new Vector2(offset, 0f);
        }
        else
        {
            item.cardRect.anchoredPosition = Vector2.zero;
        }
    }

    private void AnimateHeroBar(LocalHeroBar bar, float dt)
    {
        bar.displayedRatio = Mathf.Lerp(bar.displayedRatio, bar.targetRatio, 1f - Mathf.Exp(-18f * dt));
        bar.mainFillRect.anchorMax = new Vector2(bar.displayedRatio, 1f);

        if (bar.ghostHoldTimer > 0f)
            bar.ghostHoldTimer -= dt;
        else
        {
            bar.ghostRatio = Mathf.Lerp(bar.ghostRatio, bar.targetRatio, 1f - Mathf.Exp(-6f * dt));
            bar.ghostFillRect.anchorMax = new Vector2(bar.ghostRatio, 1f);
        }

        Color baseBg = new Color(0.06f, 0.08f, 0.12f, 0.92f);
        if (bar.damageFlashTimer > 0f)
        {
            bar.damageFlashTimer = Mathf.Max(0f, bar.damageFlashTimer - dt);
            bar.panelBg.color = Color.Lerp(baseBg, new Color(0.55f, 0.08f, 0.12f, 0.96f), bar.damageFlashTimer / 0.26f);
        }
        else
        {
            bar.panelBg.color = baseBg;
        }

        if (bar.shakeTimer > 0f)
        {
            bar.shakeTimer = Mathf.Max(0f, bar.shakeTimer - dt);
            float offset = Mathf.Sin(Time.time * 80f) * (bar.shakeTimer * 30f);
            bar.panelRect.anchoredPosition = new Vector2(offset, 26f);
        }
        else
        {
            bar.panelRect.anchoredPosition = new Vector2(0f, 26f);
        }
    }

    private static Image CreateSlicedImage(GameObject target, Sprite sprite, Color color)
    {
        Image img = target.AddComponent<Image>();
        img.sprite = sprite;
        img.type = Image.Type.Sliced;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private static Image CreateSimpleImage(GameObject target, Sprite sprite, Color color)
    {
        Image img = target.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private RectTransform CreateBarLayer(string name, Transform parent, Color color)
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        CreateSlicedImage(obj, barRoundedSprite, color);
        RectTransform rect = obj.GetComponent<RectTransform>();
        StretchFull(rect);
        return rect;
    }

    private static void CreateBarSegments(Transform trackParent, int divisions)
    {
        for (int i = 1; i < divisions; i++)
        {
            float normalizedX = (float)i / divisions;
            GameObject tick = new GameObject($"Tick_{i}");
            tick.transform.SetParent(trackParent, false);

            Image img = tick.AddComponent<Image>();
            img.color = new Color(0.05f, 0.06f, 0.09f, 0.55f);
            img.raycastTarget = false;

            RectTransform r = tick.GetComponent<RectTransform>();
            r.anchorMin = new Vector2(normalizedX, 0f);
            r.anchorMax = new Vector2(normalizedX, 1f);
            r.sizeDelta = new Vector2(2f, 0f);
        }
    }

    private Text CreateText(string name, Transform parent, TextAnchor align, int size, FontStyle style, Color color, bool withShadow = true)
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);

        Text txt = obj.AddComponent<Text>();
        txt.font = uiFont;
        txt.alignment = align;
        txt.fontSize = size;
        txt.fontStyle = style;
        txt.color = color;
        txt.supportRichText = true;
        txt.horizontalOverflow = HorizontalWrapMode.Overflow;
        txt.raycastTarget = false;

        if (withShadow)
        {
            Shadow s = obj.AddComponent<Shadow>();
            s.effectColor = new Color(0f, 0f, 0f, 0.8f);
            s.effectDistance = new Vector2(1f, -1.5f);
        }

        return txt;
    }

    private static void StretchFull(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static Color EnsureVibrantColor(Color c)
    {
        Color.RGBToHSV(c, out float h, out float s, out float v);
        if (s < 0.55f) s = 0.75f;
        if (v < 0.75f) v = 0.95f;
        return Color.HSVToRGB(h, s, v);
    }

    private static Sprite CreateRoundedRectSprite(int width, int height, int radius)
    {
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color[] pixels = new Color[width * height];
        float r = radius;

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float dx = 0f;
                float dy = 0f;

                if (x < r) dx = r - x - 0.5f;
                else if (x >= width - r) dx = x - (width - r) + 0.5f;

                if (y < r) dy = r - y - 0.5f;
                else if (y >= height - r) dy = y - (height - r) + 0.5f;

                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(r - dist + 0.5f);
                pixels[y * width + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();

        Vector4 border = new Vector4(radius, radius, radius, radius);
        return Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
    }

    private static Sprite CreateVerticalGlossSprite(int width, int height)
    {
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color[] pixels = new Color[width * height];
        for (int y = 0; y < height; y++)
        {
            float t = (float)y / (height - 1);
            float alpha = Mathf.Pow(t, 1.8f);
            for (int x = 0; x < width; x++)
                pixels[y * width + x] = new Color(1f, 1f, 1f, alpha);
        }

        tex.SetPixels(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f);
    }
}