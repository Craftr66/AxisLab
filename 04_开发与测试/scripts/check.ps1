param([switch]$Ui)
$ErrorActionPreference='Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Push-Location $root
try{
 & dotnet run --project 04_开发与测试/tests/CoreChecks/AxisLab.CoreChecks.csproj -c Release --no-restore -m:1 -nr:false
 if($LASTEXITCODE -ne 0){throw 'Core checks failed'}
 & dotnet run --project 04_开发与测试/tests/CommunicationChecks/AxisLab.CommunicationChecks.csproj -c Release --no-restore -m:1 -nr:false
 if($LASTEXITCODE -ne 0){throw 'Communication checks failed'}
 & dotnet run --project 04_开发与测试/tests/WorkcellChecks/AxisLab.WorkcellChecks.csproj -c Release --no-restore -m:1 -nr:false
 if($LASTEXITCODE -ne 0){throw 'Workcell checks failed'}
 if($Ui){
  & node 04_开发与测试/scripts/web-checks.mjs
  if($LASTEXITCODE -ne 0){throw 'Web checks failed'}
  & node 04_开发与测试/scripts/workcell-checks.mjs
  if($LASTEXITCODE -ne 0){throw 'Workcell integration checks failed'}
 }
}finally{Pop-Location}
