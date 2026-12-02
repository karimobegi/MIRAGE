# Bone-gradient DR (pose model) - optional

With a human pose model MIRAGE can set diminished reality **per bone of the skeleton** and let it change **smoothly over the body**, for example no DR at the head, full DR at the belly and no DR at the legs again. Opacity, blur and outline can be set per bone. There are no hard edges between bones.

Bone gradients work **at the same time** as the per-region DR of the body part model ([../SCHP/README.md](../SCHP/README.md)): for every pixel and effect the stronger DR wins.

The pose model is optional. Without it MIRAGE behaves as before and the bone UI is hidden.

## 1. Get a model

Any Ultralytics YOLO pose model with the 17 COCO keypoints works (YOLO26, YOLO11, YOLOv8 `-pose`). Export it to ONNX:

```python
from ultralytics import YOLO
YOLO("yolo26n-pose.pt").export(format="onnx")   # NMS-free end2end output (1, 300, 57)
```

Both the default end2end export and dense exports (`end2end=False`, output `(1, 56, 8400)`) are detected automatically. The nano model (`n`, 12 MB) is enough for the skeleton; larger models give steadier keypoints for small or occluded persons.

Check a file (`pip install onnx onnxruntime numpy`, `opencv-python` for the image):

```
python Models/Pose/check_pose_onnx.py path/to/yolo26n-pose.onnx path/to/image.jpg
```

## 2. Add it to Unity

1. Copy the `.onnx` into the project, e.g. `Assets/Resources/Models/Pose/yolo26n-pose.onnx` (ONNX files are not part of the repository).
2. Drag `Assets/Resources/Models/Pose/PoseEstimation.prefab` below the `Models` object, next to `YOLO`, `DepthAnything`, `MI-GAN` and `PartParsing`. The Desktop UI scene already contains it.
3. Assign the ONNX to the **Model Asset** field of the `PoseEstimation` object.
4. Press Play. The `Pipeline` finds the component automatically. Image and output sizes are copied from the `YOLO` object.

## 3. Use it (Desktop UI)

1. In the class column switch to the second page (**Body Parts >** or **Bones >**) and tick **Bones (gradient)**. A card with a skeleton appears.
2. Click bones in the skeleton to select them (several at once; **All** / **None**). The figure faces you, so the person's left (`L`) is on the right.
3. Set the DR of the selected bones with the opacity/blur graph and the outline slider. **Reset** removes the DR of the selected bones. Bones are coloured by their DR.
4. **Fade** sets how much of each bone is used for the gradient into its neighbours: 100% = the DR changes continuously from bone centre to bone centre, smaller values keep a bone's own DR over more of the bone and change faster near the joints.
5. Apply or save as usual. Bones are stored in presets in a `bones` section (`fade` and one entry per bone with DR). The pose model only runs while a bone has DR.

Example (the supervisor's case): select **Belly**, drag the graph to opacity 1, keep the other bones at 0, fade 100%. DR is 0 at the head and chest centre, rises over the lower chest, is 1 at the belly centre, and falls to 0 over the hips and thighs.

## How it works

Per frame (only while a bone has DR), see `PoseRunner.cs`, `Skeleton.cs` and `BoneDrField.compute`:

1. The pose model runs on the same camera snapshot as segmentation and depth (in parallel with them). The best 20 poses are read back (one small buffer).
2. Poses are tracked over frames (bounding box IoU) and their keypoints are smoothed with a One Euro filter (Casiez et al., CHI 2012). A person the model misses keeps its last pose for up to 5 frames while its DR fades out.
3. Each pose is assigned to a person instance of the YOLO segmentation (bounding box IoU). Only pixels of that person get bone DR.
4. The field kernel computes the DR of every person pixel:
   - Bones: head (face centre to neck), chest and belly (upper and lower half of the shoulder-hip quadrilateral, the spine is their axis), upper arms, forearms, thighs, shins. The shoulders count as the neck joint, the hips as the pelvis joint.
   - Joint value = confidence-weighted mean of the bones meeting at that joint.
   - Along a bone the DR ramps from the joint value to the bone's own value at its centre with `g(x) = x (2 - x)` over the fade part of each half bone (no crease at the centre).
   - Where unrelated bones touch (an arm in front of the torso) the bones blend over about 2% of the person's height. Beyond a shared joint the neighbouring bone takes over; hands, feet and hair stay with their bone.
   - Keypoints with visibility between 0.25 and 0.5 fade in, so bones do not switch on and off.
5. The Opacity, Gaussian blur and Outline effects read the field and combine it with their class settings (stronger DR wins):
   - **Opacity**: whole persons are inpainted while bones use opacity; every person pixel is drawn again with opacity `1 - bone opacity DR`.
   - **Blur**: sigma `16 * blur DR` (the limits of the blur effect), radius `3 sigma` (max 30).
   - **Outline**: white, drawn outside the person, its width follows the field (tapered); widths below 3 px are drawn translucent.

Opacity now runs after the other image effects and multiplies their alpha, so blur and opacity on the same region (or bone) combine. Before, the blur hid the opacity.

## Settings (`PoseEstimation` object)

| Field | Meaning |
|---|---|
| Min Score | Minimum confidence of a pose (0.3) |
| Iou Threshold | NMS IoU, only for dense exports |
| Max Detections | Poses read back per frame (20) |
| Max Persons | Persons that get bone DR per frame (8) |
| Keypoint Confidence Low / High | Visibility range over which a bone fades in (0.25 / 0.5) |
| Match Iou | Minimum IoU pose - segmentation person and pose - track (0.3) |
| Boundary Softness | Blend width between unrelated bones, fraction of the person's height (0.02) |
| Temporal Smoothing, Min Cutoff, Beta | One Euro filter (1 Hz, 0.02 per px/s) |
| Max Missed Frames | Frames a lost person keeps its pose while its DR fades (5) |

## Checks

- `Tests/Validate-BoneDr.ps1` (PowerShell 7) runs `Tests/BoneDrChecks.cs` on the CPU reference of the field: the example profile, no step above 0.1 DR between adjacent pixels (also with random bone values), constant DR stays constant, fade, hidden hips, One Euro filter, tracking, assignment and presets.
- In Unity: **MIRAGE > Validate > Bone DR GPU and pose model check** compares the GPU field with the CPU reference and the Unity pose graph with onnxruntime on `Assets/Resources/Videos/test.jpg`.

## Limitations

- The skeleton defines where a bone is, not the exact border of a body part. Near where an arm crosses the torso, the DR blends over a few pixels instead of following the sleeve. Combine with body regions (SCHP) when exact part borders matter.
- Persons the pose model does not detect, or that are not matched to a segmented person, get no bone DR (with bone opacity they are drawn fully).
- Left/right come from the pose model and can swap for persons seen from behind.
- Bone DR applies to persons only and has no depth range.
- The visual quality, flicker and frame rate with the real model have to be checked on recorded videos on the target hardware.
