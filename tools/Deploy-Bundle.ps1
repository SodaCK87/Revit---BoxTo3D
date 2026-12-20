<#
.SYNOPSIS
建置指定的 Revit 版本，部署成每使用者的 BoxTo3D.bundle。

.DESCRIPTION
部署位置是 %APPDATA%\Autodesk\ApplicationPlugins\BoxTo3D.bundle，PackageContents.xml 依這次建置的版本產生，
每個版本一個 Components 區塊且 SeriesMin 等於 SeriesMax。順手刪掉平鋪部署的 Addins\<年>\BoxTo3D.addin，
避免同一個 AddInId 註冊兩次。Revit 執行中會鎖住 DLL，所以偵測到 Revit 就中止。
CurrentUser\My 有程式碼簽章憑證時自動簽署並讀回確認；沒有就照實提示，Revit 啟動時會問要不要載入未簽署的增益集。

.PARAMETER RevitVersion
要建置並部署的 Revit 年份，可給多個，預設 2025。

.PARAMETER BundlePath
bundle 資料夾的位置，預設是每使用者的 ApplicationPlugins。給別的路徑只用來檢查產出，不會被 Revit 載入。

.EXAMPLE
powershell -NoProfile -File tools\Deploy-Bundle.ps1 -RevitVersion 2025
#>
param(
    [string[]] $RevitVersion = @('2025'),
    [string] $BundlePath
)

$ErrorActionPreference = 'Stop'
# powershell -File 不會把 2024,2025 拆成陣列，整串當一個字串傳進來，所以自己拆
$RevitVersion = @($RevitVersion -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
foreach ($y in $RevitVersion) {
    if ($y -notmatch '^20\d\d$') { Write-Host "RevitVersion 要是四位數年份，收到：$y" -ForegroundColor Red; exit 1 }
}
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'src\BoxTo3D\BoxTo3D.csproj'
$bundle = $BundlePath
if (-not $bundle) { $bundle = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\BoxTo3D.bundle' }
$isRealTarget = -not $BundlePath

# 只有真的部署位置會被 Revit 鎖住；-BundlePath 指到別處（打包、驗產出）時 Revit 開著也能跑
if ($isRealTarget -and (Get-Process -Name Revit -ErrorAction SilentlyContinue)) {
    Write-Host '偵測到 Revit 正在執行，它會鎖住 BoxTo3D.dll。請先關閉 Revit 再部署。' -ForegroundColor Red
    exit 1
}

[xml] $csproj = Get-Content -Path $project -Encoding UTF8
$appVersion = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version

$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert -ErrorAction SilentlyContinue |
    Where-Object { $_.NotAfter -gt (Get-Date) } | Select-Object -First 1

if (Test-Path $bundle) { Remove-Item -Path $bundle -Recurse -Force }
$components = @()

foreach ($year in $RevitVersion) {
    Write-Host "建置 Revit $year ..."
    $ErrorActionPreference = 'Continue'
    & dotnet build $project -c Release "-p:RevitVersion=$year" -nologo -v q
    $rc = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($rc -ne 0) { Write-Host "Revit $year 建置失敗（rc=$rc）。" -ForegroundColor Red; exit 1 }

    $out = Join-Path $repo "src\BoxTo3D\bin\$year\Release"
    $dest = Join-Path $bundle "Contents\$year"
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    Copy-Item -Path (Join-Path $out 'BoxTo3D.dll'), (Join-Path $out 'BoxTo3D.pdb'), (Join-Path $out 'BoxTo3D.addin') -Destination $dest

    $dll = Join-Path $dest 'BoxTo3D.dll'
    if ($cert) {
        Set-AuthenticodeSignature -FilePath $dll -Certificate $cert | Out-Null
        $status = (Get-AuthenticodeSignature -FilePath $dll).Status
        if ($status -ne 'Valid') { Write-Host "簽署後讀回的狀態是 $status，不是 Valid。" -ForegroundColor Red; exit 1 }
    }

    $flat = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$year\BoxTo3D.addin"
    if ($isRealTarget -and (Test-Path $flat)) { Remove-Item -Path $flat -Force; Write-Host "已刪除平鋪部署：$flat" }

    $components += @"
  <Components Description="Revit $year">
    <RuntimeRequirements OS="Win64" Platform="Revit" SeriesMin="R$year" SeriesMax="R$year" />
    <ComponentEntry AppName="BoxTo3D" ModuleName="./Contents/$year/BoxTo3D.addin" AppDescription="框選 3D" LoadOnRevitStartup="True" />
  </Components>
"@
}

$xml = @"
<?xml version="1.0" encoding="utf-8"?>
<ApplicationPackage SchemaVersion="1.0" AutodeskProduct="Revit" ProductType="Application" Name="BoxTo3D" AppVersion="$appVersion" ProductCode="{3B0F6E2A-8C41-4D7E-A5B9-1F2C6D8E4A73}" UpgradeCodes="{C7A2E915-4B6D-4F38-9E1A-5D0B3C7F2E86}">
  <CompanyDetails Name="BXT" />
$($components -join "`r`n")
</ApplicationPackage>
"@
[IO.File]::WriteAllText((Join-Path $bundle 'PackageContents.xml'), $xml, [Text.UTF8Encoding]::new($false))

Write-Host "已部署 BoxTo3D $appVersion（Revit $($RevitVersion -join '、')）到 $bundle" -ForegroundColor Green
if (-not $cert) {
    Write-Host '沒有程式碼簽章憑證，DLL 未簽署：開 Revit 時會跳「安全性 - 無正負號的增益集」，請按「載入一次」。' -ForegroundColor Yellow
}
