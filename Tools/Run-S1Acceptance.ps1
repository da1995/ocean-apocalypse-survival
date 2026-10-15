[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$PlayerPath,
    [Parameter(Mandatory = $true)][string]$Commit,
    [string]$EvidenceRoot = (Join-Path $PSScriptRoot '..\Evidence\S0_S1_Repair'),
    [ValidateRange(1, 8)][double]$Acceleration = 8,
    [ValidateRange(1, 10)][int[]]$Scenarios = @(1,2,3,4,5,6,7,8,9,10),
    [ValidateRange(800, 3840)][int]$Width = 1280,
    [ValidateRange(600, 2160)][int]$Height = 720,
    [switch]$Performance
)

$ErrorActionPreference = 'Stop'
$playerFullPath = (Resolve-Path -LiteralPath $PlayerPath).Path
$playerDirectory = Split-Path -Parent $playerFullPath
$evidenceFullPath = [IO.Path]::GetFullPath($EvidenceRoot)
$runDirectory = Join-Path $evidenceFullPath ('input_acceptance_' + [DateTime]::UtcNow.ToString('yyyyMMdd_HHmmss') + '_' + [Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $runDirectory -Force | Out-Null
$configPath = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\Assets\Data\S1\S1Config.json'))
$configHash = (Get-FileHash -LiteralPath $configPath -Algorithm SHA256).Hash.ToLowerInvariant()
$sourceManifestPath = Join-Path $playerDirectory 'source_manifest.json'
if (-not (Test-Path -LiteralPath $sourceManifestPath)) { throw 'Build source_manifest.json is required; build with S1BuildIdentity before acceptance.' }
$sourceManifest = Get-Content -LiteralPath $sourceManifestPath -Raw | ConvertFrom-Json
if ($sourceManifest.sourceDirty -ne $false -or -not [string]::IsNullOrWhiteSpace($sourceManifest.sourceStatus)) { throw 'Acceptance rejected: build source was dirty or its clean-source state is missing.' }
if ([string]::IsNullOrWhiteSpace($sourceManifest.commit) -or $sourceManifest.commit -ne $Commit) { throw 'Acceptance rejected: requested commit does not match the source commit captured by the build.' }
if ([string]::IsNullOrWhiteSpace($sourceManifest.configSha256) -or $sourceManifest.configSha256 -ne $configHash) { throw 'Acceptance rejected: current S1 config differs from the config captured by the build.' }
$speedLimit = if ($Acceleration -eq 1) { 'Real-time 1x whole-game simulation. Wall-clock timing is measured for an automated strategy, not a human player.' } else { 'Accelerated whole-game simulation; game seconds and wall-clock seconds are reported separately and do not establish 1x play duration.' }

# Hash the actual build tree before starting any run. Logs/evidence are outside the build tree.
$buildFiles = @(Get-ChildItem -LiteralPath $playerDirectory -File -Recurse | Sort-Object FullName | ForEach-Object {
    [ordered]@{ path = $_.FullName.Substring($playerDirectory.Length).TrimStart('\'); sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
})
$hashInput = [Text.Encoding]::UTF8.GetBytes(($buildFiles | ForEach-Object { $_.path + '|' + $_.sha256 }) -join "`n")
$sha = [Security.Cryptography.SHA256]::Create()
try { $buildHash = [BitConverter]::ToString($sha.ComputeHash($hashInput)).Replace('-','').ToLowerInvariant() }
finally { $sha.Dispose() }
$orders = @('01,02,03','02,01,03','03,01,02','01,03,02','02,03,01','03,02,01','01,02,03','02,01,03','03,01,02','01,03,02')
$manifest = [ordered]@{
    startedUtc = [DateTime]::UtcNow.ToString('O'); commit = $Commit; player = $playerFullPath
    buildTreeSha256 = $buildHash; buildFiles = $buildFiles; acceleration = $Acceleration
    configSourceSha256 = $configHash; configSource = $configPath; width = $Width; height = $Height
    buildSourceManifestPath = $sourceManifestPath; buildSourceManifest = $sourceManifest
    performanceSampling = [bool]$Performance; performanceIntervalRealSeconds = 10
    frameSequence = 'One timestamped screenshot every 30 game seconds plus milestones; this is an interval sequence, not full-frame-rate video. Frame events carry runId, phase, sequence, frameCount and game/real time.'
    mode = 'automated_player_input'; humanCompletionRateMeasured = $false
    limits = 'InputSystem virtual keyboard/mouse and read-only observations. No inventory grants, teleports, direct business actions or game-clock jumps. Does not measure human completion rate. ' + $speedLimit
    scenarios = @($Scenarios | ForEach-Object { [ordered]@{ id = $_; initialOrder = $orders[$_ - 1]; enemy = $(if ($_ % 2 -eq 0) {'retreat_then_fight'} else {'fight'}) } })
}
$manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $runDirectory 'manifest.json') -Encoding utf8
Write-Output ('Evidence: ' + $runDirectory)

function Invoke-AcceptancePlayer([int]$Scenario, [string]$Phase, [string]$CaseDirectory, [string]$SavePath) {
    $logPath = Join-Path $CaseDirectory ($Phase + '_player.log')
    # Start-Process argument quoting is explicit; user-provided paths are never interpreted as shell code.
    $arguments = @(
        '-aquaAcceptanceS1', '-aquaStageS1', '-aquaAcceptancePhase', $Phase,
        '-aquaAcceptanceScenario', $Scenario.ToString(), '-aquaAcceptanceScale', $Acceleration.ToString([Globalization.CultureInfo]::InvariantCulture),
        '-aquaAcceptanceCommit', $Commit, '-aquaAcceptanceBuildSha', $buildHash,
        '-aquaAcceptanceConfigSha', $configHash, '-aquaAcceptanceRunId', ((Split-Path -Leaf $runDirectory) + '_run_' + $Scenario.ToString('00')),
        '-aquaSavePath', ('"' + $SavePath + '"'), '-aquaEvidenceDir', ('"' + $CaseDirectory + '"'),
        '-screen-fullscreen', '0', '-screen-width', $Width.ToString(), '-screen-height', $Height.ToString(), '-logFile', ('"' + $logPath + '"')
    )
    if ($Performance) {
        $arguments += @('-aquaPerfLog', ('"' + (Join-Path $CaseDirectory ($Phase + '_perf.csv')) + '"'), '-aquaPerfInterval', '10')
    }
    # The user explicitly requested actual interactive Player-input testing. A visible
    # focused game window is necessary; production input focus checks remain intact.
    $process = Start-Process -FilePath $playerFullPath -ArgumentList $arguments -PassThru -WindowStyle Normal
    $focusRequested = $false
    $focusUntil = [DateTime]::UtcNow.AddSeconds(15)
    $shell = New-Object -ComObject WScript.Shell
    while (-not $process.HasExited -and [DateTime]::UtcNow -lt $focusUntil) {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) { $focusRequested = [bool]$shell.AppActivate($process.Id); if ($focusRequested) { break } }
        Start-Sleep -Milliseconds 100
    }
    $timeoutSeconds = [int]([Math]::Ceiling(2240 / $Acceleration) + 180)
    $finishBefore = [DateTime]::UtcNow.AddSeconds($timeoutSeconds)
    $focusLog = Join-Path $CaseDirectory ($Phase + '_focus.jsonl')
    while (-not $process.WaitForExit(250) -and [DateTime]::UtcNow -lt $finishBefore) {
        # These are interactive input runs: request the actual window focus, never bypass
        # production focus checks. Keep an external trace of all activation requests.
        $activated = [bool]$shell.AppActivate($process.Id)
        [ordered]@{ utc = [DateTime]::UtcNow.ToString('O'); pid = $process.Id; activated = $activated } |
            ConvertTo-Json -Compress | Add-Content -LiteralPath $focusLog -Encoding utf8
        if ($Performance) {
            $process.Refresh()
            [ordered]@{ utc = [DateTime]::UtcNow.ToString('O'); pid = $process.Id; workingSetBytes = $process.WorkingSet64; privateBytes = $process.PrivateMemorySize64 } |
                ConvertTo-Json -Compress | Add-Content -LiteralPath (Join-Path $CaseDirectory ($Phase + '_memory.jsonl')) -Encoding utf8
        }
    }
    $timedOut = -not $process.HasExited
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell)
    if ($timedOut) {
        # Stop only this exact child process, never another Editor or Player instance.
        Stop-Process -Id $process.Id -ErrorAction SilentlyContinue
        $process.WaitForExit()
    }
    $process.Refresh()
    $summaryPath = Join-Path $CaseDirectory ($Phase + '_summary.json')
    $summary = if (Test-Path -LiteralPath $summaryPath) { Get-Content -LiteralPath $summaryPath -Raw | ConvertFrom-Json } else { $null }
    $ok = -not $timedOut -and $process.ExitCode -eq 0 -and $null -ne $summary -and $summary.failures -eq 0 -and $summary.pathComplete -and $summary.closedThroughMenu
    if ($Phase -eq 'reload') { $ok = $ok -and $summary.reloaded }
    [pscustomobject]@{ phase = $Phase; pid = $process.Id; exitCode = $process.ExitCode; timedOut = $timedOut; focusRequested = $focusRequested; passed = [bool]$ok; summary = $summary }
}

$results = [Collections.Generic.List[object]]::new()
foreach ($scenario in $Scenarios) {
    $caseDirectory = Join-Path $runDirectory ('run_' + $scenario.ToString('00'))
    New-Item -ItemType Directory -Path $caseDirectory -Force | Out-Null
    $savePath = Join-Path $caseDirectory 'isolated_save.json'
    Write-Output ('Run ' + $scenario + ': new game')
    $new = Invoke-AcceptancePlayer $scenario 'new' $caseDirectory $savePath
    $reload = $null
    if ($new.passed) {
        Write-Output ('Run ' + $scenario + ': second process continue')
        $reload = Invoke-AcceptancePlayer $scenario 'reload' $caseDirectory $savePath
    }
    $passed = $new.passed -and $null -ne $reload -and $reload.passed
    $result = [ordered]@{ scenario = $scenario; passed = [bool]$passed; new = $new; reload = $reload }
    $results.Add($result)
    $result | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $caseDirectory 'result.json') -Encoding utf8
    Write-Output ('Run ' + $scenario + ': ' + $(if ($passed) {'PASS'} else {'FAIL'}) + '; failures retained in ' + $caseDirectory)
}

$passedCount = @($results | Where-Object { $_.passed }).Count
$final = [ordered]@{
    endedUtc = [DateTime]::UtcNow.ToString('O'); commit = $Commit; buildTreeSha256 = $buildHash; evidenceDirectory = $runDirectory
    attempted = $results.Count; passed = $passedCount; failed = $results.Count - $passedCount
    automatedRoutePassRate = $(if ($results.Count -gt 0) { $passedCount / $results.Count } else { 0 })
    humanCompletionRate = '待真实验证'; human15To30MinuteTarget = '待1x真实玩家体验验证'
    acceleration = $Acceleration; width = $Width; height = $Height; performanceSampling = [bool]$Performance; results = $results
}
$final | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $runDirectory 'acceptance_summary.json') -Encoding utf8
Write-Output ('Actual result: ' + $passedCount + '/' + $results.Count + '; automated route results at ' + $Acceleration + 'x, not human completion probability.')
if ($passedCount -ne $results.Count) { exit 1 }
