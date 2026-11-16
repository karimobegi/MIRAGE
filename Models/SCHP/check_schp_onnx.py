"""Checks that an SCHP (Self-Correction-Human-Parsing) ONNX file has the interface MIRAGE's PartParsingRunner expects.

Usage:  python check_schp_onnx.py path/to/schp_lip.onnx [optional_test_image.png]
Needs:  pip install onnx onnxruntime numpy   (opencv-python only for the optional test image)

Expected interface (LIP model, 20 labels):
  input   (N, 3, 473, 473)  float32, BGR order, values 0-1 normalised with mean [0.406, 0.456, 0.485] / std [0.225, 0.224, 0.229]
  outputs [0] parsing logits (N, 20, 119, 119)
          [1] fusion  logits (N, 20, 119, 119)   <- used by MIRAGE (final prediction of the SCHP reference code)
          [2] edge    logits (N,  2, 119, 119)   (ignored)
The batch dimension must be dynamic: MIRAGE parses all persons of a frame in one batch.
"""
import sys

import numpy as np
import onnx
import onnxruntime as ort

LABELS = ["Background", "Hat", "Hair", "Glove", "Sunglasses", "Upper-clothes", "Dress", "Coat", "Socks", "Pants",
          "Jumpsuits", "Scarf", "Skirt", "Face", "Left-arm", "Right-arm", "Left-leg", "Right-leg", "Left-shoe", "Right-shoe"]
MEAN = np.array([0.406, 0.456, 0.485], np.float32)  # B, G, R
STD = np.array([0.225, 0.224, 0.229], np.float32)


def dims(value_info):
    return [d.dim_value if d.dim_value else (d.dim_param or "?") for d in value_info.type.tensor_type.shape.dim]


def main(path, image=None):
    ok = True
    model = onnx.load(path)
    onnx.checker.check_model(model)
    inputs, outputs = model.graph.input, model.graph.output
    print("input :", [(i.name, dims(i)) for i in inputs])
    print("output:", [(o.name, dims(o)) for o in outputs])

    if len(inputs) != 1 or dims(inputs[0])[1:] != [3, 473, 473]:
        print("FAIL: expected a single input (N, 3, 473, 473)"); ok = False
    if isinstance(dims(inputs[0])[0], int):
        print("FAIL: the batch dimension is fixed, export with a dynamic batch axis"); ok = False
    if len(outputs) < 2 or dims(outputs[1])[1:] != [20, 119, 119]:
        print("FAIL: output [1] must be the 20 x 119 x 119 fusion logits (this is not the LIP model, or the outputs are in another order)"); ok = False

    session = ort.InferenceSession(path, providers=["CPUExecutionProvider"])
    if image:
        import cv2
        bgr = cv2.resize(cv2.imread(image), (473, 473)).astype(np.float32) / 255.0
        x = ((bgr - MEAN) / STD).transpose(2, 0, 1)[None]
    else:
        x = np.random.RandomState(0).randn(1, 3, 473, 473).astype(np.float32)
    single = session.run(None, {inputs[0].name: x})
    batch = session.run(None, {inputs[0].name: np.concatenate([x, x[:, :, ::-1].copy()], 0)})
    diff = float(np.abs(batch[1][0] - single[1][0]).max())
    print(f"batch of 2 gives the same result as a single image: max difference {diff:.2e}")
    if diff > 1e-3:
        print("FAIL: batched inference differs from single inference"); ok = False
    if image:
        labels = single[1][0].argmax(0)
        print("labels found:", {LABELS[k]: int((labels == k).sum()) for k in np.unique(labels)})
    print("OK: this model is compatible with MIRAGE's PartParsingRunner." if ok else "NOT compatible, see messages above.")
    return 0 if ok else 1


if __name__ == "__main__":
    if len(sys.argv) < 2:
        print(__doc__); sys.exit(2)
    sys.exit(main(sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else None))
