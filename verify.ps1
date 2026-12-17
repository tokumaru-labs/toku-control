[CmdletBinding()]
param([string]$Executable = '')
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'tools\Test-RadarProbes.ps1')
if (-not $Executable) { $Executable = Join-Path $PSScriptRoot 'artifacts\portable\TokuControl.exe' }
$tokuResults = Join-Path $PSScriptRoot 'artifacts\verification'
New-Item -ItemType Directory -Path $tokuResults -Force | Out-Null
function Run-Check([string[]]$Arguments) {
    $tokuProcess = Start-Process -FilePath $Executable -ArgumentList $Arguments -PassThru -Wait -WindowStyle Hidden
    if ($tokuProcess.ExitCode -ne 0) { throw "Verification failed: $($tokuProcess.ExitCode)" }
}
$languageDir = Join-Path $tokuResults ('language-' + [guid]::NewGuid().ToString('N'))
foreach ($language in @('ja', 'en')) {
    Run-Check @('--preview', '--data-dir', ('"' + (Join-Path $languageDir 'profile') + '"'), '--language-check-dir', ('"' + $languageDir + '"'))
    $report = Get-Content -LiteralPath (Join-Path $languageDir "$language.json") -Raw | ConvertFrom-Json
    if ($report.passed -ne $true) { throw "Language check failed: $language" }
}
# Native mode reads audio/system data only. Simulated mode tests writes against its own backend.
Run-Check @('--self-test', '--result', ('"' + (Join-Path $tokuResults 'service-checks.json') + '"'))
Run-Check @('--preview', '--data-dir', ('"' + (Join-Path $tokuResults 'file-state') + '"'), '--file-deck-check-dir', ('"' + (Join-Path $tokuResults 'file-deck') + '"'))
Run-Check @('--preview', '--data-dir', ('"' + (Join-Path $tokuResults 'disk-state') + '"'), '--disk-deck-check-dir', ('"' + (Join-Path $tokuResults 'disk-deck') + '"'))
Run-Check @('--monitor-self-test', '--result', ('"' + (Join-Path $tokuResults 'monitor-metrics.json') + '"'))
Run-Check @('--globe-self-test', '--result', ('"' + (Join-Path $tokuResults 'globe-checks.json') + '"'))
Run-Check @('--preview', '--data-dir', ('"' + (Join-Path $tokuResults 'monitor-state') + '"'), '--monitor-check-dir', ('"' + (Join-Path $tokuResults 'monitors') + '"'), '--terminal-smoke')
Run-Check @('--data-dir', ('"' + (Join-Path $tokuResults 'native-state') + '"'), '--capture-dir', ('"' + (Join-Path $tokuResults 'native') + '"'))
Run-Check @('--preview', '--data-dir', ('"' + (Join-Path $tokuResults 'preview-state') + '"'), '--capture-dir', ('"' + (Join-Path $tokuResults 'preview') + '"'))
Run-Check @('--preview', '--data-dir', ('"' + (Join-Path $tokuResults 'module-state') + '"'), '--module-check-dir', ('"' + (Join-Path $tokuResults 'modules') + '"'))
Run-Check @('--preview', '--data-dir', ('"' + (Join-Path $tokuResults 'crt-state') + '"'), '--crt-check-dir', ('"' + (Join-Path $tokuResults 'crt') + '"'))
Run-Check @('--preview', '--data-dir', ('"' + (Join-Path $tokuResults 'layout-state') + '"'), '--layout-check-dir', ('"' + (Join-Path $tokuResults 'layout') + '"'))
Run-Check @('--preview', '--data-dir', ('"' + (Join-Path $tokuResults 'update-state') + '"'), '--update-check-dir', ('"' + (Join-Path $tokuResults 'updates') + '"'))
Run-Check @('--preview', '--data-dir', ('"' + (Join-Path $tokuResults 'radar-state') + '"'), '--radar-check-dir', ('"' + (Join-Path $tokuResults 'radar') + '"'))
Run-Check @('--preview', '--data-dir', ('"' + (Join-Path $tokuResults 'intel-state') + '"'), '--intel-check-dir', ('"' + (Join-Path $tokuResults 'intel') + '"'))
Run-Check @('--preview', '--data-dir', ('"' + (Join-Path $tokuResults 'clock-state') + '"'), '--clock-check-dir', ('"' + (Join-Path $tokuResults 'clock') + '"'))
foreach ($tokuReport in @('service-checks.json', 'file-deck\file-deck-checks.json', 'disk-deck\disk-deck-checks.json', 'monitor-metrics.json', 'globe-checks.json', 'monitors\monitor-checks.json', 'native\ui-checks.json', 'preview\ui-checks.json', 'modules\module-checks.json', 'crt\crt-checks.json', 'layout\layout-checks.json', 'updates\update-ui-checks.json', 'radar\radar-ui-checks.json', 'intel\intel-checks.json', 'clock\clock-checks.json')) {
    $tokuResult = Get-Content -LiteralPath (Join-Path $tokuResults $tokuReport) -Raw | ConvertFrom-Json
    if ($tokuResult.passed -ne $true) { throw "Failed report: $tokuReport" }
}
Write-Output 'PASS: Japanese/English, service, File Deck, Disk Deck, native UI read-only, simulated UI, module buttons, CRT controls/rendering, module layout, updater, Security Radar, Intel Stream, Clock/Nemumaru and startup path/bounds checks.'
