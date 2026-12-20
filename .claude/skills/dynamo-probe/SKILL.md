---
name: dynamo-probe
description: 要查 Revit 內建行為或讀模型數值（剖面框、視圖範圍、樓層高程）、或驗外掛在 Revit 裡的結果時，照這支寫 Dynamo 探針、請使用者用 Dynamo Player 執行、再讀 JSON。觸發詞：探針、Dynamo、.dyn、Dynamo Player、probes。
---

# Dynamo 探針

1. 在 `probes\dynamo\` 新增 `P<兩位流水號>-<英文小寫連字號題名>.py`，編號取現有最大號＋1、不重用。只寫一個 Python 節點的程式碼（CPython3 引擎）：
   1. 開頭 `clr.AddReference('RevitAPI')`、`clr.AddReference('RevitServices')`，文件取 `DocumentManager.Instance.CurrentDBDocument`。
   2. 輸出路徑寫 `os.path.join('__OUT_DIR__', '<探針名>.json')`，`__OUT_DIR__` 由產生器換成 repo 的 `probes/out`。
   3. 整段包 `try/except`，例外寫進 JSON 的 `error`（`traceback.format_exc()`），不管成敗都寫檔。
   4. Dynamo 3.3 的 CPython3 把 .NET enum 轉成 Python int：沒有 `ToString()`、`str()` 給數字，要名稱就跟成員比（`v.ViewType == ViewType.FloorPlan`）。
   5. 驗收要讀的值先讀先寫進 `result`，讀別的東西出錯時才不會一起丟掉。
   6. 長度一律換成 mm 寫出（`UnitUtils.ConvertFromInternalUnits(x, UnitTypeId.Millimeters)`），並把預期值與 `checks` 一起寫進 JSON，讀的時候一眼看對不對。
2. `python -X utf8 tools\make_dyn.py` 產 `.dyn`，再跑 `--check` 確認 rc=0。不手改 `.dyn`。
3. 交給使用者之前先離線執行一次：照 `probes\offline\P02-offline-check.py` 的寫法用假 Revit 型別跑探針，正確情境要過、故意弄壞的情境要紅。Dynamo 裡才爆的錯，要使用者多跑一輪才看得到。新探針一定要配一支離線檢查，`tools\check_probes.py` 缺一支就紅。
4. 請使用者執行：Revit 開好要量的模型與視圖 → 管理 > Dynamo Player → 資料夾選 `probes\dynamo` → 按探針的執行鈕。他說跑完再讀 `probes\out\<探針名>.json`。
5. JSON 沒有更新（檔案時間沒變）先問使用者 Player 有沒有報錯；有 `error` 就照 traceback 修 `.py` 重產。
6. 要讀外掛最近一次執行的內部數值，讀 `%LOCALAPPDATA%\BoxTo3D\last-run.json`。
