# Baut FernSperre: Anmeldebaustein (DLL), PC-Programm (EXE) und optional die Android-App (APK).
# Aufruf:  powershell -ExecutionPolicy Bypass -File build.ps1 [-Apk]
param([switch]$Apk)
$ErrorActionPreference = 'Stop'
$root    = $PSScriptRoot
$release = Join-Path (Split-Path $root -Parent) 'FernSperre'
$obj     = Join-Path $root 'obj'
New-Item -ItemType Directory -Force $obj, $release | Out-Null

# Werkzeuge: Standardpfade, jeweils per Umgebungsvariable überschreibbar (siehe README)
function Get-Tool([string]$envName, [string]$default) { $v = [Environment]::GetEnvironmentVariable($envName); if ($v) { $v } else { $default } }
$dev        = Join-Path $env:USERPROFILE 'dev'
$clang      = Get-Tool 'FS_CLANG'        'C:\Program Files\Windhawk\Compiler\bin\clang++.exe'
$csc        = Get-Tool 'FS_CSC'          'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
$ref        = Get-Tool 'FS_NETFX_REF'    'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.1'
$node       = Get-Tool 'FS_NODE'         (Join-Path $dev 'node\node.exe')
$jdk        = Get-Tool 'FS_JDK'          (Join-Path $dev 'jdk21')
$androidSdk = Get-Tool 'FS_ANDROID_SDK'  (Join-Path $dev 'android-sdk')

# ---------- 1. Credential Provider (C++, clang/mingw, z. B. aus Windhawk oder llvm-mingw)
& $clang --target=x86_64-w64-mingw32 -shared -O2 -static -fno-exceptions -fno-rtti -DUNICODE -D_UNICODE `
    -o "$obj\FernSperreCP.dll" "$root\cp\FernSperreCP.cpp" "$root\cp\FernSperreCP.def" -lole32 -ladvapi32 -lsecur32 -luuid -lwtsapi32
if ($LASTEXITCODE) { throw 'DLL-Build fehlgeschlagen' }

# ---------- 2. Symbol (Schloss, dunkel mit rotem Akzent)
Add-Type -AssemblyName System.Drawing
function New-LockPng([int]$s) {
    $bmp = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([Drawing.Color]::Transparent)
    $r = [int]($s * 0.18)
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $r * 2, $r * 2, 180, 90); $path.AddArc($s - $r * 2 - 1, 0, $r * 2, $r * 2, 270, 90)
    $path.AddArc($s - $r * 2 - 1, $s - $r * 2 - 1, $r * 2, $r * 2, 0, 90); $path.AddArc(0, $s - $r * 2 - 1, $r * 2, $r * 2, 90, 90)
    $path.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(12, 12, 12))), $path)
    $pen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(239, 68, 68)), ([Math]::Max(1.5, $s * 0.085))
    $g.DrawArc($pen, $s * 0.32, $s * 0.16, $s * 0.36, $s * 0.40, 180, 180)
    $g.DrawLine($pen, $s * 0.32, $s * 0.36, $s * 0.32, $s * 0.46)
    $g.DrawLine($pen, $s * 0.68, $s * 0.36, $s * 0.68, $s * 0.46)
    $g.FillRectangle((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(185, 28, 28))), $s * 0.22, $s * 0.45, $s * 0.56, $s * 0.40)
    $g.FillEllipse([Drawing.Brushes]::White, $s * 0.455, $s * 0.56, $s * 0.09, $s * 0.09)
    $g.FillRectangle([Drawing.Brushes]::White, $s * 0.48, $s * 0.62, $s * 0.04, $s * 0.12)
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}
$sizes = 16, 24, 32, 48, 64, 256
$pngs = $sizes | ForEach-Object { , (New-LockPng $_) }
$ico = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $d = $pngs[$i]
    $w.Write([byte]($sz % 256)); $w.Write([byte]($sz % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$d.Length); $w.Write([uint32]$offset)
    $offset += $d.Length
}
foreach ($d in $pngs) { $w.Write($d) }
[IO.File]::WriteAllBytes("$obj\FernSperre.ico", $ico.ToArray())

# ---------- 3. PC-Programm (C#, Roslyn aus Visual Studio, .NET Framework 4.x)
@'
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <assemblyIdentity version="1.0.0.0" name="FernSperre"/>
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v2"><security><requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3">
    <requestedExecutionLevel level="asInvoker" uiAccess="false"/></requestedPrivileges></security></trustInfo>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1"><application>
    <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"/></application></compatibility>
  <application xmlns="urn:schemas-microsoft-com:asm.v3"><windowsSettings>
    <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>
    <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness></windowsSettings></application>
  <dependency><dependentAssembly><assemblyIdentity type="win32" name="Microsoft.Windows.Common-Controls" version="6.0.0.0"
    processorArchitecture="*" publicKeyToken="6595b64144ccf1df" language="*"/></dependentAssembly></dependency>
</assembly>
'@ | Set-Content "$obj\app.manifest" -Encoding utf8

# ---------- 3a. Android-App (optional, vor der EXE: die EXE trägt die App für das Handy-Update in sich)
if ($Apk) {
    # Skript der App-Oberfläche vorher auf Syntaxfehler prüfen (ein Fehler dort = schwarzer Bildschirm)
    $html = [IO.File]::ReadAllText("$root\android\app\src\main\assets\index.html")
    $i = 0
    foreach ($m in [regex]::Matches($html, '(?s)<script>(.*?)</script>')) {
        $js = "$obj\ui-check-$i.js"; $i++
        [IO.File]::WriteAllText($js, $m.Groups[1].Value, (New-Object Text.UTF8Encoding $false))
        $out = & $node --check $js 2>&1
        if ($LASTEXITCODE) { throw "Syntaxfehler im App-Skript:`n$($out | Out-String)" }
    }
    Write-Host "App-Skript: Syntax OK ($i Block)"
    if (-not (Test-Path "$root\android\signing.properties")) {
        throw "android\signing.properties fehlt (eigener Signierschlüssel, siehe README: Android-App signieren)"
    }
    $env:JAVA_HOME    = $jdk
    $env:ANDROID_HOME = $androidSdk
    $env:Path = "$env:JAVA_HOME\bin;$env:Path"
    Push-Location "$root\android"
    try {
        & .\gradlew.bat assembleRelease --no-daemon -q
        if ($LASTEXITCODE) { throw 'APK-Build fehlgeschlagen' }
    } finally { Pop-Location }
    Copy-Item "$root\android\app\build\outputs\apk\release\app-release.apk" "$release\FernSperre.apk" -Force
    Write-Host "APK: $release\FernSperre.apk"
}

# ---------- 3b. App + Versionsangabe für das Einbetten
$apkRes = @()
if (Test-Path "$release\FernSperre.apk") {
    $bt = Get-ChildItem (Join-Path $androidSdk 'build-tools') -Directory | Sort-Object { [version]($_.Name -replace '[^\d.].*$', '') } | Select-Object -Last 1
    $line = (& "$($bt.FullName)\aapt2.exe" dump badging "$release\FernSperre.apk" | Select-String '^package:' | Select-Object -First 1).Line
    if ($line -notmatch "name='([a-z0-9_.]+)' versionCode='(\d+)' versionName='([^']*)'") { throw 'APK-Version nicht lesbar' }
    $apkPkg = $matches[1]; $apkCode = $matches[2]; $apkName = $matches[3]
    '{"code":' + $apkCode + ',"name":"' + $apkName + '","pkg":"' + $apkPkg + '"}' | Set-Content "$obj\apk.json" -Encoding ascii -NoNewline
    Copy-Item "$release\FernSperre.apk" "$obj\FernSperre.apk" -Force
    $apkRes = "/resource:$obj\FernSperre.apk,FernSperre.apk", "/resource:$obj\apk.json,apk.json"
    Write-Host "Eingebettete App: $apkName (Code $apkCode, $apkPkg)"
}

$refs = 'mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.ServiceProcess',
        'System.Web.Extensions','System.Security','System.Management','Microsoft.CSharp' | ForEach-Object { "/r:$ref\$_.dll" }
$exe = "$obj\FernSperre.exe"
& $csc /nologo /noconfig /nostdlib+ /target:winexe /platform:x64 /optimize+ /langversion:latest /utf8output `
    "/out:$exe" "/win32icon:$obj\FernSperre.ico" "/win32manifest:$obj\app.manifest" `
    "/resource:$obj\FernSperreCP.dll,FernSperreCP.dll" @apkRes @refs (Get-ChildItem "$root\pc\*.cs").FullName
if ($LASTEXITCODE) { throw 'EXE-Build fehlgeschlagen' }
Copy-Item $exe "$release\FernSperre.exe" -Force
Write-Host "EXE: $release\FernSperre.exe"
