param(
 [string]$Player='Builds/S5_Candidate_20261011/海上末日孤单浮城.exe',
 [string]$OutputDirectory=('Evidence/S5_Closeout_'+(Get-Date -Format 'yyyyMMdd_HHmmss')),
 [int]$Width=1920,[int]$Height=1080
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
 # Use a normal visible Player: -batchmode can leave ScreenCapture's backbuffer black
 # and would produce misleading evidence for ScreenSpaceOverlay HUDs.
 $playerArguments=@('-screen-width',"$Width",'-screen-height',"$Height",'-screen-fullscreen','0',
 '-aquaS5Closeout','-aquaS5Phase',$phase,'-aquaSavePath',('"'+$savePath+'"'),'-aquaEvidenceDir',('"'+$outPath+'"'),
 '-logFile',('"'+(Join-Path $outPath ($phase+'_player.log'))+'"'))
 $proc=Start-Process -FilePath $playerPath -ArgumentList $playerArguments -WindowStyle Normal -PassThru
 $elapsed=[Diagnostics.Stopwatch]::StartNew()
 do {$exited=$proc.WaitForExit(1000);if(-not $exited -and $elapsed.Elapsed.TotalSeconds -gt 150){$proc.Kill();throw 'S5 probe timeout'}} while(-not $exited)
 $summaryPath=Join-Path $outPath ($phase+'_summary.json')
 if(-not (Test-Path -LiteralPath $summaryPath)){throw "$phase did not write summary; see $outPath"}
 $summary=Get-Content -Raw -LiteralPath $summaryPath | ConvertFrom-Json
 if($proc.ExitCode -ne 0 -or -not $summary.passed){throw "$phase failed; see $outPath"}
 $summary | Select-Object phase,processId,width,height,passed,failures,captures,saveMilliseconds
}
