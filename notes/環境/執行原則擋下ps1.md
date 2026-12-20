---
title: '執行原則擋下ps1'
date: 2026-12-20
gist: '使用者的 PowerShell 預設原則擋 .ps1，Claude 工具環境是 Bypass 測不到'
---
# 執行原則擋下ps1

1. 症狀：使用者在自己的 PowerShell 5.1 跑 `powershell -NoProfile -File tools\Deploy-Bundle.ps1`，得到「因為這個系統上已停用指令碼執行」（`UnauthorizedAccess`）。
2. 為什麼 Claude 先前實跑沒抓到：Claude 的 PowerShell 工具 `Get-ExecutionPolicy -List` 是 `Process＝Bypass`、其餘 `Undefined`，跟使用者終端機不是同一個消費端。
3. 處置：給使用者跑的 `.ps1` 指令一律寫 `powershell -NoProfile -ExecutionPolicy Bypass -File <腳本>`，只對這一次行程有效，不改系統或使用者層的原則。給同事的雙擊入口（v0.4 的 `install\*.bat`）同樣在呼叫 `.ps1` 時帶這個參數。
4. 守著它的是什麼：目前只有 README 的指令寫法；v0.4 做安裝入口時要在乾淨機器上雙擊實跑一次。
