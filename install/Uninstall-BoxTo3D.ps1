<#
.SYNOPSIS
移除目前使用者安裝的 BoxTo3D.bundle，不動使用者的記憶檔。

.PARAMETER PluginsRoot
從哪個 ApplicationPlugins 資料夾移除，預設 %APPDATA%\Autodesk\ApplicationPlugins。探針用它指到暫存資料夾。

.PARAMETER RevitProcessName
判斷 Revit 是否執行中用的行程名稱，預設 Revit。探針用它模擬 Revit 開著或關著。
#>
param(
    [string] $PluginsRoot,
    [string] $RevitProcessName = 'Revit'
)

$ErrorActionPreference = 'Stop'
if (-not $PluginsRoot) { $PluginsRoot = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins' }
$target = Join-Path $PluginsRoot 'BoxTo3D.bundle'
$userData = Join-Path $env:APPDATA 'BoxTo3D'

Write-Host ''
Write-Host '=== 移除 BoxTo3D（框選 3D）==='
Write-Host ''

if (Get-Process -Name $RevitProcessName -ErrorAction SilentlyContinue) {
    Write-Host 'Revit 正在執行，請先關閉 Revit 再移除。' -ForegroundColor Red
    Write-Host '（這次沒有刪除任何檔案。）'
    exit 2
}

if (-not (Test-Path $target)) {
    Write-Host "沒有安裝 BoxTo3D（找不到 $target），不用移除。"
    exit 0
}

try {
    Remove-Item -Path $target -Recurse -Force
} catch {
    Write-Host "移除失敗：$($_.Exception.Message)" -ForegroundColor Red
    Write-Host '如果 Revit 剛關掉，等幾秒再試一次。'
    exit 3
}

Write-Host '已移除 BoxTo3D。' -ForegroundColor Green
Write-Host "你上次選的設定還留在 $userData ，重新安裝會沿用；不需要的話可以自己刪掉這個資料夾。"
exit 0
