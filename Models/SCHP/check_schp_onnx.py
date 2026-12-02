"""Checks that an ONNX file has the interface MIRAGE's PartParsingRunner expects (SCHP LIP or SegFormer ATR).

Usage:  python check_schp_onnx.py path/to/model.onnx [optional_test_image.png]
Needs:  pip install onnx onnxruntime numpy   (opencv-python only for the optional test image)

Supported models (detected from the name of the input):
  SCHP LIP (https://github.com/GoGoDuck912/Self-Correction-Human-Parsing)
    input   'input'  (N, 3, 473, 473)  BGR, 0-1, mean [0.406, 0.456, 0.485] / std [0.225, 0.224, 0.229]
    outputs [0] parsing (N,20,119,119)  [1] fusion (N,20,119,119) <- used  [2] edge (N,2,119,119)
  SegFormer ATR (https://huggingface.co/mattmdjaga/segformer_b0_clothes, ONNX: Xenova/segformer_b0_clothes, file onnx/model.onnx)
    input   'pixel_values'  (N, 3, S, S)  RGB, 0-1, mean [0.485, 0.456, 0.406] / std [0.229, 0.224, 0.225], S multiple of 32
    output  'logits' (N, 18, S/4, S/4)
The batch dimension must be dynamic: MIRAGE parses all persons of a frame in one batch.
"""
import sys

import numpy as np
import onnx
import onnxruntime as ort

LIP = ["Background", "Hat", "Hair", "Glove", "Sunglasses", "Upper-clothes", "Dress", "Coat", "Socks", "Pants",
       "Jumpsuits", "Scarf", "Skirt", "Face", "Left-arm", "Right-arm", "Left-leg", "Right-leg", "Left-shoe", "Right-shoe"]
ATR = ["Background", "Hat", "Hair", "Sunglasses", "Upper-clothes", "Skirt", "Pants", "Dress", "Belt", "Left-shoe",
       "Right-shoe", "Face", "Left-leg", "Right-leg", "Left-arm", "Right-arm", "Bag", "Scarf"]
PROFILES = {
    # name: (input name, size, bgr, mean, std, output index, labels)
    "SCHP LIP": ("input", 473, True, [0.406, 0.456, 0.485], [0.225, 0.224, 0.229], 1, LIP),
    "SegFormer ATR": ("pixel_values", 384, False, [0.485, 0.456, 0.406], [0.229, 0.224, 0.225], 0, ATR),
}


def dims(value_info):
    return [d.dim_value if d.dim_value else (d.dim_param or "?") for d in value_info.type.tensor_type.shape.dim]


def main(path, image=None):
    ok = True
    model = onnx.load(path)
    onnx.checker.check_model(model)
    inputs, outputs = model.graph.input, model.graph.output
    print("input :", [(i.name, dims(i)) for i in inputs])
    print("output:", [(o.name, dims(o)) for o in outputs])

    profile = next((k for k, v in PROFILES.items() if inputs[0].name == v[0]), None)
    if profile is None or len(inputs) != 1:
        print("FAIL: unknown model. Expected a single input named 'input' (SCHP LIP) or 'pixel_values' (SegFormer ATR)")
        return 1
    _, size, bgr, mean, std, out_index, labels = PROFILES[profile]
    print("detected:", profile)
    if isinstance(dims(inputs[0])[0], int):
        print("FAIL: the batch dimension is fixed, export with a dynamic batch axis"); ok = False
    if len(outputs) <= out_index:
        print(f"FAIL: expected an output at index {out_index}"); ok = False
        return 1
    declared = dims(outputs[out_index])[1]
    if isinstance(declared, int) and declared != len(labels):
        print(f"FAIL: output [{out_index}] must have {len(labels)} label channels"); ok = False
    if profile == "SCHP LIP" and dims(inputs[0])[1:] != [3, 473, 473]:
        print("FAIL: SCHP must have a fixed (N, 3, 473, 473) input"); ok = False

    session = ort.InferenceSession(path, providers=["CPUExecutionProvider"])
    mean, std = np.array(mean, np.float32), np.array(std, np.float32)
    if image:
        import cv2
        img = cv2.resize(cv2.imread(image), (size, size)).astype(np.float32) / 255.0
        img = img if bgr else img[..., ::-1]
        x = ((img - mean) / std).transpose(2, 0, 1)[None].astype(np.float32)
    else:
        x = np.random.RandomState(0).randn(1, 3, size, size).astype(np.float32)
    name = inputs[0].name
    single = session.run(None, {name: x})[out_index]
    batch = session.run(None, {name: np.concatenate([x, x[:, :, ::-1].copy()], 0)})[out_index]
    if single.shape[1] != len(labels):
        print(f"FAIL: the model returned {single.shape[1]} label channels, expected {len(labels)}"); ok = False
    diff = float(np.abs(batch[0] - single[0]).max())
    print(f"logits {single.shape}; batch of 2 equals single image: max difference {diff:.2e}")
    if diff > 1e-3:
        print("FAIL: batched inference differs from single inference"); ok = False
    if image:
        found = single[0].argmax(0)
        print("labels found:", {labels[k]: int((found == k).sum()) for k in np.unique(found)})
    print("OK: compatible with MIRAGE's PartParsingRunner." if ok else "NOT compatible, see messages above.")
    return 0 if ok else 1


if __name__ == "__main__":
    if len(sys.argv) < 2:
        print(__doc__); sys.exit(2)
    sys.exit(main(sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else None))
