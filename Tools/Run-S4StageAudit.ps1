param(
    [string]$UnityPath = 'D:\software\Unity\6000.0.84f1\Editor\Unity.exe',
    [string]$OutputDirectory = ('Evidence/S4_Audit_Repro_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$outPath = [IO.Path]::GetFullPath((Join-Path $projectRoot $OutputDirectory))
$probePath = Join-Path $projectRoot 'Assets/Tests/PlayMode/S4/S4StageAuditProbes.cs'
$fixturePath = Join-Path $projectRoot 'Assets/Tests/PlayMode/S4/S4FormalRegionPlayModeTests.cs'
$fragmentPath = Join-Path $projectRoot 'Evidence/S4_Audit_20261008/probes.fragment.cs.txt'
if (Test-Path -LiteralPath (Join-Path $outPath 'audit_probes.xml')) {
    throw 'This output directory already contains audit results; choose a new directory.'
}
if (Get-Process Unity -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $UnityPath }) {
    throw 'Close the project Editor before running the isolated audit probes.'
}
if ((Test-Path -LiteralPath $probePath) -or (Test-Path -LiteralPath ($probePath + '.meta'))) {
    throw 'Audit probe target already exists; refusing to overwrite it.'
}
New-Item -ItemType Directory -Force -Path $outPath | Out-Null
$source = [IO.File]::ReadAllText($fixturePath)
$source = $source.Replace('S4FormalRegionPlayModeTests', 'S4StageAuditProbes')
# Retain the fixture helpers but do not rerun the four baseline tests here.
$source = $source.Replace('[UnityTest]', '')
# InputTestFixture resets the input runtime in its NUnit SetUp. Load scenes
# inside each test so devices/actions are created after that reset.
$source = $source.Replace('[UnitySetUp]', '')
$anchor = '        private IEnumerator EnsureSteeringDeck()'
if (-not $source.Contains($anchor)) { throw 'Fixture insertion point changed.' }
$source = $source.Replace($anchor, [IO.File]::ReadAllText($fragmentPath) + [Environment]::NewLine + $anchor)
$encoding = [Text.UTF8Encoding]::new($false)
[IO.File]::WriteAllText((Join-Path $outPath 'S4StageAuditProbes.cs.txt'), $source, $encoding)
try {
    [IO.File]::WriteAllText($probePath, $source, $encoding)
    $arguments = @('-batchmode', '-projectPath', ('"' + $projectRoot + '"'), '-runTests',
        '-testPlatform', 'PlayMode', '-testFilter', 'Aqua.Tests.S4.S4StageAuditProbes',
        '-testResults', ('"' + (Join-Path $outPath 'audit_probes.xml') + '"'),
        '-logFile', ('"' + (Join-Path $outPath 'audit_probes.log') + '"'))
    Write-Output 'Running five isolated acceptance probes with graphics enabled.'
    $auditProcess = Start-Process -FilePath $UnityPath -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $auditProcess.WaitForExit()
    $resultPath = Join-Path $outPath 'audit_probes.xml'
    if (-not (Test-Path -LiteralPath $resultPath)) { throw "Unity exited without audit results: $($auditProcess.ExitCode)" }
    [xml]$result = Get-Content -LiteralPath $resultPath
    $result.'test-run' | Select-Object result,total,passed,failed,skipped
}
finally {
    # Delete only this script's temporary fixture, never user-owned files.
    if ((Test-Path -LiteralPath $probePath) -and ([IO.File]::ReadAllText($probePath) -eq $source)) {
        Remove-Item -LiteralPath $probePath
        if (Test-Path -LiteralPath ($probePath + '.meta')) { Remove-Item -LiteralPath ($probePath + '.meta') }
    }
}
