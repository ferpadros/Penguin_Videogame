using System;
using TMPro;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;
using UnityEngine.UI;

[RequireComponent(typeof(CanvasScaler))]
public sealed class SurvivalHud : MonoBehaviour
{
    [Header("Keyboard play")]
    [SerializeField] private PlayerScript player;
    [Tooltip("The RL penguin the player teams up with.")]
    [FormerlySerializedAs("trainingPenguin")]
    [SerializeField] private RLAgentScript teammate;
    [Tooltip("Behavior-tree penguin used only as the RL agent's partner during training; the player replaces it.")]
    [FormerlySerializedAs("partner")]
    [SerializeField] private AgentScript trainingPartner;
    [SerializeField] private Camera overviewCamera;
    [SerializeField] private Camera playerCamera;

    [Header("Existing UI")]
    [SerializeField] private TMP_FontAsset font;
    [SerializeField] private TextMeshProUGUI oldPrompt;
    [SerializeField] private GameObject oldScore;

    private static readonly Color Ink = new Color32(9, 24, 39, 248);
    private static readonly Color Track = new Color32(43, 68, 87, 255);
    private static readonly Color Text = new Color32(241, 250, 255, 255);
    private static readonly Color Muted = new Color32(172, 202, 221, 255);
    private static readonly Color Ice = new Color32(137, 226, 246, 255);
    private static readonly Color Amber = new Color32(255, 201, 111, 255);

    private LogicScript logic;
    private EggScript egg;
    private RectTransform root;
    private RectTransform briefing;
    private RectTransform hud;
    private RectTransform warning;
    private RectTransform prompt;
    private TextMeshProUGUI warningText;
    private TextMeshProUGUI promptKey;
    private TextMeshProUGUI promptText;
    private TextMeshProUGUI timer;
    private TextMeshProUGUI hungerPercent;
    private TextMeshProUGUI partnerPercent;
    private TextMeshProUGUI partnerAction;
    private TextMeshProUGUI warmthState;
    private Image hungerFill;
    private Image warmthFill;
    private Image partnerFill;
    private Button roundButton;
    private string skuaWarning;
    private float showSkuaWarningUntil;

    public void ShowBriefing(LogicScript game)
    {
        logic = game;
        egg = game.eggController;

        // The player takes over the behavior-tree penguin's place (it was only the RL agent's
        // training partner): start on the ground at its position.
        Vector3 start = trainingPartner.transform.position;
        if (NavMesh.SamplePosition(start, out NavMeshHit ground, 6f, NavMesh.AllAreas))
            start = ground.position;
        player.transform.SetPositionAndRotation(start, trainingPartner.transform.rotation);
        trainingPartner.gameObject.SetActive(false);
        teammate.SetPartner(player.gameObject);
        oldPrompt.enabled = false;
        oldScore.SetActive(false);

        CanvasScaler scaler = GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

        root = Rect("Survival UI", transform);
        Stretch(root);
        BuildHud();
        hud.gameObject.SetActive(false);

        briefing = ScreenShade("Briefing");
        Vector2 center = new Vector2(0.5f, 0.5f);
        RectTransform card = Panel("How to play", briefing, center, center, Vector2.zero, 520, 442, Ink);
        Panel("Accent", card, Vector2.up, Vector2.up, Vector2.zero, 520, 4, Ice);
        Label("Title", card, 34, 24, 452, 60, 42, "Penguin Survival", Text, FontStyles.Bold);
        Label("Objective", card, 34, 86, 452, 58, 21,
            $"Protect the egg and keep both penguins fed until the {Clock(Mathf.CeilToInt(game.gameDurationSeconds))} timer runs out.", Muted);
        Panel("Divider", card, Vector2.up, Vector2.up, new Vector2(34, -156), 452, 1, Track);
        BriefingControl(card, 170, "Arrow keys", "Walk and turn");
        BriefingControl(card, 208, "Enter", "Warm the egg or hunt at the shore");
        BriefingControl(card, 246, "Space", "Scare a nearby skua");
        BriefingControl(card, 284, "Esc", "Stop warming the egg or hunting");
        roundButton = ActionButton(card, 332, "Start round", StartRound);
        QuitButton(card, 384);
    }

    private void StartRound()
    {
        roundButton = null;
        briefing.gameObject.SetActive(false);

        player.gameObject.SetActive(true);
        overviewCamera.gameObject.SetActive(false);
        playerCamera.gameObject.SetActive(true);

        egg.AlwaysShowWarmth = true;
        egg.coldSlider.gameObject.SetActive(true);
        hud.gameObject.SetActive(true);
        EnemyScript.ThreatenedNest += ShowSkuaWarning;
        logic.BeginRound();
        RefreshHud();
    }

    private void BuildHud()
    {
        Vector2 top = new Vector2(0.5f, 1f);
        hud = Rect("Round HUD", root);
        Stretch(hud);

        RectTransform team = Panel("Penguin status", hud, Vector2.up, Vector2.up, new Vector2(22, -22), 254, 145, Ink);
        Panel("Accent", team, Vector2.up, Vector2.up, Vector2.zero, 254, 3, Ice);
        Label("Your hunger", team, 16, 11, 176, 24, 17, "Your hunger", Text, FontStyles.Bold);
        hungerPercent = Label("Your hunger value", team, 190, 11, 48, 24, 16, "", Muted,
            alignment: TextAlignmentOptions.MidlineRight);
        hungerFill = StyleMeter(player.hungerSlider, team, new Vector2(16, -39), 222);

        Label("Partner hunger", team, 16, 57, 176, 24, 17, "Partner hunger", Text, FontStyles.Bold);
        partnerPercent = Label("Partner hunger value", team, 190, 57, 48, 24, 16, "", Muted,
            alignment: TextAlignmentOptions.MidlineRight);
        RectTransform partnerTrack = Panel("Partner hunger track", team, Vector2.up, Vector2.up,
            new Vector2(16, -85), 222, 8, Track);
        RectTransform partnerFillRect = Panel("Fill", partnerTrack, Vector2.up, Vector2.up, Vector2.zero, 222, 8, Ice);
        partnerFill = partnerFillRect.GetComponent<Image>();
        partnerAction = Label("Partner action", team, 16, 103, 222, 26, 17, "", Muted);

        RectTransform nest = Panel("Nest and timer", hud, top, top, new Vector2(0, -22), 322, 108, Ink);
        Panel("Accent", nest, Vector2.up, Vector2.up, Vector2.zero, 322, 3, Ice);
        Label("Timer label", nest, 16, 10, 170, 34, 18, "Time left", Muted, FontStyles.Bold);
        timer = Label("Countdown", nest, 191, 8, 115, 36, 31, "", Text, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
        Label("Egg warmth", nest, 16, 47, 150, 21, 17, "Egg warmth", Text, FontStyles.Bold);
        warmthState = Label("Warmth status", nest, 144, 47, 162, 21, 16, "", Muted,
            alignment: TextAlignmentOptions.MidlineRight);
        warmthFill = StyleMeter(egg.coldSlider, nest, new Vector2(16, -80), 290);

        warning = Panel("Danger warning", hud, top, top, new Vector2(0, -143), 372, 43, Ink);
        Panel("Warning accent", warning, Vector2.up, Vector2.up, Vector2.zero, 4, 43, Amber);
        warningText = Label("Warning", warning, 16, 0, 340, 43, 18, "", Amber, FontStyles.Bold,
            TextAlignmentOptions.Center);
        warning.gameObject.SetActive(false);

        Vector2 bottom = new Vector2(0.5f, 0);
        prompt = Panel("Interaction prompt", hud, bottom, bottom, new Vector2(0, 28), 428, 51, Ink);
        RectTransform key = Panel("Key", prompt, Vector2.up, Vector2.up, new Vector2(12, -9), 66, 33, Track);
        promptKey = Label("Key label", key, 0, 0, 66, 33, 17, "", Ice, FontStyles.Bold, TextAlignmentOptions.Center);
        promptText = Label("Action", prompt, 92, 0, 320, 51, 19, "", Text);
        prompt.gameObject.SetActive(false);
    }

    void Update()
    {
        if (roundButton != null && Keyboard.current != null && Keyboard.current.enterKey.wasPressedThisFrame)
            roundButton.onClick.Invoke();
    }

    void LateUpdate()
    {
        if (hud != null && hud.gameObject.activeSelf) RefreshHud();
    }

    private void RefreshHud()
    {
        timer.text = Clock(Mathf.CeilToInt(logic.SecondsRemaining));
        float ownHunger = Mathf.Clamp(player.GetHungerLevel(), 0, 100);
        float otherHunger = Mathf.Clamp(teammate.GetHungerLevel(), 0, 100);
        float warmth = Mathf.Clamp(egg.GetColdLevel(), 0, EggScript.MAX_COLD_LEVEL);

        hungerPercent.SetText("{0:0}%", ownHunger);
        partnerPercent.SetText("{0:0}%", otherHunger);
        hungerFill.color = ownHunger <= 25 ? Amber : Ice;
        partnerFill.color = otherHunger <= 25 ? Amber : Ice;
        partnerFill.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 222 * otherHunger / 100f);
        partnerAction.text = GetPartnerAction();
        warmthFill.color = warmth <= 25 ? Amber : Ice;
        warmthState.color = warmth <= 25 ? Amber : Muted;
        warmthState.text = GetWarmthStatus(warmth);

        string alert = Time.time < showSkuaWarningUntil ? skuaWarning
            : warmth <= 25 && egg.IsAlone() ? "The egg is getting too cold!"
            : ownHunger <= 25 && !player.IsHunting() ? "You're getting hungry. Head to the shore."
            : "";
        warningText.text = alert;
        warning.gameObject.SetActive(alert.Length > 0);

        (string key, string action) = GetInteraction();
        prompt.gameObject.SetActive(key.Length > 0);
        promptKey.text = key;
        promptText.text = action;
    }

    private string GetPartnerAction()
    {
        if (teammate.IsIncubating()) return "Keeping the egg warm";
        if (teammate.IsHunting()) return "Feeding at sea";

        return teammate.CurrentState switch
        {
            RLAgentScript.AgentState.Incubating => "Heading to the nest",
            RLAgentScript.AgentState.Hunting => "Heading to the shore",
            RLAgentScript.AgentState.Attacking => "Chasing a skua",
            _ => "Near the colony"
        };
    }

    private string GetWarmthStatus(float warmth)
    {
        if (!egg.IsAlone()) return warmth >= EggScript.MAX_COLD_LEVEL ? "Protected" : "Warming";
        return warmth <= 25 ? "Freezing" : "Unattended";
    }

    private (string key, string action) GetInteraction()
    {
        if (player.IsIncubating()) return ("Esc", "Leave the nest");
        if (player.IsHunting()) return ("Esc", "Return to shore");
        if (player.CanHunt) return ("Enter", "Hunt for food");
        if (player.CanIncubate) return ("Enter", "Warm the egg");
        return ("", "");
    }

    private void ShowSkuaWarning(EnemyScript.SkuaState state)
    {
        skuaWarning = state == EnemyScript.SkuaState.Diving ? "Skua diving toward the nest!" : "Skua rushing the egg!";
        showSkuaWarningUntil = Time.time + 3f;
    }

    public void ShowResult(bool won, string message)
    {
        EnemyScript.ThreatenedNest -= ShowSkuaWarning;
        hud.gameObject.SetActive(false);

        RectTransform shade = ScreenShade("Round result");
        Vector2 center = new Vector2(0.5f, 0.5f);
        RectTransform card = Panel("Result", shade, center, center, Vector2.zero, 520, 364, Ink);
        Panel("Accent", card, Vector2.up, Vector2.up, Vector2.zero, 520, 4, won ? Ice : Amber);
        Label("Heading", card, 34, 24, 452, 65, 41, won ? "You survived!" : "Round over", Text, FontStyles.Bold);
        Label("Outcome", card, 34, 94, 452, 38, 21, message, Muted);
        Panel("Divider", card, Vector2.up, Vector2.up, new Vector2(34, -147), 452, 1, Track);
        Label("Survival time", card, 34, 161, 190, 52, 18, "Survival time", Muted, FontStyles.Bold);
        float survived = Mathf.Min(logic.ElapsedSeconds, logic.gameDurationSeconds);
        int seconds = won ? Mathf.CeilToInt(survived) : Mathf.FloorToInt(survived);
        TextMeshProUGUI timeSurvived = Label("Time survived", card, 234, 161, 252, 52, 28,
            $"{Clock(seconds)} / {Clock(Mathf.CeilToInt(logic.gameDurationSeconds))}", Text,
            FontStyles.Bold, TextAlignmentOptions.MidlineRight);
        timeSurvived.textWrappingMode = TextWrappingModes.NoWrap;
        roundButton = ActionButton(card, 240, won ? "Play again" : "Try again", logic.PlayAgain);
        QuitButton(card, 292);
    }

    void OnDisable()
    {
        EnemyScript.ThreatenedNest -= ShowSkuaWarning;
    }

    private RectTransform ScreenShade(string name)
    {
        RectTransform shade = Panel(name, root, Vector2.zero, Vector2.zero, Vector2.zero, 0, 0,
            new Color32(4, 12, 21, 174));
        Stretch(shade);
        shade.GetComponent<Image>().raycastTarget = true;
        return shade;
    }

    private void BriefingControl(RectTransform card, float top, string key, string action)
    {
        Label(key, card, 34, top, 122, 34, 17, key, Ice, FontStyles.Bold);
        Label(action, card, 166, top, 320, 34, 18, action, Text);
    }

    private void QuitButton(RectTransform card, float top) =>
        ActionButton(card, top, "Quit", QuitGame, Track, Text);

    private static void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private Button ActionButton(RectTransform card, float top, string title, Action run)
        => ActionButton(card, top, title, run, Ice, Ink);

    private Button ActionButton(RectTransform card, float top, string title, Action run, Color fill, Color ink)
    {
        RectTransform area = Panel(title, card, Vector2.up, Vector2.up, new Vector2(34, -top), 452, 42, fill);
        Image target = area.GetComponent<Image>();
        target.raycastTarget = true;
        Button button = area.gameObject.AddComponent<Button>();
        button.targetGraphic = target;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.colors = new ColorBlock
        {
            normalColor = Color.white,
            highlightedColor = new Color32(221, 246, 255, 255),
            pressedColor = new Color32(155, 201, 218, 255),
            colorMultiplier = 1,
            fadeDuration = 0.1f
        };
        button.onClick.AddListener(() => run());
        Label("Label", area, 0, 0, 452, 42, 19, title, ink, FontStyles.Bold, TextAlignmentOptions.Center);
        return button;
    }

    private TextMeshProUGUI Label(string name, RectTransform parent, float x, float top, float width, float height,
        float size, string value, Color color, FontStyles style = FontStyles.Normal,
        TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
    {
        RectTransform rect = Rect(name, parent);
        Place(rect, Vector2.up, Vector2.up, new Vector2(x, -top), width, height);
        TextMeshProUGUI label = rect.gameObject.AddComponent<TextMeshProUGUI>();
        label.font = font;
        label.fontSize = size;
        label.fontStyle = style;
        label.alignment = alignment;
        label.color = color;
        label.raycastTarget = false;
        label.text = value;
        return label;
    }

    private static Image StyleMeter(Slider slider, RectTransform parent, Vector2 position, float width)
    {
        RectTransform rect = (RectTransform)slider.transform;
        rect.SetParent(parent, false);
        Place(rect, Vector2.up, Vector2.up, position, width, 8f);

        Image track = rect.Find("Background").GetComponent<Image>();
        track.sprite = null;
        track.color = Track;
        track.raycastTarget = false;
        Stretch(track.rectTransform);

        Image fill = slider.fillRect.GetComponent<Image>();
        fill.sprite = null;
        fill.type = Image.Type.Simple;
        fill.raycastTarget = false;
        Stretch((RectTransform)fill.transform.parent);
        slider.fillRect.offsetMin = Vector2.zero;
        slider.fillRect.offsetMax = Vector2.zero;
        return fill;
    }

    private static RectTransform Panel(string name, RectTransform parent, Vector2 anchor, Vector2 pivot,
        Vector2 position, float width, float height, Color color)
    {
        RectTransform rect = Rect(name, parent);
        Place(rect, anchor, pivot, position, width, height);
        Image background = rect.gameObject.AddComponent<Image>();
        background.color = color;
        background.raycastTarget = false;
        return rect;
    }

    private static RectTransform Rect(string name, Transform parent)
    {
        GameObject element = new GameObject(name, typeof(RectTransform));
        element.layer = parent.gameObject.layer;
        RectTransform rect = (RectTransform)element.transform;
        rect.SetParent(parent, false);
        return rect;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot, Vector2 position,
        float width, float height)
    {
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(width, height);
    }

    private static string Clock(int seconds) => $"{seconds / 60:D2}:{seconds % 60:D2}";
}
