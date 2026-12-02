using UnityEngine;

/// <summary>
/// Where the MIRAGE settings are operated in the VR scene:
///  - PC screen (default): the canvas is a Screen Space - Overlay canvas, drawn only in the Unity window on the computer
///    (not in the headset) and operated with the mouse, like the Desktop UI scene. Changes apply to the running pipeline, so the
///    person in the headset sees them immediately and only sees the DR video.
///  - Headset: the canvas is placed in front of the user's head whenever the settings panel opens, operated with a controller ray
///    (trigger clicks and drags, see <see cref="VirtualCursor"/>).
/// F2 (or the buttons below the settings panel, <see cref="ResolutionPanel"/>) switches; the choice is remembered.
/// In both modes B on the right controller or ☰ on the left controller opens/closes the settings, like ESC (closing applies them).
/// </summary>
public class HeadsetUiPlacement : MonoBehaviour
{
    public const string ScreenKey = "MIRAGE.SettingsOnPcScreen";

    [Tooltip("Show the settings on the PC screen (mouse) instead of in the headset (controller ray)")]
    public bool SettingsOnPcScreen = true;
    [Tooltip("Use the choice last made with F2 or the buttons")]
    public bool RememberChoice = true;
    [Tooltip("Key that switches between PC screen and headset")]
    public KeyCode SwitchKey = KeyCode.F2;

    [Tooltip("The open/close handler of the settings (on the UI Canvas). Found automatically if empty.")]
    public UIToggleHandler Toggle;
    [Tooltip("The settings panel; in the headset the canvas is placed when it opens. Taken from the toggle handler if empty.")]
    public GameObject Panel;
    [Tooltip("Headset: distance of the canvas in front of the head in metres")]
    public float Distance = 0.5f;
    [Tooltip("Headset: height of the canvas centre relative to the eyes in metres")]
    public float VerticalOffset = -0.05f;

    public static HeadsetUiPlacement Active { get; private set; }

    private Canvas canvas;
    private RectTransform rect;
    private Vector3 worldScale;
    private Vector2 worldSize;
    private bool hasWorldLayout;
    private bool panelWasOpen;
    private bool menuHeld;
    private bool placedOnce;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState() { Active = null; }

    private void Start()
    {
        Active = this;
        canvas = GetComponent<Canvas>();
        rect = GetComponent<RectTransform>();
        if (canvas != null && canvas.renderMode == RenderMode.WorldSpace && rect != null)
        {
            // The scene's world-space layout, restored when switching back to the headset
            worldScale = rect.localScale;
            worldSize = rect.sizeDelta;
            hasWorldLayout = true;
        }
        if (Toggle == null) Toggle = GetComponentInChildren<UIToggleHandler>(true);
        if (Panel == null && Toggle != null)
        {
            for (int i = 0; i < Toggle.OnToggle.GetPersistentEventCount(); i++)
                if (Toggle.OnToggle.GetPersistentTarget(i) is PipelineUIHandler settings) { Panel = settings.gameObject; break; }
        }
        if (RememberChoice && PlayerPrefs.HasKey(ScreenKey)) SettingsOnPcScreen = PlayerPrefs.GetInt(ScreenKey) == 1;
        ApplyMode();
    }

    public void SetSettingsOnPcScreen(bool onScreen)
    {
        SettingsOnPcScreen = onScreen;
        PlayerPrefs.SetInt(ScreenKey, onScreen ? 1 : 0);
        PlayerPrefs.Save();
        ApplyMode();
    }

    private void ApplyMode()
    {
        if (canvas == null) return;
        bool world = !SettingsOnPcScreen && hasWorldLayout;
        canvas.renderMode = world ? RenderMode.WorldSpace : RenderMode.ScreenSpaceOverlay;
        if (world)
        {
            rect.localScale = worldScale;
            rect.sizeDelta = worldSize;
            placedOnce = false;
            Place();
        }
        foreach (var cursor in GetComponentsInChildren<VirtualCursor>(true)) cursor.WorldSpaceCursor = world;
        Debug.Log("[MIRAGE VIEW] Settings on " + (world ? "the headset (controller ray)" : "the PC screen (mouse)"), this);
    }

    private void Update()
    {
        if (Input.GetKeyDown(SwitchKey)) SetSettingsOnPcScreen(!SettingsOnPcScreen);
        if (!XRControllerInput.IsXRActive) return;

        bool menu = XRControllerInput.MenuButton();
        if (menu && !menuHeld && Toggle != null) Toggle.Toggle();
        menuHeld = menu;

        if (canvas == null || canvas.renderMode != RenderMode.WorldSpace) return;
        bool open = Panel == null || Panel.activeInHierarchy;
        // Place when the settings open, and once at startup after the head pose is tracked
        if ((open && !panelWasOpen) || (!placedOnce && Time.timeSinceLevelLoad > 1f)) Place();
        panelWasOpen = open;
    }

    /// <summary>Moves the canvas in front of the head, upright and facing the user (headset mode only)</summary>
    public void Place()
    {
        if (canvas != null && canvas.renderMode != RenderMode.WorldSpace) return;
        var head = Camera.main != null ? Camera.main.transform : null;
        if (head == null) return;
        Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (forward.sqrMagnitude < 1e-4f) forward = head.up; // looking straight down or up
        forward.Normalize();
        transform.SetPositionAndRotation(head.position + forward * Distance + Vector3.up * VerticalOffset,
                                         Quaternion.LookRotation(forward, Vector3.up));
        placedOnce = true;
    }

    private void OnDestroy()
    {
        if (Active == this) Active = null;
    }
}
