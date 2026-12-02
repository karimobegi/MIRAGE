using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Headset options below the settings panel (built in code):
///  - Resolution: Low / Medium / High / Ultra (<see cref="MirageResolution"/>) with the measured frame rate and latency.
///    Choosing a profile applies the current DR settings (they are kept) and reloads the scene with the new sizes.
///  - Around: what surrounds the DR video, passthrough or black (<see cref="HeadsetView"/>), switched immediately.
///  - A live thumbnail of the raw headset camera image and the camera status, to see whether the camera delivers images
///    (e.g. after switching to passthrough over Link).
/// </summary>
public class ResolutionPanel : MonoBehaviour
{
    private const float Width = 300f, Height = 69f, Thumbnail = 44f;
    private static readonly Color ActiveColor = new Color(1f, 0.6f, 0.1f, 1f);
    private static readonly Color IdleColor = new Color(0.2f, 0.2f, 0.24f, 1f);

    private TMP_Text status, cameraStatus;
    private RawImage cameraImage;
    private readonly Image[] resolutionButtons = new Image[4];
    private Image passthroughButton, blackButton, screenButton, headsetButton;
    private Pipeline pipeline;
    private QuestPassthroughCameraInput quest;
    private long lastFrames;
    private float lastTime;
    private float fps;

    private void Start()
    {
        pipeline = FindAnyObjectByType<Pipeline>();
        quest = FindAnyObjectByType<QuestPassthroughCameraInput>();

        var root = Rect("Headset options", transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(Width, Height));
        root.pivot = new Vector2(0.5f, 1f); // hangs below the settings panel
        root.anchoredPosition = new Vector2(0f, -4f);
        root.gameObject.AddComponent<Image>().color = new Color(0.1f, 0.1f, 0.12f, 0.92f);

        float left = 4f, right = Thumbnail + 8f;
        status = Text("Status", root, new Vector2(left, -2f), new Vector2(-right, 14f));
        var resolutionRow = Row("Resolution", root, -17f, left, right);
        for (int i = 0; i < resolutionButtons.Length; i++)
        {
            var profile = (MirageResolutionProfile)i;
            resolutionButtons[i] = BoneDrPanel.TextButton(resolutionRow, profile.ToString(), () => ChooseResolution(profile));
        }
        var viewRow = Row("Around", root, -34f, left, right);
        var label = Text("Label", viewRow, Vector2.zero, Vector2.zero);
        label.text = "Around:";
        passthroughButton = BoneDrPanel.TextButton(viewRow, "Passthrough", () => ChooseView(true));
        blackButton = BoneDrPanel.TextButton(viewRow, "Black", () => ChooseView(false));
        var settingsRow = Row("Settings on", root, -51f, left, right);
        var settingsLabel = Text("Label", settingsRow, Vector2.zero, Vector2.zero);
        settingsLabel.text = "Settings (F2):";
        screenButton = BoneDrPanel.TextButton(settingsRow, "PC screen", () => ChooseSettingsOnScreen(true));
        headsetButton = BoneDrPanel.TextButton(settingsRow, "Headset", () => ChooseSettingsOnScreen(false));

        // Raw headset camera image (before MIRAGE), with its status underneath
        var thumbnail = Rect("Camera", root, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(Thumbnail, Thumbnail * 0.75f));
        thumbnail.pivot = new Vector2(1f, 1f);
        thumbnail.anchoredPosition = new Vector2(-3f, -3f);
        cameraImage = thumbnail.gameObject.AddComponent<RawImage>();
        cameraImage.raycastTarget = false;
        cameraStatus = Text("Camera status", root, Vector2.zero, Vector2.zero);
        var statusRect = cameraStatus.rectTransform;
        statusRect.anchorMin = statusRect.anchorMax = new Vector2(1f, 0f);
        statusRect.pivot = new Vector2(1f, 0f);
        statusRect.sizeDelta = new Vector2(Thumbnail + 30f, 14f);
        statusRect.anchoredPosition = new Vector2(-3f, 1f);
        cameraStatus.fontSize = 6f;
        cameraStatus.alignment = TextAlignmentOptions.BottomRight;

        lastTime = Time.realtimeSinceStartup;
    }

    private static RectTransform Rect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 size)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.sizeDelta = size;
        return rect;
    }

    private static RectTransform Row(string name, RectTransform parent, float top, float left, float right)
    {
        var rect = Rect(name, parent, new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.offsetMin = new Vector2(left, top - 15f);
        rect.offsetMax = new Vector2(-right, top);
        var layout = rect.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 3f;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = true;
        return rect;
    }

    private static TMP_Text Text(string name, Transform parent, Vector2 topLeft, Vector2 rightAndHeight)
    {
        var text = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        var rect = text.rectTransform;
        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.offsetMin = new Vector2(topLeft.x, topLeft.y - rightAndHeight.y);
        rect.offsetMax = new Vector2(rightAndHeight.x, topLeft.y);
        text.fontSize = 8f;
        text.alignment = TextAlignmentOptions.Left;
        text.raycastTarget = false;
        return text;
    }

    private void ChooseResolution(MirageResolutionProfile profile)
    {
        var active = MirageResolution.Active;
        if (active == null) { status.text = "No MirageResolution in this scene"; return; }
        if (profile == active.Profile) return;
        // Keep the DR settings: apply (and remember) them before the scene reloads
        if (PipelineUIHandler.Instance != null && !PipelineUIHandler.Instance.ApplyChanges())
        {
            status.text = "Settings could not be applied: " + PipelineUIHandler.Instance.LastPresetError;
            return;
        }
        status.text = "Switching to " + profile + "...";
        MirageResolution.Request(profile);
    }

    private void ChooseView(bool passthrough)
    {
        if (HeadsetView.Active != null) HeadsetView.Active.SetPassthroughAround(passthrough);
    }

    private void ChooseSettingsOnScreen(bool onScreen)
    {
        if (HeadsetUiPlacement.Active != null) HeadsetUiPlacement.Active.SetSettingsOnPcScreen(onScreen);
    }

    private void Update()
    {
        if (status == null) return;
        float now = Time.realtimeSinceStartup;
        if (now - lastTime >= 1f)
        {
            long frames = pipeline != null ? pipeline.PublishedFrameCount : 0;
            fps = (frames - lastFrames) / (now - lastTime);
            lastFrames = frames;
            lastTime = now;
        }
        var active = MirageResolution.Active;
        for (int i = 0; i < resolutionButtons.Length; i++)
            if (resolutionButtons[i] != null) resolutionButtons[i].color = active != null && (int)active.Profile == i ? ActiveColor : IdleColor;
        string latency = pipeline != null ? $"{pipeline.LastFrameLatencyMilliseconds:0} ms" : "-";
        status.text = active != null
            ? $"Resolution {active.Profile}: {MirageResolution.Describe(active.Current)} | {fps:0.0} fps, {latency}"
            : $"{fps:0.0} fps, {latency}";

        var view = HeadsetView.Active;
        bool passthrough = view != null && view.PassthroughAround && view.HasPassthroughLayer;
        passthroughButton.color = passthrough ? ActiveColor : IdleColor;
        blackButton.color = passthrough ? IdleColor : ActiveColor;
        bool onScreen = HeadsetUiPlacement.Active == null || HeadsetUiPlacement.Active.SettingsOnPcScreen;
        screenButton.color = onScreen ? ActiveColor : IdleColor;
        headsetButton.color = onScreen ? IdleColor : ActiveColor;

        var input = CameraInput.Instance;
        cameraImage.texture = input != null ? input.CurrentFrame : null;
        cameraImage.color = cameraImage.texture != null ? Color.white : new Color(0f, 0f, 0f, 1f);
        cameraStatus.text = quest != null ? "Camera: " + quest.Status : "Camera";
    }
}
