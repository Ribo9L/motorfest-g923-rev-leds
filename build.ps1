<#
Builds G923LedPlugin.dll (and optionally the offline gauge test) with the C# compiler that
ships with Windows (.NET Framework 4.x csc.exe). No Visual Studio or .NET SDK needed.

  .\build.ps1                         # build\G923LedPlugin.dll
  .\build.ps1 -Test                   # also build test\bin\GaugeTest.exe
  .\build.ps1 -SimHub "D:\SimHub"     # if SimHub is not in the default folder
#>
param(
    [string]$SimHub = "C:\Program Files (x86)\SimHub",
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc (.NET Framework 4.x is required)" }
foreach ($dll in 'SimHub.Plugins.dll', 'GameReaderCommon.dll', 'log4net.dll', 'HidSharp.dll') {
    if (-not (Test-Path (Join-Path $SimHub $dll))) { throw "$dll not found in '$SimHub'. Pass -SimHub <folder>." }
}
New-Item -ItemType Directory -Force (Join-Path $root 'build') | Out-Null

& $csc /nologo /target:library /optimize+ /platform:anycpu `
    /out:"$root\build\G923LedPlugin.dll" `
    /r:"$SimHub\SimHub.Plugins.dll" /r:"$SimHub\GameReaderCommon.dll" /r:"$SimHub\log4net.dll" /r:"$SimHub\HidSharp.dll" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll `
    "$root\src\G923LedPlugin.cs" "$root\src\MotorfestGauge.cs" "$root\src\RevLeds.cs"
if ($LASTEXITCODE -ne 0) { throw "Plugin build failed" }
Write-Host "Built $root\build\G923LedPlugin.dll"

if ($Test) {
    New-Item -ItemType Directory -Force (Join-Path $root 'test\bin') | Out-Null
    & $csc /nologo /target:exe /platform:anycpu /out:"$root\test\bin\GaugeTest.exe" `
        /r:System.dll /r:System.Drawing.dll /r:"$fw\WPF\PresentationCore.dll" /r:"$fw\WPF\WindowsBase.dll" /r:System.Xaml.dll `
        "$root\test\GaugeTest.cs" "$root\src\MotorfestGauge.cs" "$root\src\RevLeds.cs"
    if ($LASTEXITCODE -ne 0) { throw "Test build failed" }
    Write-Host "Built $root\test\bin\GaugeTest.exe"
    Write-Host 'Run: test\bin\GaugeTest.exe <screenshot> <none|idle|high|min-max> [...]'
}
