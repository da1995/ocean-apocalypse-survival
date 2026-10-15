param(
    [string]$Player = 'Builds/S4_Candidate_R2_20261010/海上末日孤单浮城.exe',
    [string]$OutputDirectory = ('Evidence/S4_Closeout_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
)
$ErrorActionPreference='Stop'
$projectRoot=Split-Path -Parent $PSScriptRoot
$playerPath=[IO.Path]::GetFullPath((Join-Path $projectRoot $Player))
$outPath=[IO.Path]::GetFullPath((Join-Path $projectRoot $OutputDirectory))
if(-not (Test-Path -LiteralPath $playerPath)){throw 'Player missing'}
if(Test-Path -LiteralPath $outPath){throw 'Choose a fresh evidence directory'}
New-Item -ItemType Directory -Path $outPath | Out-Null
$savePath=Join-Path $outPath 'isolated_slot.json'
foreach($phase in @('new','reload')){
 $playerArguments=@('-batchmode','-screen-width','1920','-screen-height','1080','-screen-fullscreen','0',
 '-aquaS4Closeout','-aquaS4Phase',$phase,'-aquaSavePath',('"'+$savePath+'"'),
 '-aquaEvidenceDir',('"'+$outPath+'"'),'-logFile',('"'+(Join-Path $outPath ($phase+'_player.log'))+'"'))
 $proc=Start-Process -FilePath $playerPath -ArgumentList $playerArguments -WindowStyle Hidden -PassThru
 $samples=[Collections.Generic.List[object]]::new()
 $started=Get-Date
 do {
  try {
   $proc.Refresh()
   $samples.Add([pscustomobject]@{elapsedSeconds=((Get-Date)-$started).TotalSeconds;workingSetBytes=$proc.WorkingSet64;privateMemoryBytes=$proc.PrivateMemorySize64;peakWorkingSetBytes=$proc.PeakWorkingSet64;cpuSeconds=$proc.TotalProcessorTime.TotalSeconds})
  } catch { if(-not $proc.HasExited){throw} }
  $exited=$proc.WaitForExit(1000)
  if(-not $exited -and $samples.Count % 30 -eq 0){Write-Output "$phase probe is sampling; PID=$($proc.Id)"}
 } while(-not $exited)
 $samples | Export-Csv -LiteralPath (Join-Path $outPath ($phase+'_process_memory.csv')) -NoTypeInformation -Encoding utf8
 [pscustomobject]@{source='external System.Diagnostics.Process';phase=$phase;processId=$proc.Id;samples=$samples.Count;peakWorkingSetBytes=($samples | Measure-Object peakWorkingSetBytes -Maximum).Maximum;peakPrivateMemoryBytes=($samples | Measure-Object privateMemoryBytes -Maximum).Maximum} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $outPath ($phase+'_process_memory.json')) -Encoding utf8
 $summary=Get-Content -Raw (Join-Path $outPath ($phase+'_summary.json')) | ConvertFrom-Json
 if($proc.ExitCode -ne 0 -or -not $summary.passed){throw "$phase failed; see $outPath"}
 $summary | Select-Object phase,processId,passed,failures,saveMilliseconds
}
Write-Output "Evidence: $outPath"
