using System;
using System.Linq;
using UnityEngine;

/// <summary>
/// What surrounds the DR video in the headset (VR scene): black (default) or the headset's own passthrough.
///  - Black: the eye buffer is opaque black around the projection. Works over Meta Horizon Link together with the
///    Passthrough Camera API.
///  - Passthrough: Meta's passthrough is composited behind the app (OVRPassthroughLayer underlay, camera background alpha 0).
///    Over Link the Passthrough Camera API may deliver no (black) images while passthrough is shown; the camera thumbnail in the
///    settings (<see cref="ResolutionPanel"/>) shows whether the camera still delivers images.
/// Switchable at runtime; the choice is remembered. The Meta SDK type is resolved by name, so the project compiles without it.
/// </summary>
public class HeadsetView : MonoBehaviour
{
    public const string PassthroughKey = "MIRAGE.PassthroughAround";

    [Tooltip("Show the headset's passthrough around the DR video instead of black (needs an OVRPassthroughLayer in the scene)")]
    public bool PassthroughAround;

    [Tooltip("Use the choice last made in the headset UI")]
    public bool RememberChoice = true;

    public static HeadsetView Active { get; private set; }
    public bool HasPassthroughLayer => layer != null;

    private Behaviour layer;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState() { Active = null; }

    private void Start()
    {
        Active = this;
        if (RememberChoice && PlayerPrefs.HasKey(PassthroughKey)) PassthroughAround = PlayerPrefs.GetInt(PassthroughKey) == 1;
        var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("OVRPassthroughLayer", false)).FirstOrDefault(t => t != null);
        if (type != null) layer = FindAnyObjectByType(type, FindObjectsInactive.Include) as Behaviour;
        Apply();
    }

    public void SetPassthroughAround(bool on)
    {
        PassthroughAround = on;
        PlayerPrefs.SetInt(PassthroughKey, on ? 1 : 0);
        PlayerPrefs.Save();
        Apply();
    }

    private void Apply()
    {
        bool on = PassthroughAround && layer != null;
        if (layer != null) layer.enabled = on;
        var camera = Camera.main;
        if (camera != null)
        {
            // Passthrough shows where the eye buffer is transparent (underlay)
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0f, 0f, 0f, on ? 0f : 1f);
        }
        Debug.Log("[MIRAGE VIEW] Around the DR video: " + (on ? "passthrough" : "black") +
                  (PassthroughAround && layer == null ? " (no OVRPassthroughLayer in the scene)" : ""), this);
    }

    private void OnDestroy()
    {
        if (Active == this) Active = null;
    }
}
