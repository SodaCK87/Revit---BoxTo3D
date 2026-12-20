<#
.SYNOPSIS
無頭驗證 Build-Package.ps1 的產出與安裝、移除流程，全部在暫存資料夾裡做，不碰 %APPDATA%。

.DESCRIPTION
四組檢查：zip 內容、檔案編碼、安裝與移除流程（含 Zone.Identifier 清除、覆蓋、Revit 執行中的分支）、用 cmd 真的跑 bat。
每組再拿故意弄壞的副本跑一次，要變紅才算探針有咬住（陽性對照）。
「Revit 執行中」用 -RevitProcessName 注入：指到這支探針自己的行程名＝模擬開著，指到不存在的名字＝模擬關著，
所以這台 Revit 實際開著或關著都跑得過。全綠 exit 0，任何一項不符 exit 1。

.PARAMETER Zip
要驗的 zip 檔，預設 dist\BoxTo3D-<csproj 版號>.zip。
#>
param([string] $Zip)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
[xml] $csproj = Get-Content -Path (Join-Path $repo 'src\BoxTo3D\BoxTo3D.csproj') -Encoding UTF8
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $Zip) { $Zip = Join-Path $repo "dist\BoxTo3D-$version.zip" }
$Years = @('2022', '2023', '2024', '2025', '2026')
$Top = "BoxTo3D-$version"
$NoRevit = 'BxtProbeNoSuchProcess'
$FakeRevit = (Get-Process -Id $PID).ProcessName

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$work = Join-Path $env:TEMP ("bxt-pkg-probe-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $work | Out-Null

function Expand-PackageZip([string] $zipPath, [string] $into) {
    [IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $into)
    return (Join-Path $into $Top)
}

function New-PackageZip([string] $pkgDir, [string] $zipPath) {
    # 與 Build-Package.ps1 同樣逐檔寫正斜線，讓弄壞的副本只差在被弄壞的那一處
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    $fs = [IO.File]::Open($zipPath, [IO.FileMode]::CreateNew)
    $za = New-Object IO.Compression.ZipArchive($fs, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($f in Get-ChildItem -Path $pkgDir -Recurse -File) {
            $entry = "$Top/" + $f.FullName.Substring($pkgDir.Length + 1).Replace('\', '/')
            [void] [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($za, $f.FullName, $entry, [IO.Compression.CompressionLevel]::Fastest)
        }
    } finally { $za.Dispose(); $fs.Dispose() }
}

# ---- 1. zip 內容 ----
function Test-ZipContent([string] $zipPath) {
    $bad = @()
    $z = [IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $names = @($z.Entries | ForEach-Object { $_.FullName })
        if (@($names | Where-Object { $_ -match '\\' }).Count) { $bad += 'zip 內有反斜線路徑' }
        foreach ($f in '安裝.bat', '移除.bat', '使用說明.txt', 'Install-BoxTo3D.ps1', 'Uninstall-BoxTo3D.ps1', 'BoxTo3D.bundle/PackageContents.xml') {
            if ($names -notcontains "$Top/$f") { $bad += "缺 $f" }
        }
        foreach ($y in $Years) {
            foreach ($f in 'BoxTo3D.dll', 'BoxTo3D.addin') {
                if ($names -notcontains "$Top/BoxTo3D.bundle/Contents/$y/$f") { $bad += "缺 Contents/$y/$f" }
            }
        }
        $e = $z.GetEntry("$Top/BoxTo3D.bundle/PackageContents.xml")
        if ($e) {
            $r = New-Object IO.StreamReader($e.Open(), [Text.Encoding]::UTF8)
            [xml] $pkg = $r.ReadToEnd(); $r.Close()
            $comps = @($pkg.ApplicationPackage.Components)
            if ($comps.Count -ne $Years.Count) { $bad += "Components 有 $($comps.Count) 個，應為 $($Years.Count)" }
            foreach ($c in $comps) {
                $rr = $c.RuntimeRequirements
                if ($rr.SeriesMin -ne $rr.SeriesMax) { $bad += "$($c.Description) 的 SeriesMin≠SeriesMax" }
                $mod = $c.ComponentEntry.ModuleName -replace '^\./', ''
                if ($names -notcontains "$Top/BoxTo3D.bundle/$mod") { $bad += "ModuleName 指到不存在的 $mod" }
            }
            $got = @($comps | ForEach-Object { $_.RuntimeRequirements.SeriesMin }) -join ','
            $want = @($Years | ForEach-Object { "R$_" }) -join ','
            if ($got -ne $want) { $bad += "年份是 $got，應為 $want" }
            if ($pkg.ApplicationPackage.AppVersion -ne $version) { $bad += "AppVersion 不是 $version" }
        }
    } finally { $z.Dispose() }
    return ,@($bad)
}

# 檔案總管（同事真正打開 zip 的程式）看到的中文檔名
function Test-ZipInExplorer([string] $zipPath) {
    $bad = @()
    try {
        $shell = New-Object -ComObject Shell.Application
        $ns = $shell.NameSpace((Resolve-Path $zipPath).Path)
        $topItem = @($ns.Items() | Where-Object { $_.Name -eq $Top })
        if (-not $topItem.Count) { $bad += "檔案總管看不到 $Top 資料夾" }
        else {
            $inner = @($topItem[0].GetFolder.Items() | ForEach-Object { $_.Name })
            foreach ($f in '安裝.bat', '移除.bat', '使用說明.txt') {
                # 檔案總管可能隱藏副檔名，比對主檔名
                $stem = [IO.Path]::GetFileNameWithoutExtension($f)
                if (-not @($inner | Where-Object { $_ -eq $f -or $_ -eq $stem }).Count) { $bad += "檔案總管看不到 $f（看到：$($inner -join '、')）" }
            }
        }
    } catch { $bad += "Shell.Application 打不開 zip：$($_.Exception.Message)" }
    return ,@($bad)
}

# ---- 2. 編碼 ----
function Test-Encoding([string] $pkgDir) {
    $bad = @()
    foreach ($f in Get-ChildItem -Path $pkgDir -Filter *.bat -File) {
        $b = [IO.File]::ReadAllBytes($f.FullName)
        if (@($b | Where-Object { $_ -ge 0x80 }).Count) { $bad += "$($f.Name) 內容有非 ASCII 位元組" }
        for ($i = 0; $i -lt $b.Length; $i++) {
            if ($b[$i] -eq 10 -and ($i -eq 0 -or $b[$i - 1] -ne 13)) { $bad += "$($f.Name) 有 LF 換行（應為 CRLF）"; break }
        }
    }
    foreach ($f in Get-ChildItem -Path $pkgDir -Filter *.ps1 -File) {
        $b = [IO.File]::ReadAllBytes($f.FullName)
        if ($b.Length -lt 3 -or $b[0] -ne 0xEF -or $b[1] -ne 0xBB -or $b[2] -ne 0xBF) { $bad += "$($f.Name) 沒有 UTF-8 BOM" }
    }
    if (@(Get-ChildItem -Path $pkgDir -Filter *.bat -File).Count -ne 2) { $bad += 'bat 不是兩支' }
    return ,@($bad)
}

function Invoke-Ps([string] $ps1, [string[]] $argList) {
    $ErrorActionPreference = 'Continue'
    $out = & powershell -NoProfile -ExecutionPolicy Bypass -File $ps1 @argList 2>&1 | Out-String
    $script:LastRc = $LASTEXITCODE
    return $out
}

function Test-HasZone([string] $path) {
    return [bool](Get-Item -Path $path -Stream Zone.Identifier -ErrorAction SilentlyContinue)
}

# ---- 3. 安裝、移除流程（直接叫 ps1）----
function Test-InstallFlow([string] $pkgDir, [string] $root) {
    $bad = @()
    $inst = Join-Path $pkgDir 'Install-BoxTo3D.ps1'
    $uninst = Join-Path $pkgDir 'Uninstall-BoxTo3D.ps1'
    $src = Join-Path $pkgDir 'BoxTo3D.bundle'
    $target = Join-Path $root 'BoxTo3D.bundle'
    $zoned = Join-Path $src 'Contents\2022\BoxTo3D.dll'
    Set-Content -Path $zoned -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3"
    if (-not (Test-HasZone $zoned)) { return ,@('量法：來源 DLL 加不上 Zone.Identifier') }

    # Revit 開著：不准複製
    $o = Invoke-Ps $inst @('-PluginsRoot', $root, '-RevitProcessName', $FakeRevit)
    if ($LastRc -eq 0) { $bad += "Revit 執行中時安裝回 rc=0" }
    if (Test-Path $target) { $bad += 'Revit 執行中時仍複製了 bundle' }
    if ($o -notmatch '請先關閉 Revit') { $bad += 'Revit 執行中時沒提示關閉 Revit' }

    # 正常安裝
    $o = Invoke-Ps $inst @('-PluginsRoot', $root, '-RevitProcessName', $NoRevit)
    if ($LastRc -ne 0) { $bad += "安裝 rc=$LastRc：$o" }
    $srcFiles = @(Get-ChildItem -Path $src -Recurse -File | ForEach-Object { $_.FullName.Substring($src.Length) })
    $dstFiles = @(Get-ChildItem -Path $target -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName.Substring($target.Length) })
    if (Compare-Object $srcFiles $dstFiles) { $bad += "安裝後檔案清單不符（來源 $($srcFiles.Count)、目標 $($dstFiles.Count)）" }
    if (Test-HasZone (Join-Path $target 'Contents\2022\BoxTo3D.dll')) { $bad += '安裝後 DLL 仍帶 Zone.Identifier（沒解除封鎖）' }
    if ($o -notmatch "已安裝 BoxTo3D $([regex]::Escape($version))") { $bad += '安裝訊息沒寫版號' }
    if ($o -notmatch '永遠載入') { $bad += '安裝訊息沒提「永遠載入」' }

    # 覆蓋安裝：舊檔要被清掉
    $stale = Join-Path $target 'stale.txt'
    Set-Content -Path $stale -Value 'old'
    $o = Invoke-Ps $inst @('-PluginsRoot', $root, '-RevitProcessName', $NoRevit)
    if ($LastRc -ne 0) { $bad += "覆蓋安裝 rc=$LastRc" }
    if (Test-Path $stale) { $bad += '覆蓋安裝後舊版殘檔還在' }
    if ($o -notmatch '已覆蓋舊版') { $bad += '覆蓋安裝沒說已覆蓋舊版' }

    # Revit 開著：不准刪
    $o = Invoke-Ps $uninst @('-PluginsRoot', $root, '-RevitProcessName', $FakeRevit)
    if ($LastRc -eq 0) { $bad += 'Revit 執行中時移除回 rc=0' }
    if (-not (Test-Path $target)) { $bad += 'Revit 執行中時仍刪了 bundle' }

    # 移除、再移除一次
    $o = Invoke-Ps $uninst @('-PluginsRoot', $root, '-RevitProcessName', $NoRevit)
    if ($LastRc -ne 0) { $bad += "移除 rc=$LastRc" }
    if (Test-Path $target) { $bad += '移除後 bundle 還在' }
    if ($o -notmatch 'BoxTo3D') { $bad += '移除訊息沒提記憶檔位置' }
    $o = Invoke-Ps $uninst @('-PluginsRoot', $root, '-RevitProcessName', $NoRevit)
    if ($LastRc -ne 0) { $bad += "沒裝時移除 rc=$LastRc" }
    if ($o -notmatch '沒有安裝') { $bad += '沒裝時移除沒說「沒有安裝」' }
    return ,@($bad)
}

# ---- 4. 用 cmd 真的跑 bat（模擬雙擊的 cp950 主控台，pause 吃 nul）----
function Invoke-Bat([string] $pkgDir, [string] $bat, [string] $root) {
    $outFile = Join-Path $work ("bat-" + [Guid]::NewGuid().ToString('N').Substring(0, 6) + '.txt')
    $prev = Get-Location
    # chcp 改的是整個主控台的字碼頁，不還原的話之後 Invoke-Ps 收到的子行程輸出會用錯編碼解碼
    $savedEnc = [Console]::OutputEncoding
    Set-Location $pkgDir
    [Environment]::CurrentDirectory = $pkgDir
    try {
        $ErrorActionPreference = 'Continue'
        cmd /c "chcp 950 >nul & .\$bat -PluginsRoot `"$root`" -RevitProcessName $NoRevit < nul > `"$outFile`" 2>&1"
        $script:LastRc = $LASTEXITCODE
    } finally {
        Set-Location $prev; [Environment]::CurrentDirectory = $prev.Path
        try { [Console]::OutputEncoding = $savedEnc } catch { }
    }
    return [Text.Encoding]::GetEncoding(950).GetString([IO.File]::ReadAllBytes($outFile))
}

function Test-BatRun([string] $pkgDir, [string] $root) {
    $bad = @()
    $target = Join-Path $root 'BoxTo3D.bundle'
    $o = Invoke-Bat $pkgDir '安裝.bat' $root
    if ($LastRc -ne 0) { $bad += "安裝.bat rc=$LastRc" }
    if (-not (Test-Path (Join-Path $target 'Contents\2025\BoxTo3D.dll'))) { $bad += '安裝.bat 跑完沒裝上' }
    if ($o -notmatch '已安裝 BoxTo3D') { $bad += "安裝.bat 的輸出沒有正確中文：$($o.Trim())" }
    if ($o -notmatch '請按任意鍵|Press any key') { $bad += '安裝.bat 結尾沒有 pause' }
    $o = Invoke-Bat $pkgDir '移除.bat' $root
    if ($LastRc -ne 0) { $bad += "移除.bat rc=$LastRc" }
    if (Test-Path $target) { $bad += '移除.bat 跑完 bundle 還在' }
    if ($o -notmatch '已移除 BoxTo3D') { $bad += "移除.bat 的輸出沒有正確中文：$($o.Trim())" }
    if ($o -notmatch '請按任意鍵|Press any key') { $bad += '移除.bat 結尾沒有 pause' }
    return ,@($bad)
}

$results = New-Object System.Collections.ArrayList
function Add-Result([string] $label, [string[]] $bad, [bool] $expectRed) {
    $red = $bad.Count -gt 0
    $ok = ($red -eq $expectRed)
    [void] $results.Add([pscustomobject]@{ Label = $label; Ok = $ok })
    $tag = if ($ok) { 'PASS' } else { 'FAIL' }
    $state = if ($red) { "紅（$($bad.Count) 項）" } else { '綠' }
    $color = if ($ok) { 'Green' } else { 'Red' }
    Write-Host ("[{0}] {1}：{2}" -f $tag, $label, $state) -ForegroundColor $color
    if ($red) { $bad | Select-Object -First 8 | ForEach-Object { Write-Host "       $_" } }
}

function New-Mutant([string] $name) {
    $d = Join-Path $work $name
    New-Item -ItemType Directory -Force -Path $d | Out-Null
    return (Expand-PackageZip $Zip $d)
}

try {
    if (-not (Test-Path $Zip)) { Write-Host "找不到 $Zip，先跑 tools\Build-Package.ps1。" -ForegroundColor Red; exit 1 }
    $revitNow = [bool](Get-Process -Name Revit -ErrorAction SilentlyContinue)
    Write-Host "受測：$Zip（$([math]::Round((Get-Item $Zip).Length / 1KB, 1)) KB）；這台 Revit 目前$(if ($revitNow) { '開著' } else { '關著' })，探針用注入的行程名不受影響"
    Write-Host ''

    $pkg = New-Mutant 'real'
    Add-Result 'zip 內容' (Test-ZipContent $Zip) $false
    Add-Result 'zip 在檔案總管看得到中文檔名' (Test-ZipInExplorer $Zip) $false
    Add-Result 'bat 純 ASCII＋CRLF、ps1 有 BOM' (Test-Encoding $pkg) $false
    Add-Result '安裝／覆蓋／移除流程' (Test-InstallFlow $pkg (Join-Path $work 'root-ps')) $false
    Add-Result '用 cmd 跑 安裝.bat／移除.bat' (Test-BatRun (New-Mutant 'real-bat') (Join-Path $work 'root-bat')) $false

    Write-Host ''
    Write-Host '陽性對照（每項都要變紅）：'
    # 少一個年份
    $m = New-Mutant 'm-year'
    Remove-Item -Path (Join-Path $m 'BoxTo3D.bundle\Contents\2023') -Recurse -Force
    $mz = Join-Path $work 'm-year.zip'; New-PackageZip $m $mz
    Add-Result '弄壞：拿掉 2023 → zip 內容' (Test-ZipContent $mz) $true

    # bat 放中文
    $m = New-Mutant 'm-bat'
    $bat = Join-Path $m '安裝.bat'
    [IO.File]::AppendAllText($bat, "rem 中文註解`r`n", [Text.UTF8Encoding]::new($false))
    Add-Result '弄壞：bat 放中文 → 編碼' (Test-Encoding $m) $true

    # ps1 沒 BOM
    $m = New-Mutant 'm-bom'
    $p = Join-Path $m 'Install-BoxTo3D.ps1'
    [IO.File]::WriteAllText($p, [IO.File]::ReadAllText($p, [Text.Encoding]::UTF8), [Text.UTF8Encoding]::new($false))
    Add-Result '弄壞：ps1 拿掉 BOM → 編碼' (Test-Encoding $m) $true

    # 拿掉 Unblock
    $m = New-Mutant 'm-unblock'
    $p = Join-Path $m 'Install-BoxTo3D.ps1'
    $t = [IO.File]::ReadAllText($p, [Text.Encoding]::UTF8) -replace '(?m)^.*\| Unblock-File.*$', '    # removed'
    [IO.File]::WriteAllText($p, $t, [Text.UTF8Encoding]::new($true))
    Add-Result '弄壞：拿掉 Unblock-File → 安裝流程' (Test-InstallFlow $m (Join-Path $work 'root-m-unblock')) $true

    # 拿掉 Revit 偵測
    $m = New-Mutant 'm-revit'
    $p = Join-Path $m 'Install-BoxTo3D.ps1'
    $t = [IO.File]::ReadAllText($p, [Text.Encoding]::UTF8).Replace('if (Get-Process -Name $RevitProcessName -ErrorAction SilentlyContinue)', 'if ($false)')
    [IO.File]::WriteAllText($p, $t, [Text.UTF8Encoding]::new($true))
    Add-Result '弄壞：拿掉 Revit 偵測 → 安裝流程' (Test-InstallFlow $m (Join-Path $work 'root-m-revit')) $true

    # 產品預設真的偵測 Revit（不是只靠注入）
    $bad = @()
    foreach ($f in 'Install-BoxTo3D.ps1', 'Uninstall-BoxTo3D.ps1') {
        $t = [IO.File]::ReadAllText((Join-Path $pkg $f), [Text.Encoding]::UTF8)
        if ($t -notmatch "\`$RevitProcessName = 'Revit'") { $bad += "$f 的 RevitProcessName 預設不是 Revit" }
    }
    Write-Host ''
    Add-Result '產品預設偵測的行程名是 Revit' $bad $false
} finally {
    Set-Location $repo
    Remove-Item -Path $work -Recurse -Force -ErrorAction SilentlyContinue
}

$fail = @($results | Where-Object { -not $_.Ok }).Count
Write-Host ''
if ($fail) { Write-Host "共 $($results.Count) 項，$fail 項不符預期。" -ForegroundColor Red; exit 1 }
Write-Host "共 $($results.Count) 項全部符合預期（含陽性對照）。" -ForegroundColor Green
exit 0
