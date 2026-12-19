<#
.SYNOPSIS
  Removes the RDP Launcher host helper. Run from an elevated PowerShell.
.PARAMETER KeepConfig  Keep the pairing key in C:\ProgramData\RdpLauncherHost.
#>
param([switch]$KeepConfig)
$ErrorActionPreference = 'Stop'
$TaskName = 'RDP Launcher Host Helper'

Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue
Get-Process RdpLauncherHost -ErrorAction SilentlyContinue | Stop-Process -Force
Get-NetFirewallRule -DisplayName 'RDP Launcher Host Helper' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
Remove-Item (Join-Path $env:ProgramFiles 'RdpLauncherHost') -Recurse -Force -ErrorAction SilentlyContinue
if (-not $KeepConfig) {
    Remove-Item (Join-Path $env:ProgramData 'RdpLauncherHost') -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host 'RDP Launcher host helper removed.'
