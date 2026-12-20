---
title: '對話框用WinForms'
date: 2026-12-20
gist: '樓層區間對話框用 WinForms 純程式碼建，避開 Revit 對 WPF 的樣式注入'
status: '採用'
---
# 對話框用WinForms

1. 決定：v0.3 樓層區間的輸入介面是「每次按指令先跳小對話框」（使用者選的，沒選 Ribbon 上的下拉清單），對話框用 WinForms、純程式碼建控制項，放 `src\BoxTo3D\Ui\LevelRangeDialog.cs`，不 `using Autodesk.*`，測試專案以 `Link` 編進去，不開 Revit 就能驗預設值、停用邏輯、版面重疊與截字。
2. 為什麼不用 WPF：Revit 會對外掛的 WPF 內容注入樣式（淺底白字），`ComboBox`、`Button` 要換掉整個 `ControlTemplate` 才擋得住；WinForms 不受這個機制影響。XAML 的 pack URI 與資源鍵也是載入時才解析，錯了在 Revit 裡才爆。
3. 結束樓層低於起始樓層時確定鈕停用並在對話框內提示，不自動對調：自動對調會悄悄改掉使用者剛選的值。起訖同一層允許，範圍是該層到它的上一層。
4. 上次的值存 `%APPDATA%\BoxTo3D\level-range.txt`（`start_level`、`end_level`、`offset_cm` 三行 key=value）。記的樓層名稱在目前模型找不到時，那一端改用目前平面的所屬樓層。
5. 結束樓層已是最高層時，上緣用最高樓層＋10 m、不加外擴，紀錄標 `unlimited_fallback`，與視圖範圍模式的無限制替代值一致。

## 沒選的做法

1. Ribbon 上放起訖樓層下拉清單與外擴文字框：按快捷鍵就能直接拖框，但清單要跟著切換文件與樓層增減重新整理，容易跟模型不同步。
2. WPF 對話框：要逐型別防注入樣式，`ComboBox` 的樣板最難換。

## 守著它的是什麼

`tests\BoxTo3D.Tests\LevelRangeDialogTests.cs`（陽性對照：讓 `IsValid` 永遠 true，「結束低於起始」那條變紅）與 `LevelRangeTests.cs`（陽性對照：上緣改用結束樓層本身，3 條變紅）。Revit 裡的實際顯示（DPI 放大、停用色、Owner）還沒驗。
