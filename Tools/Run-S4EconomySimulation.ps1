param(
    [string]$UnityPath = 'D:\software\Unity\6000.0.84f1\Editor\Unity.exe'
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$outputRoot = Join-Path $projectRoot 'Evidence'
if (-not (Test-Path -LiteralPath $UnityPath)) { throw "Unity editor was not found: $UnityPath" }
if (-not (Test-Path -LiteralPath $outputRoot)) { New-Item -ItemType Directory -Path $outputRoot | Out-Null }
$log = Join-Path $outputRoot 'S4_007_ReportBuild_R2.log'
$arguments = @('-batchmode', '-nographics', '-projectPath', ('"' + $projectRoot + '"'),
    '-executeMethod', 'Aqua.Editor.S4BalanceReportBuilder.Build', '-quit',
    '-logFile', ('"' + $log + '"'))
$process = Start-Process -FilePath $UnityPath -ArgumentList $arguments -WindowStyle Hidden -PassThru
$process.WaitForExit()
if ($process.ExitCode -ne 0) { throw "Unity report generation failed with exit code $($process.ExitCode). See $log" }
$json = Join-Path $outputRoot 'S4_007_EconomySimulation_R2_30d_20261010.json'
$markdown = Join-Path $outputRoot 'S4_007_EconomySimulation_R2_30d_20261010.md'
if (-not (Test-Path -LiteralPath $json) -or -not (Test-Path -LiteralPath $markdown)) { throw "Report outputs are missing. See $log" }
Write-Output "Simulation report: $markdown"
Write-Output "Raw results: $json"
