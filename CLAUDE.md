# BoxTo3D（Revit 外掛，代號 BXT）

開工先讀 [`目標路線圖.md`](目標路線圖.md)〈現在卡在哪〉；使用者只說「繼續」就照那裡做。

## 規則

1. 新檔案放哪照 [`docs/檔案結構規範.md`](docs/檔案結構規範.md) 的決策樹走。
2. `src\BoxTo3D\Core\` 的檔不准 `using Autodesk.*`；碰 Revit API 的放 `src\BoxTo3D\` 根層。
3. 建置一律帶年份：`dotnet build src\BoxTo3D -c Release -p:RevitVersion=<年>`；改了碰 API 的程式碼，2022 與 2025 兩個年份都要建過。
4. 純邏輯測試：`dotnet test tests\BoxTo3D.Tests`，交出前要綠。
5. 拖框的 `PickedBox.Min／Max` 是起點與終點，一律經 `PickRect.Normalize` 逐軸排序並擋掉沒拖的點擊。
6. 剖面框座標系只從 `PlanFrame.FromView(view.RightDirection, view.UpDirection)` 取，BasisZ 一律朝上。
7. 高程一律用 `Level.ProjectElevation`，不用 `Elevation`。
8. `GetLevelId` 的特殊值用 `PlanViewRange.Unlimited／LevelAbove／LevelBelow／Current` 比對；不准出現 `IntegerValue`（2026 已移除），要數值走 `RevitConvert.IdValue`。
9. 設剖面框前先 `IsSectionBoxActive = true`；視圖樣板鎖住剖面框時提示並中止，不改使用者的樣板。
10. 新建的 3D 視圖從來源平面複製「階段」。
11. 單位換算只用 `UnitUtils` 與 `UnitTypeId`（`RevitConvert.MmToFt／FtToMm`）。
12. 部署只走 `tools\Deploy-Bundle.ps1`；它寫 `%APPDATA%`，Claude 跑的落在 app 容器裡 Revit 看不到，所以真正部署請使用者在自己的終端機跑，Claude 只用 `-BundlePath <暫存>` 驗產出。
13. 查 Revit 內建行為或讀模型數值用 Dynamo 探針，流程照 `.claude\skills\dynamo-probe\SKILL.md`；改了 `probes\dynamo\*.py` 要跑 `python -X utf8 tools\make_dyn.py`，再跑 `python -X utf8 tools\check_probes.py` 要 rc=0（每支探針都有離線檢查且全過）。
14. 外掛本身在 Revit 裡的測試用 Revit.TestRunner（`D:\Github\Revit---TestRunner`），這台的 Revit 2025 還沒裝它的 addin，要裝先問使用者。
15. 範例模型在 `C:\Program Files\Autodesk\Revit 2025\Samples`，Snowdon Towers 的 HVAC 與 Architectural 要一起複製到暫存資料夾，連結才載得到。
16. 要用 computer-use 操作 Revit 先問使用者；拿到全螢幕控制先把 Claude 視窗最小化，Revit 的選單用助記鍵加方向鍵操作。
17. 改完文件跑 `python -X utf8 tools\check_docs.py`，要 rc=0。
18. 對話框裡每一項設定都要記住上次按確定時的值，下次開啟照原樣帶入（使用者定案）。

## 文件地圖

| 文件 | 只回答 |
|---|---|
| [README.md](README.md) | 怎麼安裝、怎麼用、已知限制、驗到什麼程度 |
| [目標路線圖.md](目標路線圖.md) | 現在卡在哪、接下來做什麼、不做什麼 |
| [docs/檔案結構規範.md](docs/檔案結構規範.md) | 新檔案放哪、命名、什麼不進版控 |
| [notes/index.md](notes/index.md) | 過去的決策、踩坑與量測：先 Grep 內文再開頁 |
