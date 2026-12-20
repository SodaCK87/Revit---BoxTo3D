<#
.SYNOPSIS
逐年建置 Revit 2022–2026，組成給同事的安裝包資料夾與 zip 檔。

.DESCRIPTION
bundle 由 Deploy-Bundle.ps1 -BundlePath 組（同一套組法，不另寫一份）。再放進 install\ 的安裝、移除腳本與使用說明，
產出 <OutputDir>\BoxTo3D-<版號>\ 與 <OutputDir>\BoxTo3D-<版號>.zip。版號讀 src\BoxTo3D\BoxTo3D.csproj 的 Version。
Revit 開著也能跑：只寫輸出資料夾，不碰 %APPDATA%。

.PARAMETER OutputDir
產出放哪，預設 repo 的 dist\（不進版控）。

.PARAMETER RevitVersion
要包進去的年份，預設 2022 到 2026。

.EXAMPLE
powershell -NoProfile -File tools\Build-Package.ps1
#>
param(
    [string] $OutputDir,
    [string[]] $RevitVersion = @('2022', '2023', '2024', '2025', '2026')
)

$ErrorActionPreference = 'Stop'
$RevitVersion = @($RevitVersion -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$repo = Split-Path -Parent $PSScriptRoot
if (-not $OutputDir) { $OutputDir = Join-Path $repo 'dist' }
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$OutputDir = (Resolve-Path $OutputDir).Path

[xml] $csproj = Get-Content -Path (Join-Path $repo 'src\BoxTo3D\BoxTo3D.csproj') -Encoding UTF8
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$name = "BoxTo3D-$version"
$pkgDir = Join-Path $OutputDir $name
$zip = Join-Path $OutputDir "$name.zip"
if (Test-Path $pkgDir) { Remove-Item -Path $pkgDir -Recurse -Force }
if (Test-Path $zip) { Remove-Item -Path $zip -Force }
New-Item -ItemType Directory -Force -Path $pkgDir | Out-Null

$ErrorActionPreference = 'Continue'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'Deploy-Bundle.ps1') `
    -RevitVersion ($RevitVersion -join ',') -BundlePath (Join-Path $pkgDir 'BoxTo3D.bundle')
$rc = $LASTEXITCODE
$ErrorActionPreference = 'Stop'
if ($rc -ne 0) { Write-Host "組 bundle 失敗（rc=$rc）。" -ForegroundColor Red; exit 1 }

$install = Join-Path $repo 'install'
foreach ($f in Get-ChildItem -Path $install -File) {
    $dest = Join-Path $pkgDir $f.Name
    if ($f.Extension -eq '.bat') {
        # Write／Edit 寫出的是 LF；cmd 的原生格式是 CRLF，打包時釘死
        $t = [IO.File]::ReadAllText($f.FullName) -replace "`r?`n", "`r`n"
        [IO.File]::WriteAllText($dest, $t, [Text.Encoding]::ASCII)
    } else {
        Copy-Item -Path $f.FullName -Destination $dest
    }
}

# PS 5.1 底下 Compress-Archive 與 ZipFile.CreateFromDirectory 都寫出反斜線路徑（Test-Package.ps1 量過），逐檔自己寫正斜線
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$fs = [IO.File]::Open($zip, [IO.FileMode]::CreateNew)
$za = New-Object IO.Compression.ZipArchive($fs, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem -Path $pkgDir -Recurse -File) {
        $entry = "$name/" + $f.FullName.Substring($pkgDir.Length + 1).Replace('\', '/')
        [void] [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($za, $f.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $za.Dispose(); $fs.Dispose() }

$sizeKb = [math]::Round((Get-Item $zip).Length / 1KB, 1)
Write-Host ''
Write-Host "安裝包：$pkgDir" -ForegroundColor Green
Write-Host "zip 檔：$zip（$sizeKb KB）" -ForegroundColor Green
exit 0
