using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mirage.Diagnostics;
using UnityEngine;

/// <summary>
/// Feeds one RGB camera of a Meta Quest 3 / 3S into MIRAGE through the Passthrough Camera API (PCA), for a headset tethered
/// to the PC with Meta Horizon Link. Uses the PassthroughCameraAccess component of the Mixed Reality Utility Kit (MRUK,
/// package com.meta.xr.mrutilitykit, v81+). Docs: https://developers.meta.com/horizon/documentation/unity/unity-pca-overview/
///
/// The MRUK type is resolved by reflection, so the project still compiles (and the other inputs keep working) if the Meta
/// packages are missing or fail to resolve; this component then only reports the problem.
///
/// Setup: see README, section "Meta Quest 3 / 3S passthrough camera (tethered)". Requirements in short: Meta Horizon Link
/// v2.1+ with "Developer Runtime Features" and "Passthrough over Meta Quest Link" enabled (Link app > Settings > Beta),
/// Horizon OS v74+, an OVRManager in the scene with Passthrough Camera Access enabled. Link support for camera access is
/// documented by Meta since late 2026 but was unsupported before; verify it on your setup.
///
/// Alignment: MIRAGE needs several frames per result, so the camera pose of every submitted frame is stored and the pose of the
/// frame that is currently displayed (<see cref="Pipeline.PublishedFrameId"/>) is applied to <see cref="ProjectionAnchor"/>.
/// The projection then stays registered to the world while the head moves, instead of swimming with the latency.
/// </summary>
public class QuestPassthroughCameraInput : MonoBehaviour
{
    public enum Eye { Left, Right }

    private const string AccessTypeName = "Meta.XR.PassthroughCameraAccess";
    private const int PoseHistory = 240;

    [Tooltip("MIRAGE input that receives the camera frames. Found automatically if empty.")]
    public CameraInput Target;

    [Tooltip("Which headset camera to use. Only one is needed for MIRAGE.")]
    public Eye Camera = Eye.Left;

    [Tooltip("Requested image size. Supported (Horizon OS v209+): 320x240 ... 1280x960, 1280x1280, 1728x1728. " +
             "Larger is slower in every model; 1280x960 matches MIRAGE's default load.")]
    public Vector2Int RequestedResolution = new Vector2Int(1280, 960);

    [Tooltip("Camera frame rate cap. MIRAGE processes about 30 fps at best, a higher rate only costs bandwidth over Link.")]
    [Range(1, 60)]
    public int MaxFramerate = 30;

    [Tooltip("Optional: transform moved to the camera pose of the frame MIRAGE currently displays (e.g. the viewer transform " +
             "of a VideoProjectionSurface). Leave empty to not move anything.")]
    public Transform ProjectionAnchor;

    [Tooltip("Optional: projection surface that gets the camera field of view and aspect ratio from the camera intrinsics.")]
    public VideoProjectionSurface ProjectionSurface;

    [Tooltip("Seconds without a camera image before setup hints are logged")]
    public float StartupTimeout = 10f;

    [Tooltip("Centre-crop the camera image (4:3 or 1:1) to the aspect ratio of the segmentation input (e.g. 16:9). Without the crop " +
             "the pipeline stretches the image, so persons appear squashed to the models. The projection gets the field of view of the crop.")]
    public bool CropToPipelineAspect = true;

    /// <summary>Human readable state for UI and logs</summary>
    public string Status { get; private set; } = "Not started";
    public bool IsReceiving { get; private set; }
    /// <summary>Horizontal field of view in degrees from the camera intrinsics, 0 if unknown</summary>
    public float HorizontalFieldOfView { get; private set; }

    private Component access;
    private Type accessType;
    // Keep the native callbacks alive for as long as the runtime may call them
    private static Delegate mrukOpenXrEventHandler, mrukShutdownHandler;
    private MemberInfo isPlayingMember, timestampMember, intrinsicsMember;
    private MethodInfo getTexture, getCameraPose;
    private object lastTimestamp;
    private float startedAt;
    private bool warnedTimeout;
    private Pipeline pipeline;
    private readonly Dictionary<long, Pose> framePoses = new Dictionary<long, Pose>();
    private readonly Queue<long> frameOrder = new Queue<long>();
    private RenderTexture cropped;
    private YOLOSegmentationRunner segmentation;
    /// <summary>Part of the camera image kept by the crop (x, y), 1 = full</summary>
    private Vector2 cropFraction = Vector2.one;

    private void OnEnable()
    {
        if (Target == null) Target = CameraInput.Instance != null ? CameraInput.Instance : FindAnyObjectByType<CameraInput>();
        pipeline = FindAnyObjectByType<Pipeline>();
        if (Target == null) { Fail("No CameraInput in the scene."); return; }

        Type type = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(AccessTypeName, false)).FirstOrDefault(found => found != null);
        if (type == null)
        {
            Fail("PassthroughCameraAccess not found. Install com.meta.xr.mrutilitykit (v81+) and com.meta.xr.sdk.core, see README.");
            return;
        }
        if (FindTypeByName("OVRManager") is Type ovrManager && FindAnyObjectByType(ovrManager) == null)
            Debug.LogWarning("[MIRAGE QUEST_CAMERA] No OVRManager in the scene. Add one (Meta > Tools > Building Blocks > " +
                             "Passthrough Camera Access) and enable Passthrough Camera Access on it, otherwise the camera stays black.", this);

        accessType = type;
        startedAt = Time.realtimeSinceStartup;
        Status = "Waiting for XR session";
    }

    /// <summary>
    /// Creates the PassthroughCameraAccess component. Called from Update once MRUK is connected to the OpenXR session:
    /// MRUK connects only once, very early in Play mode (BeforeSplashScreen). In this project the XR session starts later,
    /// so MRUK finds no session and falls back to a mock camera ("OpenXR is not available" in the log). See EnsureMrukOpenXr.
    /// </summary>
    private void StartCamera()
    {
        Type type = accessType;
        // Configure on an inactive object so the settings are in place before PassthroughCameraAccess.OnEnable runs
        var holder = new GameObject("Passthrough Camera Access (" + Camera + ")");
        holder.SetActive(false);
        holder.transform.SetParent(transform, false);
        access = holder.AddComponent(type);
        // PassthroughCameraAccess rejects some settings (e.g. MaxFramerate) while the component is enabled, even on an inactive object
        ((Behaviour)access).enabled = false;
        if (!TrySet("CameraPosition", Camera.ToString()) | !TrySet("RequestedResolution", RequestedResolution) | !TrySet("MaxFramerate", MaxFramerate))
            Debug.LogWarning("[MIRAGE QUEST_CAMERA] Some PassthroughCameraAccess settings could not be applied (API changed?); defaults are used.", this);

        isPlayingMember = Member(type, "IsPlaying");
        timestampMember = Member(type, "Timestamp");
        intrinsicsMember = Member(type, "Intrinsics");
        getTexture = type.GetMethod("GetTexture", Type.EmptyTypes);
        getCameraPose = type.GetMethod("GetCameraPose", Type.EmptyTypes);
        if (getTexture == null)
        {
            Fail("PassthroughCameraAccess.GetTexture() not found; this MRUK version is not supported.");
            return;
        }

        Target.AutoPollExternalTexture = false; // frames are submitted only when the camera delivered a new one
        holder.SetActive(true);
        ((Behaviour)access).enabled = true;
        startedAt = Time.realtimeSinceStartup;
        warnedTimeout = false;
        lastTimestamp = null;
        IsReceiving = false;
        Status = "Waiting for camera";
        MirageDiagnostics.Record("input.quest_camera.started", "Quest passthrough camera input started.", new { camera = Camera.ToString() });
    }

    private void OnDisable()
    {
        if (access != null) Destroy(access.gameObject);
        access = null;
        accessType = null;
        IsReceiving = false;
        framePoses.Clear();
        frameOrder.Clear();
        if (Target != null && Target.UseExternalTextureInput) Target.StopInput();
        if (cropped != null) { cropped.Release(); Destroy(cropped); cropped = null; }
        Status = "Stopped";
    }

    /// <summary>The camera image, centre-cropped to the aspect ratio of the segmentation input (see <see cref="CropToPipelineAspect"/>)</summary>
    private Texture PrepareFrame(Texture texture)
    {
        cropFraction = Vector2.one;
        if (segmentation == null) segmentation = FindAnyObjectByType<YOLOSegmentationRunner>();
        if (!CropToPipelineAspect || segmentation == null || segmentation.ImageWidth <= 0 || segmentation.ImageHeight <= 0) return texture;
        float target = segmentation.ImageWidth / (float)segmentation.ImageHeight;
        float source = texture.width / (float)texture.height;
        if (Mathf.Abs(source - target) < 1e-3f) return texture;
        cropFraction = source > target ? new Vector2(target / source, 1f) : new Vector2(1f, source / target);
        int width = Mathf.Max(1, Mathf.RoundToInt(texture.width * cropFraction.x));
        int height = Mathf.Max(1, Mathf.RoundToInt(texture.height * cropFraction.y));
        if (cropped == null || cropped.width != width || cropped.height != height)
        {
            if (cropped != null) { cropped.Release(); Destroy(cropped); }
            cropped = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32) { name = "MIRAGE Quest camera (cropped)" };
            cropped.Create();
        }
        Graphics.Blit(texture, cropped, cropFraction, (Vector2.one - cropFraction) * 0.5f);
        return cropped;
    }

    private void Update()
    {
        if (access == null)
        {
            if (accessType == null) return;
            // Wait for the XR session, then connect MRUK to it; start anyway after the timeout so the hints below are logged
            bool ready = EnsureMrukOpenXr(out string problem);
            if (!ready && Time.realtimeSinceStartup - startedAt < StartupTimeout) return;
            if (!ready)
                Debug.LogWarning("[MIRAGE QUEST_CAMERA] MRUK is not connected to the XR session (" + problem + "); " +
                                 "the camera will use MRUK's mock fallback. Is the headset in Link and XR initialized?", this);
            StartCamera();
            if (access == null) return;
        }
        bool playing = isPlayingMember == null || Get<bool>(isPlayingMember);
        var texture = playing ? getTexture.Invoke(access, null) as Texture : null;
        object timestamp = timestampMember != null ? GetValue(timestampMember) : Time.frameCount;

        if (texture == null || texture.width <= 16 || !playing || Equals(timestamp, lastTimestamp))
        {
            if (!IsReceiving && !warnedTimeout && Time.realtimeSinceStartup - startedAt > StartupTimeout)
            {
                warnedTimeout = true;
                Status = "No camera image";
                Debug.LogWarning("[MIRAGE QUEST_CAMERA] No passthrough camera image after " + StartupTimeout + " s. Check: Quest 3/3S on " +
                    "Horizon OS v74+, Meta Horizon Link v2.1+, Link app Settings > Beta: 'Developer Runtime Features' and 'Passthrough over " +
                    "Meta Quest Link' on (restart Unity after changing), OVRManager with Passthrough Camera Access enabled, " +
                    "Meta Quest Link set as the active OpenXR runtime.", this);
                MirageDiagnostics.Record("input.quest_camera.no_image", "No passthrough camera image.", null, "error");
            }
            UpdateAnchor();
            return;
        }

        lastTimestamp = timestamp;
        var frame = PrepareFrame(texture);
        if (!IsReceiving)
        {
            IsReceiving = true;
            Status = "Receiving " + texture.width + "x" + texture.height + (frame != texture ? " (cropped to " + frame.width + "x" + frame.height + ")" : "");
            Target.StartExternalTexture(frame);
            ConfigureProjection(frame);
        }
        Target.SubmitExternalFrame(frame);
        RememberPose(Target.FrameId);
        UpdateAnchor();
    }

    private void RememberPose(long frameId)
    {
        if (getCameraPose == null || !(getCameraPose.Invoke(access, null) is Pose pose)) return;
        framePoses[frameId] = pose;
        frameOrder.Enqueue(frameId);
        while (frameOrder.Count > PoseHistory) framePoses.Remove(frameOrder.Dequeue());
    }

    /// <summary>Moves the anchor to where the camera was when the displayed frame was captured</summary>
    private void UpdateAnchor()
    {
        if (ProjectionAnchor == null || pipeline == null) return;
        if (!framePoses.TryGetValue(pipeline.PublishedFrameId, out Pose pose)) return;
        ProjectionAnchor.SetPositionAndRotation(pose.position, pose.rotation);
        if (ProjectionSurface != null) ProjectionSurface.UpdateProjectionTransform();
    }

    private void ConfigureProjection(Texture texture)
    {
        HorizontalFieldOfView = 0;
        object intrinsics = intrinsicsMember != null ? GetValue(intrinsicsMember) : null;
        if (intrinsics != null)
        {
            // Assumes the image covers the full sensor width (true for the listed resolutions per Meta's samples; verify for crops)
            var focal = GetValue(intrinsics, "FocalLength");
            var sensor = GetValue(intrinsics, "SensorResolution");
            if (focal is Vector2 f && sensor is Vector2Int s && f.x > 0)
                // A centre crop keeps the optical axis; it narrows the field of view by the kept fraction of the image width
                HorizontalFieldOfView = 2f * Mathf.Atan(cropFraction.x * s.x * 0.5f / f.x) * Mathf.Rad2Deg;
        }
        if (ProjectionSurface != null && HorizontalFieldOfView > 0)
            ProjectionSurface.Configure(HorizontalFieldOfView, texture.width / (float)texture.height);
    }

    private void Fail(string message)
    {
        Status = message;
        Debug.LogError("[MIRAGE QUEST_CAMERA] " + message, this);
        MirageDiagnostics.Record("input.quest_camera.failed", message, null, "error");
        enabled = false;
    }

    /// <summary>
    /// Does what MRUK.InitializeSharedLibrary (MRUK.Shared.cs) does when OpenXR is available at startup, once the session exists:
    /// MRUKNativeFuncs.InitOpenXr with OVRPlugin's instance/session/app space, plus MRUK's OpenXR event and shutdown handlers.
    /// All members are internal/private in MRUK v209, hence reflection; returns false (and keeps waiting) until OVRPlugin runs.
    /// Remove once MRUK initializes after the XR session itself.
    /// </summary>
    private static bool EnsureMrukOpenXr(out string problem)
    {
        problem = null;
        const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        Type mruk = FindTypeByName("Meta.XR.MRUtilityKit.MRUK"), native = FindTypeByName("Meta.XR.MRUtilityKit.MRUKNativeFuncs"),
             ovr = FindTypeByName("OVRPlugin");
        var initialisedField = mruk?.GetField("_openXrInitialised", any);
        var appSpaceField = mruk?.GetField("_currentAppSpace", any);
        var initOpenXr = native?.GetField("InitOpenXr", any)?.GetValue(null) as Delegate;
        if (initialisedField == null || ovr == null || initOpenXr == null) { problem = "MRUK/OVRPlugin API not found"; return false; }
        if ((bool)initialisedField.GetValue(null)) return true;
        if (!(ovr.GetProperty("initialized", any)?.GetValue(null) is bool running && running)) { problem = "OVRPlugin not initialized"; return false; }

        ulong instance = (ulong)ovr.GetMethod("GetNativeOpenXRInstance", any).Invoke(null, null);
        ulong session = (ulong)ovr.GetMethod("GetNativeOpenXRSession", any).Invoke(null, null);
        var procAddr = (IntPtr)ovr.GetMethod("GetOpenXRInstanceProcAddrFunc", any).Invoke(null, null);
        ulong appSpace = (ulong)ovr.GetMethod("GetAppSpace", any).Invoke(null, null);
        if (instance == 0 || session == 0 || procAddr == IntPtr.Zero) { problem = "no OpenXR session yet"; return false; }

        object result = initOpenXr.DynamicInvoke(instance, session, procAddr, appSpace, null, 0u);
        if (result == null || result.ToString() != "Success") { problem = "InitOpenXr returned " + result; return false; }
        initialisedField.SetValue(null, true);
        appSpaceField?.SetValue(null, appSpace);

        RegisterMrukHandler(ovr, mruk, "OpenXREventDelegateType", "OnOpenXrEvent", "RegisterOpenXREventHandler", ref mrukOpenXrEventHandler);
        RegisterMrukHandler(ovr, mruk, "ShutdownEventDelegateType", "OnShutdownEvent", "RegisterShutdownEventHandler", ref mrukShutdownHandler);
        Debug.Log("[MIRAGE QUEST_CAMERA] Connected MRUK to the OpenXR session after XR startup.");
        return true;
    }

    private static void RegisterMrukHandler(Type ovr, Type mruk, string delegateTypeName, string methodName, string registerName, ref Delegate keepAlive)
    {
        const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        var delegateType = ovr.GetNestedType(delegateTypeName, any);
        var method = mruk.GetMethod(methodName, any);
        var register = ovr.GetMethod(registerName, any);
        if (delegateType == null || method == null || register == null)
        {
            Debug.LogWarning("[MIRAGE QUEST_CAMERA] Could not register MRUK " + methodName + " (API changed?).");
            return;
        }
        keepAlive = Delegate.CreateDelegate(delegateType, method);
        register.Invoke(null, new object[] { keepAlive });
    }

    // ---- reflection helpers (MRUK is an optional dependency) ----
    private static Type FindTypeByName(string fullName) => AppDomain.CurrentDomain.GetAssemblies()
        .Select(assembly => assembly.GetType(fullName, false)).FirstOrDefault(found => found != null);

    private static MemberInfo Member(Type type, string name) =>
        (MemberInfo)type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance) ?? type.GetField(name, BindingFlags.Public | BindingFlags.Instance);

    private object GetValue(MemberInfo member) => member is PropertyInfo p ? p.GetValue(access) : ((FieldInfo)member).GetValue(access);

    private T Get<T>(MemberInfo member) => GetValue(member) is T value ? value : default;

    private static object GetValue(object target, string name)
    {
        var type = target.GetType();
        var member = Member(type, name);
        return member is PropertyInfo p ? p.GetValue(target) : member is FieldInfo f ? f.GetValue(target) : null;
    }

    private bool TrySet(string name, object value)
    {
        var member = Member(access.GetType(), name);
        Type memberType = member is PropertyInfo p && p.CanWrite ? p.PropertyType : member is FieldInfo f ? f.FieldType : null;
        if (memberType == null) return false;
        try
        {
            object converted = memberType.IsEnum ? Enum.Parse(memberType, value.ToString())
                : memberType.IsInstanceOfType(value) ? value : Convert.ChangeType(value, memberType);
            if (member is PropertyInfo property) property.SetValue(access, converted);
            else ((FieldInfo)member).SetValue(access, converted);
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException || exception is InvalidCastException || exception is FormatException)
        {
            return false;
        }
    }
}
