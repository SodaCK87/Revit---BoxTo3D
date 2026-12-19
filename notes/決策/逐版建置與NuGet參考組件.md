---
title: '逐版建置與NuGet參考組件'
date: 2026-12-20
gist: '每個 Revit 年份各建一次，API 參考取自 Nice3point 套件'
status: '採用'
---
# 逐版建置與NuGet參考組件

1. 決定：`dotnet build src\BoxTo3D -c Release -p:RevitVersion=<年>`，每個年份各建一次；2024 以前 `net48`、2025 起 `net8.0-windows`。RevitAPI／RevitAPIUI 用 `Nice3point.Revit.Api.*` 套件的 `<年>.*` 版本，輸出在 `bin\<年>\Release\`、中間檔在 `obj\<年>\`。
2. 為什麼要雙目標：Magic Views 給 2025、2026 的 DLL 是 .NET Framework 4.8 編譯，在 Revit 2025 上不能用。2025 起宿主是 .NET 8（2025.5、2026.5 起 .NET 10，net8 照常載入）。
3. 為什麼用套件：這台只裝 Revit 2025，直接參考安裝目錄就編不出 2022–2024；套件讓各年份的 API 差異（例如 `ElementId.Value` 2024 才有、`IntegerValue` 2026 移除）在編譯期就抓到。代價是第一次建某年份要連網還原。
4. 使用者選的是「逐版組態」；用 `-p:RevitVersion` 屬性而不是 `Release R25` 這種組態名，效果相同，`dotnet` 指令列比較好下，也避開「不帶 R 的預設組態編的是哪一年」的混淆。
5. ✅ 2026-12-20 實測 2022–2026 五個年份都建置成功、0 警告；用到的套件版本：2022.1.80、2023.1.90、2024.3.60、2025.4.60、2026.4.10。
6. 踩到的坑：各年份的 `obj\<年>\` 都在專案資料夾底下，SDK 只排除「這次」的中間目錄，別的年份產生的 `AssemblyInfo.cs` 會被當原始碼重複編進來（CS0579）。`BoxTo3D.csproj` 的 `DefaultItemExcludes` 加了 `obj\**;bin\**`；`BaseIntermediateOutputPath` 必須在 SDK 匯入前定，所以放在 `src\BoxTo3D\Directory.Build.props`。

## 沒選的做法

1. 單專案雙目標（net48 對 2022 API 編一份給 2022–2024）：2023、2024 改名的 API 只會在執行期擲 `MissingMethodException`。
2. 只參考本機 Revit 2025 安裝目錄：免連網，但這台編不出 2022–2024。

## 守著它的是什麼

逐年建置一次（`tools\Deploy-Bundle.ps1 -RevitVersion 2022,2023,2024,2025,2026` 會逐一建，任一年失敗就中止）。還沒有自動化的逐年建置檢查。
