<#
.SYNOPSIS
  Installs or updates the RDP Launcher host helper on the computer you connect TO (the laptop).

.DESCRIPTION
  - Copies RdpLauncherHost.exe to "C:\Program Files\RdpLauncherHost" (downloads the latest
    release from GitHub unless the exe sits next to this script).
  - Creates a pairing key the first time (kept on updates) in C:\ProgramData\RdpLauncherHost,
    readable only by SYSTEM and Administrators.
  - Registers a scheduled task that starts the helper at boot as SYSTEM.
  - Opens the helper port in Windows Firewall for Private networks only.
  - Prints the pairing key, IP addresses and MAC addresses to enter in the client app.

  Run again at any time to update. Run from an elevated PowerShell:
    powershell -ExecutionPolicy Bypass -File .\install-host.ps1

.PARAMETER Port            Helper port (default 47800).
.PARAMETER NewKey          Replace the pairing key (clients must be re-paired).
.PARAMETER EnableRdp       Also turn on Remote Desktop and its firewall rules.
.PARAMETER AllowAnyRemoteApp  Let RemoteApp mode start any program (needed for RemoteApp profiles).
.PARAMETER ShowKey         Only print the current key and addresses.
#>
[CmdletBinding()]
param(
    [int]$Port = 47800,
    [switch]$NewKey,
    [switch]$EnableRdp,
    [switch]$AllowAnyRemoteApp,
    [switch]$ShowKey
)

$ErrorActionPreference = 'Stop'
$Repo       = 'IxSOFAxKing/rdp-launcher'
$TaskName   = 'RDP Launcher Host Helper'
$InstallDir = Join-Path $env:ProgramFiles 'RdpLauncherHost'
$DataDir    = Join-Path $env:ProgramData 'RdpLauncherHost'
$ExePath    = Join-Path $InstallDir 'RdpLauncherHost.exe'
$ConfigPath = Join-Path $DataDir 'config.json'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error 'Please run this script from an elevated (Run as administrator) PowerShell.'
}

function Show-PairingInfo {
    $cfg = Get-Content $ConfigPath -Raw | ConvertFrom-Json
    Write-Host ''
    Write-Host '=== Enter these in RDP Launcher (profile > Host helper) ===' -ForegroundColor Cyan
    Write-Host ("Pairing key : {0}" -f $cfg.key) -ForegroundColor Yellow
    Write-Host ("Port        : {0}" -f $cfg.port)
    Write-Host ("Computer    : {0}" -f $env:COMPUTERNAME)
    Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway -and $_.NetAdapter.Status -eq 'Up' } | ForEach-Object {
        Write-Host ("Network     : {0}  IP {1}  MAC {2}" -f $_.InterfaceAlias, $_.IPv4Address.IPAddress, $_.NetAdapter.MacAddress)
    }
    Write-Host '(Use the MAC of the wired adapter for Wake-on-LAN.)'
    Write-Host ''
}

if ($ShowKey) {
    if (-not (Test-Path $ConfigPath)) { Write-Error 'The helper is not installed yet.' }
    Show-PairingInfo
    return
}

# Windows Home can't host Remote Desktop.
$edition = (Get-CimInstance Win32_OperatingSystem).Caption
if ($edition -match 'Home') {
    Write-Warning "$edition can't accept Remote Desktop connections. You need Windows Pro or higher on this computer."
}

# 1. Get the exe
$localExe = Join-Path $PSScriptRoot 'RdpLauncherHost.exe'
$tempExe = Join-Path $env:TEMP 'RdpLauncherHost.download.exe'
if (Test-Path $localExe) {
    $source = $localExe
    Write-Host "Using $localExe"
} else {
    $url = "https://github.com/$Repo/releases/latest/download/RdpLauncherHost.exe"
    Write-Host "Downloading $url"
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $url -OutFile $tempExe -UseBasicParsing
    $source = $tempExe
}

# 2. Stop a running copy, then install
$existing = Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
if ($existing) {
    Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
}
Get-Process RdpLauncherHost -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item $source $ExePath -Force
if ($source -eq $tempExe) { Remove-Item $tempExe -Force }
Write-Host ("Installed version {0}" -f (& $ExePath --version))

# 3. Config + key, locked down to SYSTEM and Administrators
New-Item -ItemType Directory -Force -Path $DataDir | Out-Null
$acl = New-Object Security.AccessControl.DirectorySecurity
$acl.SetAccessRuleProtection($true, $false)
foreach ($sid in 'S-1-5-18', 'S-1-5-32-544') {   # SYSTEM, Administrators
    $id = New-Object Security.Principal.SecurityIdentifier($sid)
    $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($id, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')))
}
Set-Acl -Path $DataDir -AclObject $acl

$key = $null
if ((Test-Path $ConfigPath) -and -not $NewKey) {
    $key = (Get-Content $ConfigPath -Raw | ConvertFrom-Json).key
}
if (-not $key) {
    $bytes = New-Object byte[] 32
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $key = [Convert]::ToBase64String($bytes)
    Write-Host 'Created a new pairing key.'
}
@{ port = $Port; key = $key } | ConvertTo-Json | Set-Content -Path $ConfigPath -Encoding UTF8

# 4. Scheduled task: at boot, as SYSTEM, restart on failure
$action    = New-ScheduledTaskAction -Execute $ExePath
$trigger   = New-ScheduledTaskTrigger -AtStartup
$taskUser  = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
$settings  = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
               -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero) `
               -StartWhenAvailable -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $taskUser -Settings $settings `
    -Description 'RDP Launcher host helper (leave-unlocked disconnect, status).' -Force | Out-Null

# 5. Firewall (Private networks only)
$ruleName = 'RDP Launcher Host Helper'
Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Protocol TCP -LocalPort $Port `
    -Program $ExePath -Action Allow -Profile Private | Out-Null

# 6. Optional: enable Remote Desktop
if ($EnableRdp) {
    Set-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server' -Name fDenyTSConnections -Value 0
    Enable-NetFirewallRule -DisplayGroup 'Remote Desktop' -ErrorAction SilentlyContinue
    Write-Host 'Remote Desktop enabled.'
}

# 7. Optional: allow RemoteApp to launch any program
if ($AllowAnyRemoteApp) {
    $p = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Terminal Server\TSAppAllowList'
    New-Item -Path $p -Force | Out-Null
    Set-ItemProperty -Path $p -Name fDisabledAllowList -Value 1 -Type DWord
    Write-Host 'RemoteApp can now start any program on this computer.'
}

Start-ScheduledTask -TaskName $TaskName
Start-Sleep -Seconds 2
$running = (Get-ScheduledTask -TaskName $TaskName).State
Write-Host "Helper task state: $running"
$net = Get-NetConnectionProfile -ErrorAction SilentlyContinue | Where-Object NetworkCategory -ne 'Private'
if ($net) {
    Write-Warning ("These networks are not marked Private, so the helper port is closed on them: {0}" -f (($net | ForEach-Object InterfaceAlias) -join ', '))
}
Show-PairingInfo
