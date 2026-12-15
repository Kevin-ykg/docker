"""导出入门检测模型，或校验指定的白墨 ONNX，并记录 Python 推理参考。"""
import json
import os
import shutil
import sys
from pathlib import Path
from time import perf_counter

LAB = Path(__file__).resolve().parents[1]
PROJECT = LAB.parent
sys.path.insert(0, str(PROJECT))
os.environ.update(YOLO_CONFIG_DIR=str(LAB / "build" / "settings"), YOLO_AUTOINSTALL="false")
import onnx
from ultralytics import ASSETS, YOLO

folder = LAB / "models"
folder.mkdir(exist_ok=True)
demo = folder / "demo.pt"
weights = PROJECT / "yolo26n.pt"
if not weights.exists():
    # 独立检出时使用公开权重，下载和导出都限定在本项目的模型目录。
    os.chdir(folder)
    weights = Path("yolo26n.pt")
    if not weights.exists():
        YOLO(str(weights))
shutil.copyfile(weights, demo)
source = folder / "bus.jpg"
shutil.copyfile(ASSETS / "bus.jpg", source)
model = YOLO(str(demo))
exported = model.export(format="onnx", imgsz=640, batch=1, dynamic=False, simplify=False, device="cpu", nms=None)
reference = {}
for name, path in (("demo", exported), ("ink", folder / "ink.onnx")):
    if name == "ink" and not path.exists():
        continue
    graph = onnx.load(str(path))
    onnx.checker.check_model(graph)
    outputs = {v.name: [d.dim_value or d.dim_param for d in v.type.tensor_type.shape.dim] for v in graph.graph.output}
    print(name, outputs)
    if name == "demo" and outputs != {"output0": [1, 84, 8400]}:
        raise ValueError(f"C++ 需要 [1,84,8400] 的检测头，实际为 {outputs}")
    reference[name] = outputs
results = []
for _ in range(4):
    start = perf_counter()
    result = model.predict(source, imgsz=640, rect=False, device="cpu", conf=0.25, iou=0.45, verbose=False)[0]
    results.append({"ms": (perf_counter() - start) * 1000, "speed": result.speed, "boxes": result.boxes.data.tolist()})
reference["bus"] = results
reference["classes"] = list(model.names.values())
(LAB / "results").mkdir(exist_ok=True)
(LAB / "results/python.json").write_text(json.dumps(reference, indent=2), encoding="utf-8")
print("ONNX OK", len(results[-1]["boxes"]), "detections")
