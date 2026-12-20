---
title: '建對照圖紙時VendorId被拒'
date: 2026-12-20
gist: 'SetVendorId("BX3") 擲 ArgumentException，整組回滾'
id: BXT-001
status: ✅
---
# 建對照圖紙時VendorId被拒

## 症狀

v0.4.0 第一次在 Revit 2025.5（Snowdon Towers Sample HVAC.rvt）跑「框選3D 對照圖紙」，Revit 跳出錯誤報告「The vendorId is invalid. Parameter name: vendorId」。last-run 的 `result`＝`error`，堆疊停在 `SchemaBuilder.SetVendorId` ← `GroupMark.GetOrCreateSchema` ← `GroupMark.Write` ← `CompareSheetCommand.Build`。交易回滾，沒有留下半組。

## 原因

`GroupMark` 建 Extensible Storage schema 時呼叫 `SetVendorId("BX3")`（沿用 `.addin` 的 VendorId），Revit 不收這個值。📌 為什麼不收沒有查證（長度或格式規則）；`.addin` 的 VendorId 當時同樣是 "BX3"，外掛載入不受影響（之後專案代號改成 BXT，`.addin` 跟著改）。

## 處置

拿掉 `SetVendorId`：schema 的讀寫權限都是 Public，VendorId 只在權限設為 Vendor 時才需要。📌「Public 時可以不設 VendorId」是依 API 語意判斷，要等 Revit 實跑確認。

## 守著它的是什麼

離線測試與探針的假 Revit 型別都碰不到 `SchemaBuilder`，這條缺陷只有在 Revit 裡跑對照圖紙才會現形。✅ 2026-12-20 用 0.4.2 在 Revit 2025.5 新增一組，P03 的 `schema_found`、`marks_consistent`、`sheet_marked` 都是 true（見 `notes\量測\v042對照圖紙實測.md`）；陽性對照就是 v0.4.0 那次：同樣的操作帶著 `SetVendorId("BX3")` 擲了這個例外。
