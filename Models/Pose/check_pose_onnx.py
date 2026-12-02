"""Checks that an ONNX file has the interface MIRAGE's PoseRunner expects and prints the poses it finds in an image.

Usage:  python check_pose_onnx.py path/to/yolo26n-pose.onnx [optional_test_image.jpg]
Needs:  pip install onnx onnxruntime numpy   (opencv-python only for the optional test image)

Supported: Ultralytics YOLO pose exports with the 17 COCO keypoints (YOLO26/YOLO11/YOLOv8 -pose), e.g.
    from ultralytics import YOLO
    YOLO("yolo26n-pose.pt").export(format="onnx")
  end2end (NMS-free, default for YOLO26):  output (1, Q, 6 + 51)  = x1, y1, x2, y2, score, class, 17 x (x, y, visibility)
  dense   (end2end=False):                 output (1, 5 + 51, A)  = cx, cy, w, h, score, 17 x (x, y, visibility)
Coordinates are pixels of the letterboxed input; MIRAGE places the scaled image at the top-left and pads right/bottom
with grey 114 (Ultralytics letterbox colour). This script uses the same letterbox, so its output is the reference for
MIRAGE > Validate > Bone DR GPU and pose model check in Unity.
"""
import sys

import numpy as np
import onnx
import onnxruntime as ort

KEYPOINT_VALUES = 17 * 3


def layout(shape):
    """('end2end' | 'dense', transpose) of the first output, as resolved by PoseRunner.ResolveLayout"""
    d1, d2 = shape[1], shape[2]
    if d2 == 6 + KEYPOINT_VALUES:
        return "end2end", False
    if d1 == 6 + KEYPOINT_VALUES:
        return "end2end", True
    if d1 == 5 + KEYPOINT_VALUES:
        return "dense", True
    if d2 == 5 + KEYPOINT_VALUES:
        return "dense", False
    raise SystemExit(f"FAIL: output {shape} is not a YOLO pose model with 17 keypoints")


def main():
    if len(sys.argv) < 2:
        raise SystemExit(__doc__)
    model = onnx.load(sys.argv[1])
    inputs = [(i.name, [d.dim_value or d.dim_param for d in i.type.tensor_type.shape.dim]) for i in model.graph.input]
    outputs = [(o.name, [d.dim_value or d.dim_param for d in o.type.tensor_type.shape.dim]) for o in model.graph.output]
    print("inputs ", inputs)
    print("outputs", outputs)
    meta = {p.key: p.value for p in model.metadata_props}
    for key in ("task", "kpt_shape", "end2end", "imgsz", "version"):
        if key in meta:
            print(f"  {key} = {meta[key]}")
    if meta.get("task", "pose") != "pose":
        raise SystemExit("FAIL: not a pose model")
    kind, transpose = layout(outputs[0][1])
    print(f"layout: {kind}{' (transposed)' if transpose else ''}")
    if len(sys.argv) < 3:
        print("PASS: interface ok (add an image to see detections)")
        return

    import cv2
    size = inputs[0][1][2] if isinstance(inputs[0][1][2], int) else 640
    image = cv2.imread(sys.argv[2])
    h, w = image.shape[:2]
    r = size / max(h, w)
    nh, nw = int(h * r), int(w * r)
    canvas = np.full((size, size, 3), 114, np.uint8)
    canvas[:nh, :nw] = cv2.resize(image, (nw, nh))
    x = canvas[:, :, ::-1].transpose(2, 0, 1)[None].astype(np.float32) / 255
    out = ort.InferenceSession(sys.argv[1], providers=["CPUExecutionProvider"]).run(None, {inputs[0][0]: x})[0][0]
    if transpose:
        out = out.T
    if kind == "end2end":
        rows = np.concatenate([out[:, :5], out[:, 6:]], 1)
    else:
        cx, cy, bw, bh = out[:, 0], out[:, 1], out[:, 2], out[:, 3]
        rows = np.concatenate([np.stack([cx - bw / 2, cy - bh / 2, cx + bw / 2, cy + bh / 2], 1), out[:, 4:]], 1)
        print("note: dense output without NMS, overlapping duplicates are listed")
    rows = rows[np.argsort(-rows[:, 4])]
    rows = rows[rows[:, 4] >= 0.3]
    print(f"{len(rows)} pose(s) with score >= 0.3 in {w} x {h} image")
    for row in rows[:8]:
        k = row[5:].reshape(17, 3)
        print(f"  score {row[4]:.2f}  box px {np.round(row[:4] / r).astype(int)}  nose UV ({k[0, 0] / r / w:.3f}, {k[0, 1] / r / h:.3f})"
              f"  visible keypoints {(k[:, 2] > 0.5).sum()}/17")


if __name__ == "__main__":
    main()
