param(
    [string]$Exe = (Join-Path (Split-Path -Parent $PSScriptRoot) 'DailyPlan.exe')
)

# Remove Mark-of-the-Web / Zone.Identifier so Windows does not show the
# "Windows protected your PC" SmartScreen prompt for this locally built app.
# This only touches this exe; it does not change system security settings.
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Exe) {
    try { Unblock-File -LiteralPath $Exe -ErrorAction SilentlyContinue } catch { }
    try { Remove-Item -LiteralPath ($Exe + ':Zone.Identifier') -Force -ErrorAction SilentlyContinue } catch { }
    # Low-integrity exe files (inherited from a sandbox workspace) run as low-integrity processes,
    # which Explorer ignores for tray icons and which cannot write HKCU\...\Run.
    try { & icacls.exe $Exe /setintegritylevel M | Out-Null } catch { }
    $streams = @(Get-Item -LiteralPath $Exe -Stream * | Select-Object -ExpandProperty Stream)
    Write-Output ('unblocked: {0}  streams={1}  integrity=Medium' -f (Split-Path -Leaf $Exe), ($streams -join ','))
}
