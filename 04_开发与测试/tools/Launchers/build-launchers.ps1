$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) -Parent
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw "未找到 Windows .NET Framework 编译器：$csc"
}
$source = Join-Path $PSScriptRoot 'Launcher.cs'
$icon = Join-Path $root '02_仿真仪器源码\Desktop\Assets\AxisLab.ico'
$iconArg = if (Test-Path -LiteralPath $icon) { "/win32icon:$icon" } else { $null }

$simOut = Join-Path $root 'AxisLab-Simulator.exe'
$wpfOut = Join-Path $root 'AxisLab-Wpf.exe'

$commonArgs = @('/nologo', '/target:winexe', '/optimize+', '/utf8output', '/r:System.Windows.Forms.dll')
if ($iconArg) { $commonArgs += $iconArg }

& $csc @commonArgs "/out:$simOut" $source
if ($LASTEXITCODE -ne 0) { throw 'Failed to build AxisLab-Simulator.exe launcher' }

& $csc @commonArgs '/define:LAUNCH_WPF' "/out:$wpfOut" $source
if ($LASTEXITCODE -ne 0) { throw 'Failed to build AxisLab-Wpf.exe launcher' }

Write-Host "Launchers built: $simOut, $wpfOut"
