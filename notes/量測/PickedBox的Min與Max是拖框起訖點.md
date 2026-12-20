---
title: 'PickedBox的Min與Max是拖框起訖點'
date: 2026-12-20
gist: 'Revit 2025.5 實測 Min.Y 大於 Max.Y，要逐軸排序'
---
# PickedBox的Min與Max是拖框起訖點

✅ Revit 2025.5，Snowdon Towers Sample HVAC.rvt 的 L3 樓板平面（未旋轉），外掛第一次實跑的 `last-run.json`：

| 欄位 | 值（mm） |
|---|---|
| `picked_min_mm` | (-31412.2, 13998.3, 5740.4) |
| `picked_max_mm` | (-25412.0, 8517.4, 5740.4) |

Min.Y（13998.3）大於 Max.Y（8517.4），所以 `Selection.PickBox` 回的 Min／Max 不是排好序的角點，是拖框的起點與終點，`PickRect.Normalize` 逐軸排序是必要的。Z 落在平面所屬樓層 L3 的高程（5740.4）。

後續補量（見 [v0.2補驗四種情況](v02補驗四種情況.md)）：只點一下不拖時 `PickBox` 不等第二下、直接回 Min＝Max，由 `PickRect.Normalize` 擋掉；平面旋轉 30° 時 Min／Max 仍是世界座標。
