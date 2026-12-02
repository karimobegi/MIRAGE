# MIRAGE: Enabling Real-Time Automotive Mediated Reality

[![Paper](https://img.shields.io/badge/Paper-ACM%20CHI%2026-blue)](https://doi.org/10.1145/3772318.3791195)
[![arXiv](https://img.shields.io/badge/Paper-arXiv-b31b1b)](https://arxiv.org/pdf/2601.19385)
[![Video](https://img.shields.io/badge/Video-YouTube-red)](https://youtu.be/MMBduUx9ZG4)

![An illustration comparing reality (left) with an Automotive Mediated Reality (right)](./images/teaser_mirage.png)

Traffic is inherently dangerous, with around 1.19 million fatalities annually. Automotive Mediated Reality (AMR) can enhance driving safety by overlaying critical information (e.g., outlines, icons, text) on key objects to improve awareness, altering objects' appearance to simplify traffic situations, and diminishing their appearance to minimize distractions. However, real-world AMR evaluation remains limited due to technical challenges. To fill this sim-to-real gap, we present `MIRAGE`, an open-source tool that enables real-time AMR in real vehicles. `MIRAGE` implements 15 effects across the AMR spectrum of augmented, diminished, and modified reality using state-of-the-art computational models for object detection and segmentation, depth estimation, and inpainting. In an on-road expert user study (N=9) of `MIRAGE`, participants enjoyed the AMR experience while pointing out technical limitations and identifying use cases for AMR. We discuss these results in relation to prior work and outline implications for AMR ethics and interaction design.

## This fork

This repository ([rianstephens/MIRAGE](https://github.com/rianstephens/MIRAGE)) extends MIRAGE with fine-grained **diminished reality (DR) of people** and **live use in a Meta Quest 3 / 3S** headset:

| Feature | What it does | Model (optional) | Details |
|---|---|---|---|
| **Body region DR** | Opacity, blur and outline per body region (head, arms, legs, glasses, shirt, shoes, shorts; regions of Rixen et al., CHI '21), set with a 2D opacity/blur graph and an outline slider | SCHP (LIP) or SegFormer-B0 (ATR) | [Models/SCHP/README.md](Models/SCHP/README.md) |
| **Bone-gradient DR** | Opacity, blur and outline per bone of the skeleton (head, chest, belly, upper arms, forearms, thighs, shins) that blend smoothly into each other over the body, e.g. no DR at the head, full DR at the belly, none at the legs | YOLO26n-pose | [Models/Pose/README.md](Models/Pose/README.md) |
| **Combined DR** | Body regions and bone gradients work at the same time; per pixel and effect the stronger DR wins. Blur and opacity on the same region now combine (before, the blur hid the opacity). | – | [Effects](#available-effects) |
| **Live Quest 3 / 3S** | The headset's front camera is the input (Passthrough Camera API over Meta Horizon Link); the DR video is shown in the headset, registered to the world; the DR settings are changed on the PC screen (or in the headset with a controller) | – | [Meta Quest 3 / 3S over Link](#meta-quest-3--3s-over-link-vr-scene) |
| **Resolution profiles** | Low / Medium / High / Ultra for camera, displayed image and DR masks, switchable while running, with a live frame-rate readout | – | [Resolution profiles](#resolution-profiles) |

Without the optional models MIRAGE works as before; the related UI is hidden.

## Authors
[Pascal Jansen](https://scholar.google.de/citations?user=cR1_0-EAAAAJ&hl=en)* <sup>a b</sup>,
[Julian Britten](https://scholar.google.de/citations?user=yQ40eSIAAAAJ&hl=en&oi=ao)* <sup>a</sup>,
[Mark Colley](https://scholar.google.de/citations?user=Kt5I7wYAAAAJ&hl=en&oi=ao)* <sup>b</sup>,
Markus Sasalovici <sup>a c</sup>,
Enrico Rukzio <sup>a</sup>

**Authors contributed equally to this work*<br>
*a: Institute of Media Informatics, Ulm University*<br>
*b: UCL Interaction Centre*<br>
*c: Mercedes-Benz Tech Innovation GmbH*

## Start here

- **Using a prepared MIRAGE copy:** follow the [operator tutorial](Docs/OPERATOR_GUIDE.md). Open **Help & setup (F1)** to choose a recording or camera, load a starter preset, save your setup, or export support logs.
- **Preparing MIRAGE for your team:** follow [Getting started](Docs/GETTING_STARTED.md), then the [release checklist](Docs/RELEASE_CHECKLIST.md). The Unity menus under **MIRAGE > Prepare desktop**, **MIRAGE > Prepare VR** and **MIRAGE > Build** apply consistent defaults.
- **Diagnosing a problem:** see [Logging and support](Docs/LOGGING.md). Session diagnostics and presets live in the user's application-data folder; support exports contain metadata and logs, not recordings.

The repository contains no model weights, videos or prebuilt installer. You need the Unity Editor and the ONNX models below.

## Requirements

- Windows PC with an NVIDIA GPU (benchmarks below: RTX 3080 to RTX 5080)
- [Unity](https://unity.com/download) `6000.2.2f1` or a newer Unity 6 stream (6.6 / 6.7 are supported)
- Python 3 with `pip` for exporting the models to ONNX
- For the headset: Meta Quest 3 or 3S, a Link cable, the Meta Horizon Link PC app (see [Meta Quest 3 / 3S over Link](#meta-quest-3--3s-over-link-vr-scene))

## Models

MIRAGE runs ONNX models with Unity Inference Engine (`com.unity.ai.inference` 2.6.1). **ONNX files are not part of the repository** (`*.onnx` and their `.meta` files are git-ignored): export or download them, copy them into the Unity project (anywhere below `Assets`, e.g. next to the runner in `Assets/Resources/Models/...`), then assign each one to the **Model Asset** field of its object below the `Models` object in every scene you use.

| Model | Used for | Needed | Object in the scene | How to get it |
|---|---|---|---|---|
| YOLO26s-seg (Ultralytics) | Object detection and instance segmentation (every effect) | **Required** | `YOLO` | [below](#object-detection-and-segmentation-yolo) |
| Depth Anything 3 Small (`DA3-SMALL-504`) | Relative depth: distance ranges of effects, distance labels | Optional (effects apply by class without it); see [Known issues](#known-issues) | `DepthAnything` | [below](#depth-estimation-depth-anything-3) |
| MI-GAN | Inpainting: *Remove*, *Opacity*, *Outline only*, *Scale down*, region and bone opacity | Required for removal / opacity | `MI-GAN` | [below](#inpainting-mi-gan) |
| SCHP (LIP), or SegFormer-B0 (ATR) | Body region DR | Optional | `PartParsing` | [Models/SCHP/README.md](Models/SCHP/README.md) |
| YOLO26n-pose (Ultralytics, COCO-17 keypoints) | Bone-gradient DR | Optional | `PoseEstimation` | [below](#pose-yolo26-pose) |
| Moebius | Inpainting quality comparison (local Python server, not ONNX) | Optional | – | [Models/Moebius/README.md](Models/Moebius/README.md) |

Check each model's licence before use; the Ultralytics YOLO models are AGPL-3.0 (stated in their ONNX metadata).

### Object detection and segmentation (YOLO)
`YOLOSegmentationRunner` (`OutputFormat = Auto`) supports Ultralytics YOLO26 / YOLO27 segmentation exports, both NMS-free end-to-end (`end2end=True`, output `(1, 300, 38)`) and dense (`end2end=False`, output `(1, 116, 8400)`):

```python
from ultralytics import YOLO
YOLO("yolo26s-seg.pt").export(format="onnx")   # or export(format="onnx", end2end=False)
```

For an `800×800` model (e.g. `yolo27l-seg`) set `Input Width` and `Input Height` on the `YOLO` object to `800`. See the [Ultralytics documentation](https://docs.ultralytics.com/tasks/segment/).

Multi-object tracking uses [ByteTrack](https://github.com/penspanic/ByteTrack-CSharp) (included in `Assets/ByteTrack-CSharp/`); enable `Allow 'unsafe' Code` in `Edit > Project Settings > Player > Other Settings`.

### Depth estimation (Depth Anything 3)
[Depth Anything 3](https://github.com/ByteDance-Seed/Depth-Anything-3) Small, exported with [Depth-Anything-3-Onnx](https://github.com/devin-lai/Depth-Anything-3-Onnx):

```bash
pip install -r requirements.txt addict safetensors
python export_onnx.py --model depth-anything/DA3-SMALL --process-res 504 --output DA3-SMALL-504.onnx
```

DA3-Small gives **relative depth**, not metres; distance labels show `(relative)`. With depth disabled (or not loaded), effects apply by class alone.

### Inpainting (MI-GAN)
[MI-GAN](https://github.com/Picsart-AI-Research/MI-GAN): clone the repository, replace `scripts/create_onnx_pipeline.py` with [Models/MI-GAN/create_onnx_pipeline.py](Models/MI-GAN/create_onnx_pipeline.py), and follow the developers' ONNX export instructions.

The MI-GAN runner inpaints contextual crops around the selected objects (overlapping crops are merged), keeps the model's aspect ratio and composites a full-frame overlay. `Dilation Pixels` and `Feather Pixels` control the mask edges. `EnableTemporalStabilization` (default on) applies a motion-compensated temporal filter against frame-to-frame GAN shimmer; `EnableTemporalReuse` (experimental) reuses a cached fill when the background is static.

The optional `MoebiusRunner` uses the official Moebius diffusion model through a local Python process for quality comparisons (not real time); **MIRAGE > Inpainting** switches a Pipeline between MI-GAN and Moebius.

### Body parts (SCHP / SegFormer)
SCHP (most accurate, 267 MB) or SegFormer-B0 (several times faster, coarser). Both map onto the same body parts, so presets work with either. Export, checks (`Models/SCHP/check_schp_onnx.py`) and settings: [Models/SCHP/README.md](Models/SCHP/README.md).

### Pose (YOLO26-pose)
```python
from ultralytics import YOLO
YOLO("yolo26n-pose.pt").export(format="onnx")   # NMS-free end2end output (1, 300, 57)
```

End-to-end and dense pose exports with the 17 COCO keypoints are detected automatically; `n` (12 MB) is enough for the skeleton. Copy the file to `Assets/Resources/Models/Pose/yolo26n-pose.onnx` and assign it to `PoseEstimation`. Check a file (and see the poses it finds in an image):

```bash
python Models/Pose/check_pose_onnx.py path/to/yolo26n-pose.onnx path/to/image.jpg
```

## Scenes

| Scene (`Assets/Resources/Scenes/Pipeline/`) | Use |
|---|---|
| `Desktop UI` | Settings UI on the monitor, input from a webcam, a video or an external texture. Recommended first. |
| `Desktop` | Effects are set by hand in the Inspector. |
| `VR` | Prepared for the **Meta Quest 3 / 3S over Link** (live headset camera, DR in the headset). **MIRAGE > Prepare VR > In-vehicle windshield** switches it back to the in-vehicle study setup. |

### Preparing a scene
1. Open the scene.
2. Select the `CameraInput` object:
   - webcam: **Refresh Camera List**, select the webcam, untick **Use Debug Video Input**;
   - video: add the video to the `VideoPlayer` child (runtime video controls are included);
   - external texture or Unity camera: `UseExternalTextureInput`, with `ExternalSourceTexture`, `ExternalSourceCamera` or `SubmitExternalFrame(...)` (CAVE virtual cameras, stereo rigs, Spout/NDI feeds).
3. Below `Models`, assign the ONNX files to the **Model Asset** fields (see [Models](#models)). In `Desktop UI` and `VR` the `PartParsing` and `PoseEstimation` objects are already in the scene; in other scenes drag `Assets/Resources/Models/SCHP/PartParsing.prefab` and `Assets/Resources/Models/Pose/PoseEstimation.prefab` below `Models`.
4. Press Play and set the effects in the UI. **ESC** opens and closes the settings; closing applies and remembers them. Presets store everything, including body regions and bones.

For dual-viewpoint / multi-occupant CAVE setups configure `SecondaryViewpoints` on `Pipeline` (one shared perception pass, per-viewpoint effects), or one `Pipeline` per feed with explicit `sourceInput` and `postProcessorsRoot` (`RegisterAsGlobalInstance = false` on secondary inputs).

The pipeline processes one immutable camera snapshot per iteration. With `Run As Sequence` off, segmentation, depth and pose run concurrently on that snapshot; body parts, object depth, the bone field and inpainting follow. The previous complete frame stays visible during processing, and newer camera frames replace older unprocessed ones.

## DR of people

### Body regions
In the class column, switch to the second page (**Body Parts >**) and tick a region. Its card shows a 2D graph (x = opacity DR, y = blur DR, each 0 to 1; click or drag) and an outline slider (0 to 50 px). Regions the assigned model cannot predict are hidden. Details: [Models/SCHP/README.md](Models/SCHP/README.md).

### Bone gradients
On the same page tick **Bones (gradient)**. The card shows a front-view skeleton (the person's left is on the right):

1. Click bones to select them (clicks add to the selection; **All** / **None**). Selected bones are outlined, bones with DR turn orange.
2. Set the DR of the selected bones with the opacity/blur graph and the outline slider. **Reset** removes their DR.
3. **Fade** sets how much of each bone is used for the gradient into its neighbours: 100% = the DR changes continuously from bone centre to bone centre.

Bones without DR count as 0, so setting only **Belly** to opacity 1 gives: head 0, chest centre 0, chest/belly joint 0.5, belly centre 1, pelvis 0.33, thighs 0. Each joint takes the mean DR of the bones meeting there, and along each bone the DR ramps from the joint value to the bone's own value at its centre, without hard edges (largest step between neighbouring pixels in the checks: 0.054). Poses are tracked and smoothed over frames (One Euro filter) and assigned to the segmented persons; persons without a pose get no bone DR. Model, settings and limitations: [Models/Pose/README.md](Models/Pose/README.md).

## Meta Quest 3 / 3S over Link (VR scene)

MIRAGE runs on the PC. The headset is connected with a Link cable; its left front colour camera is the input (Meta [Passthrough Camera API](https://developers.meta.com/horizon/documentation/unity/unity-pca-overview/), `PassthroughCameraAccess` from MRUK), and the DR video is shown in the headset.

### One-time setup
1. **Headset:** Horizon OS v74 or newer.
2. **PC:** install the Meta Horizon Link app (v2.1+). Its runtime version (**Settings > About**) must not be older than the Meta SDK in the project (`com.meta.xr.sdk.core` / `com.meta.xr.mrutilitykit` **207.0.1**); with a newer SDK than runtime, OpenXR fails with `Display_Initialize: unknown error`.
3. In the Link app: **Settings > General**: set Meta Quest Link as the **active OpenXR runtime**. **Settings > Beta**: turn on **Developer Runtime Features** and **Passthrough over Meta Quest Link**. If these toggles are missing, check that the headset is in Developer Mode. Restart Unity afterwards.
4. In Unity: let the Package Manager resolve the Meta packages, then run **Meta > Tools > Project Setup Tool** for Windows and apply the fixes (OpenXR with the Meta XR feature; the Oculus Touch and Meta Quest Touch Plus controller profiles are already enabled).
5. Copy the ONNX files into the project and assign them in `VR.unity` (see [Models](#models)).

`VR.unity` is already prepared. **MIRAGE > Prepare VR > Quest headset** re-applies the setup at any time: headset camera as the only input (test video and webcam off), pose model below `Models`, the DR video visible everywhere with soft edges, black around it, resolution profiles, and the settings on the PC screen.

### Each session
1. Connect the cable, put the headset on and start Link.
2. Open `VR.unity` and press **Play**. The DR video appears in front of you, registered to the world: the camera pose of each displayed frame is used, so the video stays in place while you move your head despite MIRAGE's latency.
3. Change the DR on the **PC screen** (Unity Game view, mouse): **ESC** opens the settings, **ESC** again applies them. The headset shows only the DR video and updates immediately. Maximise the Game view or drag its tab out for a bigger window.

### Controls
| Input | Action |
|---|---|
| ESC (keyboard) | Open / close the settings (closing applies them) |
| F2 | Move the settings between the PC screen and the headset |
| B (right controller) or ☰ (left controller) | Open / close the settings |
| Trigger (settings in the headset) | Point at the panel with a controller, click and drag |
| Mouse, arrow keys, Enter/Space; Xbox controller (left stick, A, B) | Operate the settings |

### Headset options
Below the settings panel:
- frame rate and latency of the pipeline;
- a live thumbnail of the raw camera image with the camera status (`Receiving W×H`);
- **Around: Passthrough / Black** — what surrounds the DR video. **Black** always works. **Passthrough** shows the headset's own passthrough around it (`OVRPassthroughLayer` underlay). Over Link the Passthrough Camera API may stop delivering images while passthrough is shown (the DR video then turns black); the thumbnail shows whether the camera still delivers images;
- **Settings: PC screen / Headset** (same as F2);
- **Resolution** (below).

### Resolution profiles
Choosing a profile applies the DR settings and restarts the scene with the new sizes; the choice is remembered. The default and *Custom* sizes are on the `MirageResolution` component of `Pipeline`.

| Profile | Camera | Displayed image | DR masks (edge sharpness) | Intended for |
|---|---|---|---|---|
| Low | 640×480 | 640×480 | 320×240 | laptops, older GPUs |
| Medium (default) | 1280×960 | 1280×960 | 640×480 | – |
| High | 1280×960 | 1280×960 | 960×720 | sharper DR edges |
| Ultra | 1728×1728 requested | 1728×1728 | 1152×1152 | fast GPUs (e.g. RTX 4090 / 5090) |

The pipeline uses the camera's aspect ratio, so the whole camera view is used. The model inputs (YOLO 640, MI-GAN 512, SCHP 473, pose 640) are fixed by the ONNX exports and do not change. Meta's documentation lists **1280×1280** as the largest Passthrough Camera API image; an unavailable size falls back to the next lower one, so Ultra may receive 1280×1280 and upscale it (the camera status shows the received size). Choose the profile by the frame rate shown. Link compression also limits sharpness; the Link app's render resolution (**Settings > Graphics**) can be raised if the GPU allows.

### Field of view and limits
- **The DR video covers one front camera's view, not your whole view.** The Passthrough Camera API gives apps the left or right front colour camera only (Quest 3S: two 4 MP colour cameras; the four tracking cameras are not accessible); the headset's own wrap-around passthrough is not available to apps. Enlarging the projection would only magnify the same image and break the registration with the real world. Full wrap-around DR needs other hardware (e.g. a video see-through headset with full-view camera access such as the Varjo XR-4, or a 360° camera).
- MIRAGE's latency (several frames) is visible as lag against the headset's passthrough; moving persons near the edge of the DR video can appear twice for a moment.
- The camera sits a few centimetres from the eyes, so near objects show parallax. The projection's field of view comes from the camera intrinsics and assumes the image covers the full sensor width with a centred principal point.
- Camera images stay on the PC (Meta: images sent to the host over Link do not leave it).

### In-vehicle VR (windshield)
For the in-vehicle study setup (**MIRAGE > Prepare VR > In-vehicle windshield**): the DR video is only visible through the `Front Glass Placeholder` (stencil):
1. Set up passthrough for your XR headset (depends on the XR system).
2. Match the `Front Glass Placeholder` to your vehicle's windshield (ideally replace it with a 3D model of the windshield using the same material and shader); run the scene to align it with the real world.
3. Move the `Camera Input` object (green gizmo) to the position of the real windshield camera.
4. Set the `VideoProjectionSurface` field of view to your camera's field of view (ideally covering the whole windshield) and adjust the viewing distance if needed.
5. Document the adjustments; they only need to be done once per vehicle setup.

## Available Effects
All post-processing effects are in `Assets/Resources/PostProcessing`. With a `Pipeline` in the scene each effect registers automatically; the `Desktop` scene contains all of them under `PostProcessors`.

Each PostProcessor has a `Class Settings` list: `Class ID` is the COCO class index (`Resources/Models/YOLO/coco_classes.txt`); body parts use `part * 1000` (e.g. Face = 13000, see [Models/SCHP/README.md](Models/SCHP/README.md)). Every effect has a minimum and maximum distance range. Some effects use the `Color` field as a colour, others as a packed parameter vector. Unity initialises colours as (0,0,0,0), which is fully transparent and can make an effect invisible. After changing `Class Settings` at runtime press **Update Classes**.

The names below are the conceptual labels of the paper (name in the Inspector in brackets).

### Augmented Reality Effects

| Effect Name | Description | Script(s) | Settings | Additional Info |
|---|---|---|---|---|
| Outline Overlay (Expand) | Draws a coloured outline around detected objects | PostProcessor, OutlineSegmentationShader | Class ID, Range, Color, Width | Width 0 = thin edge; > 0 = outline of that many pixels outside the region (also used by region and bone outlines) |
| Object Icon | Renders a 2D icon anchored to the object's bounding box | IconPostProcessor | Class ID, Range, Color, Location, Offset | – |
| Info Label (Text) | Displays object class name and distance as a text label | ObjectInfoPostProcessor | Class ID, Range, Color, Location, Offset | – |
| Bounding Box | Draws a rectangular bounding box around the object | BoundsPostProcessor | Class ID, Range, Color | – |

### Diminished Reality Effects

| Effect Name | Description | Script(s) | Settings | Additional Info |
|---|---|---|---|---|
| Object Removal | Removes the object visually using inpainting | MIGANRunner | Class ID, Range | Applied directly to the MI-GAN model |
| Opacity Reduction (Transparentize) | Makes the object semi-transparent | ImagePostProcessor, OpacityMaskSegmentationShader | Class ID, Range, Opacity (Color.alpha) | Requires Object Removal. Runs after blur/painterly and keeps their result, so they combine. |
| Outline Only | Removes the object interior while keeping an outline | – | Class ID, Range, Color | Combines Object Removal + Outline Overlay |
| Gaussian Blur | Applies a blur filter over the object region | GaussianBlurImagePostProcessor | Class ID, Range, Radius (Color.r), Sigma (Color.g) | Radius (0–30)*, Sigma (0–16)* |
| Scale Down Object** | Reduces the apparent size of the object | TransformPostProcessor, ImageCopyPostProcessor | Class ID, Range, Scale, Location, Offset | Requires Object Removal |
| Body region / bone DR | Opacity, blur and outline per body region or per bone (gradients) | The Opacity, Gaussian Blur and Outline effects read the body parts and the bone field | Set in the UI (region and bone cards) | See [DR of people](#dr-of-people) |

### Modified Reality Effects

| Effect Name | Description | Script(s) | Settings | Additional Info |
|---|---|---|---|---|
| Color Mask | Recolours the object using a flat colour overlay | PostProcessor, ColoredMaskSegmentationShader | Class ID, Range, Color | – |
| Painterly Filter (Style Transfer) | Applies a Kuwahara-style painterly filter to the object | ImagePostProcessor, KuwaharaSegmentationShader | Class ID, Range, Radius (Color.r), Sectors (Color.g), Strength (Color.b) | Radius (1–5)*, Sectors (4–16)*, Strength (0–255)* |
| Sprite Replace | Replaces the object with a 2D sprite prefab | BoundsPostProcessor | Class ID, Range, Color, Location, Offset, Image Prefab | Requires Object Removal |
| Scale Up Object** | Increases the size of the object | TransformPostProcessor, ImageCopyPostProcessor | Class ID, Range, Scale | Can be combined with Object Removal |
| Translate Object** | Moves the object in screen or world space | TransformPostProcessor, ImageCopyPostProcessor | Class ID, Range, Location, Offset | Can be combined with Object Removal |
| Rotate Object** | Rotates the object around its centre | TransformPostProcessor, ImageCopyPostProcessor | Class ID, Range, Rotation | Can be combined with Object Removal |

\* Assumes the Unity colour picker is set to RGBA (0–255)<br>
\*\* Requires `TransformPostProcessor` and `ImageCopyPostProcessor` with identical class settings

## Creating new Effects
Effects are C# scripts with compute shaders. `SegmentationCommon.hlsl` handles the class settings on the shader side (including body parts and the bone DR field).

- **PostProcessor (GPU):** executes a shader that adds something to the image, using the segmentation mask. Example: `ColoredMaskSegmentationShader.compute`.
- **ImagePostProcessor (GPU):** manipulates the input image using the segmentation mask. Examples: `CopySegmentationShader.compute`, `GaussianBlurImagePostProcessor.cs`.
- **CPUPostProcessor (CPU):** effects built from Unity prefabs (e.g. a bounding box); handles classes, initialisation and updates. Example: `IconPostProcessor.cs`.

## Adding new models
MIRAGE uses Unity Inference Engine (`com.unity.ai.inference` 2.6.1, formerly Sentis); see its [documentation](https://docs.unity3d.com/Packages/com.unity.ai.inference@2.6/manual/index.html) and `ModelRunner.cs`.

1. Export the model to ONNX (not all ONNX models are [compatible](https://docs.unity3d.com/Packages/com.unity.ai.inference@2.2/manual/supported-operators.html); we cannot help with exports of other models). Add it to Unity; if no errors are shown it is most likely compatible. Note its input and output tensors.
2. Inherit from `ModelRunner` (or `InpaintingRunner`, `DepthEstimationRunner`, `SegmentationRunner`) and implement the abstract methods; `YOLORunner`, `MIGANRunner`, `DepthAnythingRunner`, `PartParsingRunner` and `PoseRunner` are examples.
3. Test it in a scene with a `ModelExecutor` (see `Scenes/Models/`), then integrate it in `Pipeline.cs`.

## Validation

- **Offline checks** (no Unity needed; PowerShell 7 executes them, Windows PowerShell 5.1 only compiles): shaders, runtime, presets, UI, usability, and the bone-gradient field — see [Tests/README.md](Tests/README.md). `Tests/Validate-BoneDr.ps1` checks the bone DR field (CPU reference of the shader): the example profile, no step above 0.1 DR between neighbouring pixels, constant DR preserved, fade, hidden hips, One Euro filter, tracking, assignment and presets.
- **In Unity (graphics device needed):** **MIRAGE > Validate > Inpainting GPU smoke tests** and **MIRAGE > Validate > Bone DR GPU and pose model check** (compares the bone field shader with its CPU reference, and the Unity pose graph with onnxruntime on `Assets/Resources/Videos/test.jpg`, a local image with one person that you provide; skipped without it).

These checks do not replace testing a scene with the real models, recorded videos and the target hardware.

## Known issues

- **Depth Anything 3 does not load with Inference Engine 2.6.1:** `DepthAnythingRunner` fails while compiling its graph (`NullReferenceException` in `EinsumToMatMulPass`, inside the package). The pipeline then runs without depth: distance ranges and labels have no effect, all other effects work.
- **Passthrough around the DR video over Link** can stop the camera images (see [Headset options](#headset-options)).
- **Ultra** requests 1728×1728, which Meta's documentation does not list (see [Resolution profiles](#resolution-profiles)).
- The managed test assemblies only execute under PowerShell 7 (`pwsh`); Windows PowerShell 5.1 compiles them.

## Benchmarks
Data and instructions are in the `Benchmarks` folder.

### Results
| Hardware | Segmentation ms | Inpainting ms | Depth Estimation ms | Post Processing ms | Unity FPS |
|---|---|---|---|---|---|
| 11th Gen Intel(R) Core(TM) i7-11700K @ 3.60GHz : NVIDIA GeForce RTX 3080 | 133.66 ± 33.45 | 146.78 ± 35.07 | 148.48 ± 30.99 | 0.11 ± 0.12 | 20.77 ± 10.95 |
| AMD Ryzen 5 9600X 6-Core Processor : NVIDIA GeForce RTX 4070 Ti SUPER | 75.52 ± 20.19 | 85.18 ± 19.78 | 85.30 ± 19.64 | 0.05 ± 0.12 | 28.48 ± 9.59 |
| Intel(R) Core(TM) i7-14700F : NVIDIA GeForce RTX 4080 SUPER | 88.53 ± 25.38 | 105.43 ± 28.35 | 106.90 ± 25.37 | 0.07 ± 0.10 | 28.92 ± 14.28 |
| Intel(R) Core(TM) i7-14700KF : NVIDIA GeForce RTX 4090 | 72.39 ± 15.41 | 86.41 ± 20.33 | 87.37 ± 17.93 | 0.04 ± 0.09 | 28.43 ± 12.16 |
| Intel(R) Core(TM) i7-14700K : NVIDIA GeForce RTX 5080 | 57.50 ± 15.84 | 71.87 ± 23.75 | 72.23 ± 23.20 | 0.04 ± 0.09 | 38.89 ± 17.32 |

These measurements are from September 2025, before the current YOLO26/DA3 stack, the synchronized pipeline and the body part / pose stages; rerun the benchmarks before using them to estimate current performance. In concurrent mode, segmentation and depth overlap, so adding their durations does not give an iteration's latency. The Unity FPS refers to the updated content; passthrough runs at the headset's own rate (90 Hz for the Varjo 3).

`Pipeline.PublishedFrameId`, `PublishedFrameCount`, `PublishedCaptureTime` and `LastFrameLatencyMilliseconds` expose processed-frame information; the latency is source arrival to Unity graphics-queue submission, not camera-to-display latency.

### How to Benchmark
1. Open one of the benchmark scenes (pre-configured to use all pipeline components).
2. Assign the models as in [Preparing a scene](#preparing-a-scene).
3. Adjust the `BenchmarkManager` in the Inspector (by default a 60-second benchmark starts on launch), or use the **Benchmark Controller** window in the `MIRAGE` menu.
4. Results are reported in the console and, if enabled, exported as `.csv` to `MIRAGE Unity/BenchmarkExports/`. `BenchmarkAutomation` automates runs.

## Expert User Study
The data from the expert user study and the evaluation script are in the `ExpertSurvey` folder. Participants' verbal feedback was transcribed with [OpenAI Whisper](https://github.com/openai/whisper).

## Statistical Analysis
The statistical analyses (benchmark and expert user study) were tested with RStudio 2026.01.0, R 4.5.2 and Rtools45.

## Citation

If you use this work, please cite it as:

Pascal Jansen, Julian Britten, Mark Colley, Markus Sasalovici, and Enrico Rukzio. 2026. **MIRAGE: Enabling Real-Time Automotive Mediated Reality.** In *Proceedings of the 2026 CHI Conference on Human Factors in Computing Systems (CHI ’26)*, April 13–17, 2026, Barcelona, Spain. ACM. DOI: 10.1145/3772318.3791195

```
@inproceedings{jansen2026mirage,
  author    = {Jansen, Pascal and Britten, Julian and Colley, Mark and Sasalovici, Markus and Rukzio, Enrico},
  title     = {MIRAGE: Enabling Real-Time Automotive Mediated Reality},
  booktitle = {Proceedings of the 2026 CHI Conference on Human Factors in Computing Systems (CHI '26)},
  year      = {2026},
  month     = apr,
  location  = {Barcelona, Spain},
  publisher = {ACM},
  doi       = {10.1145/3772318.3791195},
  isbn      = {979-8-4007-2278-3/2026/04}
}
```

## References

- [Unity Inference Engine](https://docs.unity3d.com/Packages/com.unity.ai.inference@2.6/manual/index.html)
- [Ultralytics YOLO](https://docs.ultralytics.com/) (segmentation, pose)
- [Depth Anything 3](https://github.com/ByteDance-Seed/Depth-Anything-3), [MI-GAN](https://github.com/Picsart-AI-Research/MI-GAN), [ByteTrack](https://github.com/penspanic/ByteTrack-CSharp)
- [Self-Correction-Human-Parsing (SCHP)](https://github.com/GoGoDuck912/Self-Correction-Human-Parsing), [SegFormer-B0 clothes](https://huggingface.co/mattmdjaga/segformer_b0_clothes)
- Body regions: Rixen et al., *Exploring Augmented Visual Alterations in Interpersonal Communication*, CHI '21
- Keypoint smoothing: Casiez, Roussel and Vogel, *1 € Filter*, CHI '12, https://doi.org/10.1145/2207676.2208639
- Meta [Passthrough Camera API](https://developers.meta.com/horizon/documentation/unity/unity-pca-overview/) (MRUK `PassthroughCameraAccess`)

The UI was built using
- [Unity UI Extensions](https://github.com/Unity-UI-Extensions/com.unity.uiextensions)
- [HSV Color Picker](https://github.com/judah4/HSV-Color-Picker-Unity)

Graphics for (Replace Effect)
- https://de.m.wikipedia.org/wiki/Datei:Person_icon_BLACK-01.svg
- https://de.wikipedia.org/wiki/Datei:Car_pictogram.svg
