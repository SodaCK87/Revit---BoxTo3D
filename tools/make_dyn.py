# -*- coding: utf-8 -*-
"""把 probes/dynamo/<探針>.py 包成同名 .dyn（只有一個 Python Script 節點），給 Revit 的 Dynamo Player 執行。

用法：
    python -X utf8 tools/make_dyn.py           # 重產全部 .dyn
    python -X utf8 tools/make_dyn.py --check   # 只比對，.dyn 與 .py 不同步就 rc=1

.py 裡的 __OUT_DIR__ 換成這份 repo 的 probes/out 絕對路徑（正斜線），所以 repo 搬家後要重產。
節點與檔案的 Id 由探針名推出（uuid5），重產結果逐位元組相同，git diff 才看得出真正的改動。
"""
import argparse
import json
import sys
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PROBE_DIR = ROOT / "probes" / "dynamo"
OUT_DIR = (ROOT / "probes" / "out").as_posix()
NS = uuid.UUID("6d1f0c8e-3b7a-4c55-9e0b-2b1d7c4f9a10")
DYNAMO_VERSION = "3.3.0"  # Revit 2025.5 內建的 Dynamo 版本（%APPDATA%\Dynamo\Dynamo Revit\3.3）


def gid(*parts):
    return uuid.uuid5(NS, "/".join(parts)).hex


def build(py: Path) -> str:
    name = py.stem
    code = py.read_text(encoding="utf-8").replace("__OUT_DIR__", OUT_DIR)
    node_id = gid(name, "node")
    graph = {
        "Uuid": str(uuid.uuid5(NS, name)),
        "IsCustomNode": False,
        "Description": f"BoxTo3D 探針 {name}：結果寫到 probes/out/{name}.json",
        "Name": name,
        "ElementResolver": {"ResolutionMap": {}},
        "Inputs": [],
        "Outputs": [],
        "Nodes": [{
            "ConcreteType": "PythonNodeModels.PythonNode, PythonNodeModels",
            "Code": code,
            "Engine": "CPython3",
            "EngineName": "CPython3",
            "VariableInputPorts": True,
            "Id": node_id,
            "NodeType": "PythonScriptNode",
            "Inputs": [],
            "Outputs": [{
                "Id": gid(name, "out"),
                "Name": "OUT",
                "Description": "Result of the python script",
                "UsingDefaultValue": False,
                "Level": 2,
                "UseLevels": False,
                "KeepListStructure": False,
            }],
            "Replication": "Disabled",
            "Description": "Runs an embedded Python script.",
        }],
        "Connectors": [],
        "Dependencies": [],
        "NodeLibraryDependencies": [],
        "Thumbnail": "",
        "GraphDocumentationURL": None,
        "ExtensionWorkspaceData": [],
        "Author": "BoxTo3D",
        "Linting": {"activeLinter": "None", "activeLinterId": "7b75fb44-43fd-4631-a878-29f4d5d8399a",
                    "warningCount": 0, "errorCount": 0},
        "Bindings": [],
        "View": {
            "Dynamo": {"ScaleFactor": 1.0, "HasRunWithoutCrash": True, "IsVisibleInDynamoLibrary": True,
                       "Version": DYNAMO_VERSION, "RunType": "Manual", "RunPeriod": "1000"},
            "Camera": {"Name": "_Background Preview", "EyeX": -17.0, "EyeY": 24.0, "EyeZ": 50.0,
                       "LookX": 12.0, "LookY": -13.0, "LookZ": -58.0, "UpX": 0.0, "UpY": 1.0, "UpZ": 0.0},
            "ConnectorPins": [],
            "NodeViews": [{"Id": node_id, "Name": name, "IsSetAsInput": False, "IsSetAsOutput": True,
                           "Excluded": False, "ShowGeometry": True, "X": 0.0, "Y": 0.0}],
            "Annotations": [],
            "X": 0.0, "Y": 0.0, "Zoom": 1.0,
        },
    }
    return json.dumps(graph, ensure_ascii=False, indent=2) + "\n"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--check", action="store_true")
    args = ap.parse_args()
    stale = []
    sources = sorted(PROBE_DIR.glob("*.py"))
    for py in sources:
        dyn = py.with_suffix(".dyn")
        data = build(py).encode("utf-8")
        if args.check:
            # 這台 git 的 core.autocrlf=true，檢出的 .dyn 會是 CRLF，比對前先統一換行
            if not dyn.exists() or dyn.read_bytes().replace(b"\r\n", b"\n") != data:
                stale.append(dyn.name)
        else:
            dyn.write_bytes(data)
            print(f"wrote {dyn.relative_to(ROOT)}")
    orphans = [d.name for d in PROBE_DIR.glob("*.dyn") if not d.with_suffix(".py").exists()]
    if orphans:
        print("沒有對應 .py 的 .dyn：" + ", ".join(orphans))
    if stale:
        print(".dyn 與 .py 不同步，跑 python -X utf8 tools/make_dyn.py 重產：" + ", ".join(stale))
    if args.check:
        print(f"檢查 {len(sources)} 支探針")
    return 1 if (stale or orphans) else 0


if __name__ == "__main__":
    sys.exit(main())
