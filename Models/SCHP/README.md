# Body part segmentation - optional

MIRAGE can segment the **parts of a human body** (face, hair, upper clothes, arms, legs, shoes, ...) instead of treating a person as one object. Every existing effect (colour, outline, opacity, blur, Kuwahara, object removal) can then be applied to a single body part.

The model is **optional and not shipped with MIRAGE**. You download it yourself and add it to the scene like the YOLO, MI-GAN and depth models. Without it MIRAGE behaves exactly as before and the body part UI is hidden.

## 1. Choose and get a model

Two models are supported, MIRAGE detects which one you assigned:

| | SCHP (LIP) | SegFormer-B0 (ATR) |
|---|---|---|
| Source | [Self-Correction-Human-Parsing](https://github.com/GoGoDuck912/Self-Correction-Human-Parsing) (export the LIP checkpoint to ONNX yourself) | [mattmdjaga/segformer_b0_clothes](https://huggingface.co/mattmdjaga/segformer_b0_clothes), ready-made ONNX: [Xenova/segformer_b0_clothes](https://huggingface.co/Xenova/segformer_b0_clothes/tree/main/onnx) - take **`model.onnx`** (not the fp16 / quantized files) |
| Size | 267 MB, 66.7 M parameters | 15 MB, 3.7 M parameters |
| Cost per person | ~150 GFLOPs | several times lower (see below) |
| Accuracy | higher, cleaner borders | coarser, noisier (small parts such as arms and shoes suffer most) |
| Parts | Hat, Hair, Glove, Sunglasses, Upper-clothes, Dress, Coat, Socks, Pants, Jumpsuits, Scarf, Skirt, Face, arms, legs, shoes | Hat, Hair, Sunglasses, Upper-clothes, Skirt, Pants, Dress, Scarf, Face, arms, legs, shoes (no gloves, socks, coat, jumpsuit; belt and bag are not used) |
| Input | `(N,3,473,473)` BGR | `(N,3,S,S)` RGB, S a multiple of 32 (default 384, 512 is more accurate) |

Measured with onnxruntime on a CPU for one person crop (relative numbers only, a GPU in Unity will differ): SCHP 473 = 461 ms, SegFormer-B0 512 = 123 ms (3.7x faster), SegFormer-B0 384 = 62 ms (7.4x faster). Transformer layers run less efficiently than convolutions, so the gain is smaller than the FLOP count suggests. Measure on your own hardware.

Parts a model can't predict are hidden in the UI. Both models are mapped onto the same body part IDs, so presets and effects work with either.

Check a downloaded file with the script in this folder (`pip install onnx onnxruntime numpy`); it detects the model and verifies input, outputs and batching:

```
python Models/SCHP/check_schp_onnx.py path/to/model.onnx
```

SCHP export requirements: dynamic batch axis; the network returns `[[parsing, fusion], [edge]]` and must be wrapped to return `(parsing, fusion, edge)` in this order. MIRAGE uses the fusion output (index 1).

## 2. Add it to Unity

1. Copy the `.onnx` into the Unity project (anywhere below `Assets`). Unity imports it as a *Model Asset*.
2. Drag `Assets/Resources/Models/SCHP/PartParsing.prefab` into the scene, next to the other models (below the `Models` object). The Desktop UI scene already contains it.
3. Assign the ONNX to the **Model Asset** field of the `PartParsing` object.
4. Press Play. The `Pipeline` finds the component automatically. In the settings UI the class column now has a **Body Parts >** switch with the selectable parts.

Image and output sizes are copied from the `YOLO` object, so they always match. With an empty Model Asset the component stays off and only logs one info message.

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

*Left/right follow the dataset convention: they refer to the left/right of the depicted person, not of the viewer.*

## Settings (`PartParsing` object)

| Field | Meaning |
|---|---|
| `Profile` | `Auto` detects the model from the ONNX (recommended). Set it manually only if detection picks the wrong one. |
| `Input Width / Height` | `0` = default of the model (SCHP 473, SegFormer 384). SegFormer: a multiple of 32, 512 is more accurate but slower. Smaller is faster. |
| `Max Persons` | Number of persons (largest first) that get body parts per frame. Cost grows linearly. Default 2, up to 8. |
| `Min Person Height` | Persons whose box is smaller (in output pixels) are not parsed, tiny persons are unreliable. |
| `Crop Margin` | Size of the square crop around a person relative to its box. |
| `Update Rate` | Fraction of the model layers scheduled per frame. 1 gives the lowest latency; the pipeline waits for this step, so lower values reduce the frame rate. |

If the frame rate drops, lower `Max Persons`, raise `Min Person Height`, use the SegFormer model, and/or reduce its input size.

## How it works

Both models were trained on person-centred images and are much less accurate on a whole camera frame. MIRAGE therefore crops each detected person (square, black padding), runs all crops in one batched inference on the GPU, and writes the predicted part into the YOLO instance buffer **only for pixels of the instance the crop was made for**, so overlapping persons do not leak into each other. Everything stays on the GPU and belongs to the same camera snapshot as segmentation and depth.

Classes are encoded as `part * 1000 + classId` in the instance buffer (see `BodyParts.cs`); the shared shader code in `SegmentationCommon.hlsl` matches a plain class ID against the whole class and a part ID against exactly that part.

Validate the C# and shader code with the scripts in `Tests/` (see the README there). Quality and speed on your hardware have to be checked on recorded video with the real model.
