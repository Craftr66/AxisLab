param([switch]$NoRestore,[switch]$WithVisionMaster,[switch]$SkipApps)
$ErrorActionPreference='Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Push-Location $root
try{
 & node node_modules/typescript/bin/tsc --noEmit -p 02_仿真仪器源码/Frontend/tsconfig.json
 if($LASTEXITCODE -ne 0){throw 'TypeScript check failed'}
 & node 04_开发与测试/scripts/build.mjs
 if($LASTEXITCODE -ne 0){throw 'Frontend build failed'}
 $options=@();if($NoRestore){$options+='--no-restore'}
 & dotnet build AxisLab.slnx -c Release -m:1 -nr:false -p:NuGetAudit=false @options
 if($LASTEXITCODE -ne 0){throw 'AxisLab build failed'}
 $cameraTarget=Join-Path $PWD '02_仿真仪器源码/Desktop/bin/Release/net10.0-windows/VirtualCamera'
 New-Item -ItemType Directory -Path $cameraTarget -Force|Out-Null
 Get-ChildItem -LiteralPath 02_仿真仪器源码/VirtualCamera/bin/Release/net10.0-windows -File|Copy-Item -Destination $cameraTarget -Force
 if(-not $SkipApps){
  $simApp=Join-Path $PWD 'apps/Simulator'
  $wpfApp=Join-Path $PWD 'apps/Wpf'
  New-Item -ItemType Directory -Path $simApp,$wpfApp -Force|Out-Null
  & robocopy (Join-Path $PWD '02_仿真仪器源码/Desktop/bin/Release/net10.0-windows') $simApp /MIR /NFL /NDL /NJH /NJS /NC /NS | Out-Null
  if($LASTEXITCODE -ge 8){throw "Sync apps/Simulator failed ($LASTEXITCODE)"}
  & robocopy (Join-Path $PWD '03_WPF程序源码/AxisLab.WpfDemo/bin/Release/net9.0-windows') $wpfApp /MIR /NFL /NDL /NJH /NJS /NC /NS | Out-Null
  if($LASTEXITCODE -ge 8){throw "Sync apps/Wpf failed ($LASTEXITCODE)"}
  $wpfCam=Join-Path $wpfApp 'VirtualCamera'
  New-Item -ItemType Directory -Path $wpfCam -Force|Out-Null
  Get-ChildItem -LiteralPath 02_仿真仪器源码/VirtualCamera/bin/Release/net10.0-windows -File|Copy-Item -Destination $wpfCam -Force
  & (Join-Path $PWD '04_开发与测试/tools/Launchers/build-launchers.ps1')
 }
 if($WithVisionMaster){
  & dotnet build 03_WPF程序源码/VmDirectLink/AxisLab.VmDirectLink.csproj -c Release -m:1 -nr:false @options
  if($LASTEXITCODE -ne 0){throw 'Optional VM result publisher build failed'}
 }
}finally{Pop-Location}
