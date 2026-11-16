# Body part segmentation (SCHP) - optional

MIRAGE can segment the **parts of a human body** (face, hair, upper clothes, arms, legs, shoes, ...) instead of treating a person as one object. Every existing effect (colour, outline, opacity, blur, Kuwahara, object removal) can then be applied to a single body part.

The model is **optional and not shipped with MIRAGE**. You download/export it yourself and add it to the scene like the YOLO, MI-GAN and depth models. Without it MIRAGE behaves exactly as before and the body part UI is hidden.

## 1. Get the model

MIRAGE uses the **LIP** model (20 labels, 473 x 473 input) of [Self-Correction-Human-Parsing (SCHP)](https://github.com/GoGoDuck912/Self-Correction-Human-Parsing). Download the LIP checkpoint from that repository and export it to ONNX (we can't assist in exporting models, see the repository of the model).

The ONNX must have this interface:

| | |
|---|---|
| Input | `(N, 3, 473, 473)` float32, **BGR**, 0-1 range, normalised with mean `[0.406, 0.456, 0.485]` and std `[0.225, 0.224, 0.229]` (MIRAGE does this itself) |
| Output 0 | parsing logits `(N, 20, 119, 119)` |
| **Output 1** | **fusion logits `(N, 20, 119, 119)`** - the one MIRAGE uses |
| Output 2 | edge logits `(N, 2, 119, 119)` (ignored) |
| Batch axis | must be **dynamic** (all persons of a frame are processed in one batch) |

The original network returns `[[parsing, fusion], [edge]]`; wrap it so that it returns `(parsing, fusion, edge)` in this order when exporting.

Check your file with the script in this folder (`pip install onnx onnxruntime numpy`):

```
python Models/SCHP/check_schp_onnx.py path/to/schp_lip.onnx
```

## 2. Add it to Unity

1. Copy the `.onnx` into the Unity project (anywhere below `Assets`). Unity imports it as a *Model Asset*.
2. Drag `Assets/Resources/Models/SCHP/PartParsing.prefab` into the scene, next to the other models (below the `Models` object).
3. Assign the ONNX to the **Model Asset** field of the `PartParsing` object.
4. Press Play. The `Pipeline` finds the component automatically. In the settings UI the class column now has a **Body Parts >** switch with the selectable parts.

Image and output sizes are copied from the `YOLO` object, so they always match.

## 3. Use it

Select a body part, add an effect (for example *Outline* or *Opacity*) and save. Selecting a body part switches the model on, it costs nothing while no part is selected. Effects that work on whole objects (bounding box, icon, info, ...) are not offered for body parts. Presets can store body parts like any other class.

Setting a body part in the Inspector (`Class Settings` of a PostProcessor) works too: use the class ID `part * 1000` where `part` is the LIP label, for example Face = `13000`, Hair = `2000`. A normal person class ID (`0`) still matches the complete person including all of its parts.

| ID | Part | ID | Part | ID | Part | ID | Part |
|---|---|---|---|---|---|---|---|
| 1000 | Hat | 6000 | Dress | 11000 | Scarf | 16000 | Left leg |
| 2000 | Hair | 7000 | Coat | 12000 | Skirt | 17000 | Right leg |
| 3000 | Glove | 8000 | Socks | 13000 | Face | 18000 | Left shoe |
| 4000 | Sunglasses | 9000 | Pants | 14000 | Left arm | 19000 | Right shoe |
| 5000 | Upper clothes | 10000 | Jumpsuit | 15000 | Right arm | | |

*Left/right follow the LIP convention: they refer to the left/right of the depicted person, not of the viewer.*

## Settings (`PartParsing` object)

| Field | Meaning |
|---|---|
| `Max Persons` | Number of persons (largest first) that get body parts per frame. Cost grows linearly. Default 4, up to 8. |
| `Min Person Height` | Persons whose box is smaller (in output pixels) are not parsed, SCHP is unreliable on tiny persons. |
| `Crop Margin` | Size of the square crop around a person relative to its box. |
| `Update Rate` | Fraction of the model layers scheduled per frame (same as the other models). |

## How it works

SCHP was trained on person-centred crops and is much less accurate when run on a whole camera frame. MIRAGE therefore crops each detected person (square, black padding, like the SCHP preprocessing), runs all crops in one batched inference on the GPU, and writes the predicted part into the YOLO instance buffer **only for pixels of the instance the crop was made for**, so overlapping persons do not leak into each other. Everything stays on the GPU and belongs to the same camera snapshot as segmentation and depth.

Classes are encoded as `part * 1000 + classId` in the instance buffer (see `BodyParts.cs`); the shared shader code in `SegmentationCommon.hlsl` matches a plain class ID against the whole class and a part ID against exactly that part.

Validate the C# and shader code with the scripts in `Tests/` (see the README there). Whether the quality and speed suit your hardware has to be checked on recorded video with the real model; SCHP is a ResNet-101 and the cost depends on `Max Persons`.
