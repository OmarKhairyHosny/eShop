<#
.SYNOPSIS
  Turns the repository's git hooks (scripts/hooks) on or off for this clone.

.EXAMPLE
  powershell -File scripts/install-hooks.ps1             # on
  powershell -File scripts/install-hooks.ps1 -Uninstall  # off
#>
param([switch]$Uninstall)

$ErrorActionPreference = 'Stop'
$top = & git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0) { Write-Error 'not inside a git repository'; exit 2 }
Set-Location -LiteralPath $top

if ($Uninstall) {
    & git config --local --unset core.hooksPath
    if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 5) { Write-Error "git config failed (exit $LASTEXITCODE)"; exit 1 }
    Write-Host 'git hooks from scripts/hooks are off for this clone.'
} else {
    & git config --local core.hooksPath scripts/hooks
    if ($LASTEXITCODE -ne 0) { Write-Error "git config failed (exit $LASTEXITCODE)"; exit 1 }
    Write-Host 'git hooks from scripts/hooks are on for this clone (core.hooksPath=scripts/hooks).'
}
exit 0
