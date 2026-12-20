<#
.SYNOPSIS
把同資料夾的 BoxTo3D.bundle 安裝到目前使用者的 Revit 增益集資料夾（不需管理員權限、不連網）。

.PARAMETER PluginsRoot
安裝到哪個 ApplicationPlugins 資料夾，預設 %APPDATA%\Autodesk\ApplicationPlugins。探針用它指到暫存資料夾。

.PARAMETER SourceBundle
要安裝的 BoxTo3D.bundle，預設是這支腳本旁邊那份。

.PARAMETER RevitProcessName
判斷 Revit 是否執行中用的行程名稱，預設 Revit。探針用它模擬 Revit 開著或關著。
#>
param(
    [string] $PluginsRoot,
    [string] $SourceBundle,
    [string] $RevitProcessName = 'Revit'
)

$ErrorActionPreference = 'Stop'
if (-not $PluginsRoot) { $PluginsRoot = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins' }
if (-not $SourceBundle) { $SourceBundle = Join-Path $PSScriptRoot 'BoxTo3D.bundle' }
$target = Join-Path $PluginsRoot 'BoxTo3D.bundle'

Write-Host ''
Write-Host '=== 安裝 BoxTo3D（框選 3D）==='
Write-Host ''

if (-not (Test-Path (Join-Path $SourceBundle 'PackageContents.xml'))) {
    Write-Host "找不到要安裝的檔案：$SourceBundle" -ForegroundColor Red
    Write-Host '請先把下載的 zip 整個解壓縮，再到解開的資料夾裡雙擊「安裝.bat」。' -ForegroundColor Red
    exit 1
}

if (Get-Process -Name $RevitProcessName -ErrorAction SilentlyContinue) {
    Write-Host 'Revit 正在執行，請先關閉 Revit 再安裝。' -ForegroundColor Red
    Write-Host '（這次沒有複製任何檔案。）'
    exit 2
}

[xml] $pkg = Get-Content -Path (Join-Path $SourceBundle 'PackageContents.xml') -Encoding UTF8
$version = $pkg.ApplicationPackage.AppVersion
$years = @($pkg.ApplicationPackage.Components | ForEach-Object { $_.RuntimeRequirements.SeriesMin -replace '^R', '' })

$hadOld = Test-Path $target
try {
    if ($hadOld) { Remove-Item -Path $target -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $PluginsRoot | Out-Null
    Copy-Item -Path $SourceBundle -Destination $target -Recurse -Force
    # 從網路下載的 zip 解開後每個檔都帶「來自網際網路」標記，Revit 可能因此拒絕載入
    Get-ChildItem -Path $target -Recurse -File | Unblock-File
} catch {
    Write-Host "安裝失敗：$($_.Exception.Message)" -ForegroundColor Red
    Write-Host '如果 Revit 剛關掉，等幾秒再試一次。'
    exit 3
}

if ($hadOld) { Write-Host '已覆蓋舊版。' }
Write-Host "已安裝 BoxTo3D $version" -ForegroundColor Green
Write-Host "安裝位置：$target"
Write-Host "支援的 Revit 版本：$($years -join '、')"
Write-Host ''
Write-Host '接下來：'
Write-Host '  1. 開啟 Revit。'
Write-Host '  2. 跳出「安全性 - 無正負號的增益集」時，按「永遠載入」。'
Write-Host '     （同一版只會問一次，以後換新版會再問一次。）'
Write-Host '  3. Ribbon 上會多一個「蘇打 BIM」頁籤，四顆按鈕在「局部 3D」面板。'
exit 0
