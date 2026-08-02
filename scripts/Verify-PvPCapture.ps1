$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$service = Get-Content -LiteralPath (Join-Path $projectRoot 'src\PersonalCombatLog.Plugin\Services\CombatCaptureService.cs') -Raw
$window = Get-Content -LiteralPath (Join-Path $projectRoot 'src\PersonalCombatLog.Plugin\UI\CombatLogWindow.cs') -Raw
$readme = Get-Content -LiteralPath (Join-Path $projectRoot 'README.md') -Raw

foreach ($forbidden in 'PvPBlocked', 'PveConfirmationFrames', 'confirmedPveFrames', 'Im PvP deaktiviert') {
    if ($service.Contains($forbidden) -or $window.Contains($forbidden)) {
        throw "PvP capture contract contains forbidden gate marker: $forbidden"
    }
}

if ($service -match 'if\s*\(\s*(?:clientState\.IsPvP|IsPvPActive|isPvP)\s*\)') {
    throw 'CombatCaptureService must not conditionally block or alter capture based on PvP state.'
}
if ($service -notmatch 'IsPvPActive\s*=\s*clientState\.IsPvP') {
    throw 'PvP state must remain visible for diagnostics without gating capture.'
}
if ($service -notmatch 'Volatile\.Write\(ref captureBlocked, 0\)') {
    throw 'Capture must be enabled after successful hook startup.'
}
if ([regex]::Matches($service, 'Volatile\.Write\(ref captureBlocked, 1\)').Count -lt 2) {
    throw 'Lifecycle capture guards for dispose/runtime teardown must remain in place.'
}
if (-not $window.Contains('PvP-Erfassung läuft')) {
    throw 'The UI must expose active PvP capture state.'
}
if (-not $readme.Contains('PvE und PvP verwenden exakt dieselben vier persönlichen Filter')) {
    throw 'README must document the personal-only PvP scope.'
}

Write-Host 'Verified PvP capture contract.'
