$ErrorActionPreference='Stop'
$Source=Split-Path $PSScriptRoot -Parent
$outDir=Join-Path $env:TEMP ('FernSperre-tests-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
Push-Location $outDir
try {
$cs = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe'
if (!$env:JAVA_HOME) { throw 'Set JAVA_HOME to a JDK 17+ directory' }
$jn="$Source\android\app\src\main\java\de\notnixxus\fernsperre"
$refs = 'mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.ServiceProcess','System.Web.Extensions','System.Security','Microsoft.CSharp' | ForEach-Object { "/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\$_.dll" }
$args1=@('/nologo','/noconfig','/nostdlib+','/platform:x64','/optimize+','/langversion:latest','/utf8output','/codepage:65001')
$refs += 'UIAutomationClient','UIAutomationTypes','WindowsBase' | ForEach-Object { "/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\$_.dll" }
foreach($suite in 'CoreTests','AccessTests','ShareTests','DesktopToolsTests','WindowControlTests'){
    & $cs @args1 @refs "/out:$suite.exe" "/main:FernSperre.$suite" (Get-ChildItem "$Source\pc\*.cs").FullName "$Source\test\$suite.cs"
    if($LASTEXITCODE){throw "Compilation failed $suite"}
    & ".\$suite.exe"
    if($LASTEXITCODE){throw "Failed $suite"}
}
& "$env:JAVA_HOME\bin\javac.exe" -encoding UTF-8 --release 17 -d classes "$jn\ProfileIndex.java" "$Source\test\ProfileTests.java"
if($LASTEXITCODE){throw "Profile compilation failed"}
& "$env:JAVA_HOME\bin\java.exe" -cp classes de.notnixxus.fernsperre.ProfileTests
if($LASTEXITCODE){throw "Profile tests failed"}
} finally { Pop-Location }
