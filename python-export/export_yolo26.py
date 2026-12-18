import os
import shutil
import urllib.request
import cv2
import numpy as np
import onnxruntime as ort
from ultralytics import YOLO

TARGET_ONNX_PATH = os.path.join("..", "dotnet", "ZoneGuard.Api", "Models", "yolo26n.onnx")
TEST_IMAGE_PATH = "bus.jpg"
# COCO classes we care about for person/vehicle zone breaches
TARGET_CLASSES = {
    0: "person",
    1: "bicycle",
    2: "car",
    3: "motorcycle",
    5: "bus",
    7: "truck",
}


def letterbox(img: np.ndarray, size: int = 640):
    h, w = img.shape[:2]
    scale = min(size / w, size / h)
    new_w, new_h = int(round(w * scale)), int(round(h * scale))
    resized = cv2.resize(img, (new_w, new_h), interpolation=cv2.INTER_LINEAR)

    pad_w = (size - new_w) / 2
    pad_h = (size - new_h) / 2
    top, bottom = int(round(pad_h - 0.1)), int(round(pad_h + 0.1))
    left, right = int(round(pad_w - 0.1)), int(round(pad_w + 0.1))

    padded = cv2.copyMakeBorder(
        resized, top, bottom, left, right, cv2.BORDER_CONSTANT, value=(114, 114, 114)
    )
    return padded, scale, left, top


def main():
    print("1. Loading pretrained yolo26n.pt and exporting NMS-free ONNX...")
    model = YOLO("yolo26n.pt")
    exported_path = model.export(format="onnx", imgsz=640, nms=False, simplify=True)
    print(f"   Exported to: {exported_path}")

    # Copy straight into the C# API Models folder
    os.makedirs(os.path.dirname(TARGET_ONNX_PATH), exist_ok=True)
    shutil.copy2(exported_path, TARGET_ONNX_PATH)
    print(f"   Copied model to: {os.path.abspath(TARGET_ONNX_PATH)}")

    # Smoke-test the exact ONNX graph using onnxruntime
    if not os.path.exists(TEST_IMAGE_PATH):
        urllib.request.urlretrieve("https://ultralytics.com/images/bus.jpg", TEST_IMAGE_PATH)

    img = cv2.imread(TEST_IMAGE_PATH)
    padded, scale, pad_x, pad_y = letterbox(img, 640)

    rgb = cv2.cvtColor(padded, cv2.COLOR_BGR2RGB).astype(np.float32) / 255.0
    tensor = np.transpose(rgb, (2, 0, 1))[np.newaxis, ...]  # (1, 3, 640, 640)

    session = ort.InferenceSession(TARGET_ONNX_PATH, providers=["CPUExecutionProvider"])
    input_name = session.get_inputs()[0].name
    output = session.run(None, {input_name: tensor})[0]

    print(f"\n2. ONNX Runtime verification:")
    print(f"   Input name:   {input_name} {session.get_inputs()[0].shape}")
    print(f"   Output shape: {output.shape}")

    detections = output[0]  # (N, 6) -> [x1, y1, x2, y2, score, class_id]
    hits = []
    for x1, y1, x2, y2, score, cls_id in detections:
        cls_int = int(round(float(cls_id)))
        if score >= 0.40 and cls_int in TARGET_CLASSES:
            # Undo letterbox padding & scale back to original image pixels
            ox1 = (x1 - pad_x) / scale
            oy1 = (y1 - pad_y) / scale
            ox2 = (x2 - pad_x) / scale
            oy2 = (y2 - pad_y) / scale
            hits.append((TARGET_CLASSES[cls_int], float(score), (int(ox1), int(oy1), int(ox2), int(oy2))))

    print(f"   Detected {len(hits)} target objects (conf >= 0.40):")
    for label, conf, box in hits:
        print(f"     - {label:<10} conf={conf:.3f}  box={box}")


if __name__ == "__main__":
    main()