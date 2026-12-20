# -*- coding: utf-8 -*-
"""一支指令守住探針。

用法：python -X utf8 tools/check_probes.py   （全綠 rc=0；有紅 rc=1；陽性對照失效 rc=2）

1. probes/dynamo/P<nn>-*.py 每支在 probes/offline/ 都要有 P<nn>-offline-check.py
2. 逐支跑 probes/offline/*-offline-check.py（子行程），rc≠0 就紅
3. tools/make_dyn.py --check 確認 .dyn 同步
4. 內建陽性對照：假探針缺離線檢查、假離線檢查 rc=1，判定函式必須紅，否則 rc=2
"""
import re
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DYN_DIR = ROOT / "probes" / "dynamo"
OFF_DIR = ROOT / "probes" / "offline"
PID = re.compile(r"^(P\d+)-")


def missing_checks(dyn_dir: Path, off_dir: Path):
    """回傳沒有離線檢查的探針編號。"""
    out = []
    for py in sorted(dyn_dir.glob("P*-*.py")):
        m = PID.match(py.name)
        if m and not (off_dir / f"{m.group(1)}-offline-check.py").exists():
            out.append(m.group(1))
    return out


def run(cmd):
    p = subprocess.run(cmd, capture_output=True, cwd=ROOT, timeout=600)
    text = (p.stdout + p.stderr).decode("utf-8", errors="replace")
    return p.returncode, text


def run_checks(off_dir: Path):
    """逐支跑離線檢查，回傳 [(名稱, rc, 輸出)]。"""
    res = []
    for f in sorted(off_dir.glob("*-offline-check.py")):
        rc, text = run([sys.executable, "-X", "utf8", str(f)])
        res.append((f.name, rc, text))
    return res


def self_test():
    """陽性對照：壞的情境判定函式必須紅。"""
    with tempfile.TemporaryDirectory(prefix="bx3-cp-") as t:
        d, o = Path(t) / "dynamo", Path(t) / "offline"
        d.mkdir(); o.mkdir()
        (d / "P99-fake.py").write_text("pass\n", encoding="utf-8")
        (o / "P98-offline-check.py").write_text("import sys; sys.exit(1)\n", encoding="utf-8")
        ok1 = missing_checks(d, o) == ["P99"]
        ok2 = any(rc != 0 for _, rc, _ in run_checks(o))
        (o / "P99-offline-check.py").write_text("pass\n", encoding="utf-8")
        ok3 = missing_checks(d, o) == []  # 補上後要轉綠，確認不是永遠紅
    return ok1 and ok2 and ok3


def main():
    bad = False
    # 目錄搬走或 glob 落空時一支都沒跑也會全綠，所以零支當紅
    n_dyn = len([p for p in DYN_DIR.glob("P*-*.py") if PID.match(p.name)])
    n_off = len(list(OFF_DIR.glob("*-offline-check.py")))
    if n_dyn == 0 or n_off == 0:
        bad = True
        print(f"FAIL 找不到探針或離線檢查（探針 {n_dyn} 支、離線檢查 {n_off} 支）")
    miss = missing_checks(DYN_DIR, OFF_DIR)
    if miss:
        bad = True
        print("FAIL 缺離線檢查：" + ", ".join(miss))
    elif n_dyn:
        print(f"OK   每支探針都有離線檢查（{n_dyn} 支）")
    for name, rc, text in run_checks(OFF_DIR):
        if rc == 0:
            print(f"OK   {name}")
        else:
            bad = True
            print(f"FAIL {name} (rc={rc})")
            print("\n".join(text.splitlines()[-20:]))
    rc, text = run([sys.executable, "-X", "utf8", str(ROOT / "tools" / "make_dyn.py"), "--check"])
    if rc == 0:
        print("OK   make_dyn --check")
    else:
        bad = True
        print(f"FAIL make_dyn --check (rc={rc})")
        print("\n".join(text.splitlines()[-20:]))
    if self_test():
        print("OK   陽性對照")
    else:
        print("FAIL 陽性對照失效：判定函式抓不到壞情境")
        return 2
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
