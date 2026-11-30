using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class RuntimePlayersHealthHUD : MonoBehaviour
{
    private class CarHudItem
    {
        public GameObject root;
        public Text nameLabel;
        public Text hpLabel;
        public RectTransform fillRect;
        public Image fillImage;
    }

    private RectTransform containerRect;
    private Font builtinFont;
    private readonly Dictionary<BumperCarHealth, CarHudItem> hudItems = new Dictionary<BumperCarHealth, CarHudItem>();

    // Si avvia automaticamente quando parte il gioco, anche se non lo trascini nella scena!
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoCreateHUD()
    {
        if (FindFirstObjectByType<RuntimePlayersHealthHUD>() != null)
            return;

        GameObject hudManager = new GameObject("RuntimePlayersHealthHUD");
        DontDestroyOnLoad(hudManager);
        hudManager.AddComponent<RuntimePlayersHealthHUD>();
    }

    private void Awake()
    {
        builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (builtinFont == null)
            builtinFont = Resources.GetBuiltinResource<Font>("Arial.ttf");

        BuildCanvasAndContainer();
    }

    private void OnEnable()
    {
        foreach (BumperCarHealth car in BumperCarHealth.AllCars)
            CreateCarCard(car);

        BumperCarHealth.OnCarRegistered += CreateCarCard;
        BumperCarHealth.OnCarUnregistered += RemoveCarCard;
        BumperCarHealth.OnAnyCarHealthChanged += UpdateCarCard;
    }

    private void OnDisable()
    {
        BumperCarHealth.OnCarRegistered -= CreateCarCard;
        BumperCarHealth.OnCarUnregistered -= RemoveCarCard;
        BumperCarHealth.OnAnyCarHealthChanged -= UpdateCarCard;
    }

    private void BuildCanvasAndContainer()
    {
        // 1. Crea il Canvas dedicato
        GameObject canvasObj = new GameObject("AutoHealthHUD_Canvas");
        canvasObj.transform.SetParent(transform, false);

        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        // 2. Crea il contenitore in alto al centro
        GameObject containerObj = new GameObject("PlayersContainer");
        containerObj.transform.SetParent(canvasObj.transform, false);

        containerRect = containerObj.AddComponent<RectTransform>();
        containerRect.anchorMin = new Vector2(0.5f, 1f);
        containerRect.anchorMax = new Vector2(0.5f, 1f);
        containerRect.pivot = new Vector2(0.5f, 1f);
        containerRect.anchoredPosition = new Vector2(0f, -20f);

        HorizontalLayoutGroup layout = containerObj.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 16f;
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.childControlWidth = false;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;

        ContentSizeFitter fitter = containerObj.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    }

    private void CreateCarCard(BumperCarHealth car)
    {
        if (car == null || hudItems.ContainsKey(car))
            return;

        // Pannello principale della card (220x64 px)
        GameObject cardObj = new GameObject($"Card_{car.PlayerName}");
        cardObj.transform.SetParent(containerRect, false);

        RectTransform cardRect = cardObj.AddComponent<RectTransform>();
        cardRect.sizeDelta = new Vector2(220f, 64f);

        Image cardBg = cardObj.AddComponent<Image>();
        cardBg.color = new Color(0.08f, 0.09f, 0.12f, 0.85f);

        // Testo Nome Player (in alto a sinistra)
        Text nameText = CreateTextElement("NameText", cardObj.transform, TextAnchor.MiddleLeft, 16, FontStyle.Bold);
        RectTransform nameRect = nameText.rectTransform;
        nameRect.anchorMin = new Vector2(0f, 0.5f);
        nameRect.anchorMax = new Vector2(0.65f, 1f);
        nameRect.offsetMin = new Vector2(12f, 0f);
        nameRect.offsetMax = new Vector2(0f, -4f);
        nameText.text = car.PlayerName;

        // Testo Valore numerico HP (in alto a destra)
        Text hpText = CreateTextElement("HpText", cardObj.transform, TextAnchor.MiddleRight, 15, FontStyle.Normal);
        RectTransform hpRect = hpText.rectTransform;
        hpRect.anchorMin = new Vector2(0.65f, 0.5f);
        hpRect.anchorMax = new Vector2(1f, 1f);
        hpRect.offsetMin = new Vector2(0f, 0f);
        hpRect.offsetMax = new Vector2(-12f, -4f);

        // Sfondo barra della vita (parte bassa della card)
        GameObject barBgObj = new GameObject("BarBackground");
        barBgObj.transform.SetParent(cardObj.transform, false);
        RectTransform barBgRect = barBgObj.AddComponent<RectTransform>();
        barBgRect.anchorMin = new Vector2(0f, 0f);
        barBgRect.anchorMax = new Vector2(1f, 0.42f);
        barBgRect.offsetMin = new Vector2(12f, 10f);
        barBgRect.offsetMax = new Vector2(-12f, -2f);

        Image barBgImage = barBgObj.AddComponent<Image>();
        barBgImage.color = new Color(0.2f, 0.22f, 0.26f, 1f);

        // Riempimento barra (usa anchorMax.x per scalare senza bisogno di Sprite!)
        GameObject fillObj = new GameObject("BarFill");
        fillObj.transform.SetParent(barBgObj.transform, false);
        RectTransform fillRect = fillObj.AddComponent<RectTransform>();
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = Vector2.one;
        fillRect.offsetMin = Vector2.zero;
        fillRect.offsetMax = Vector2.zero;

        Image fillImage = fillObj.AddComponent<Image>();
        fillImage.color = car.PlayerColor;

        CarHudItem item = new CarHudItem
        {
            root = cardObj,
            nameLabel = nameText,
            hpLabel = hpText,
            fillRect = fillRect,
            fillImage = fillImage
        };

        hudItems.Add(car, item);
        UpdateCarCard(car, car.CurrentHealth, car.MaxHealth);
    }

    private void RemoveCarCard(BumperCarHealth car)
    {
        if (car != null && hudItems.TryGetValue(car, out CarHudItem item))
        {
            if (item.root != null)
                Destroy(item.root);

            hudItems.Remove(car);
        }
    }

    private void UpdateCarCard(BumperCarHealth car, float current, float max)
    {
        if (!hudItems.TryGetValue(car, out CarHudItem item))
            return;

        float ratio = max > 0f ? Mathf.Clamp01(current / max) : 0f;
        item.fillRect.anchorMax = new Vector2(ratio, 1f);
        item.hpLabel.text = $"{Mathf.CeilToInt(current)}/{Mathf.CeilToInt(max)}";

        // Se muore, scurisce leggermente la card
        if (ratio <= 0f)
            item.nameLabel.color = ratio <= 0f
                ? new Color(1f, 0.35f, 0.35f, 0.8f)
                : Color.white;
    }

    private Text CreateTextElement(string objName, Transform parent, TextAnchor alignment, int fontSize, FontStyle style)
    {
        GameObject textObj = new GameObject(objName);
        textObj.transform.SetParent(parent, false);

        Text text = textObj.AddComponent<Text>();
        text.font = builtinFont;
        text.alignment = alignment;
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.color = Color.white;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;

        return text;
    }
}