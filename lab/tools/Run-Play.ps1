<#
.SYNOPSIS
  You play a windowed client against a headless host and an arbiter on this PC, which host a copy of a Multiplayer
  save. The harness only records.
.DESCRIPTION
  The harness runs in record-only mode (-labplay): no bots, no votes, no rejoins and no quit. It records interface
  actions, sent commands, errors with stacks, state dumps and desyncs. The host loads -Load and hosts it on
  127.0.0.1:<Port>. Both games copy the -ConfigDir folder.
  The script makes the profile's mod junctions, prints "RUNDIR <run folder>", and returns after both games start.
  Close the client window to end the session, then stop the host (its process id is in run.txt).
.PARAMETER RunName
  Run name. The run folder is $LabRuns\<RunName>-<yyyyMMdd-HHmmss>.
.PARAMETER Load
  Path to the Multiplayer save (.zip) for the host to host.
.PARAMETER Profile
  Profile file: one packageId per line, in load order.
.PARAMETER Port
  The host's port on 127.0.0.1.
.PARAMETER StateDump
  Make each peer write a state snapshot every N game ticks. 0 turns it off.
.PARAMETER ConfigDir
  Folder whose files the script copies into both games' Config folders. Default: $RealConfigDir, your real game's
  Config folder, which the script only reads.
.PARAMETER NoArbiter
  Don't start an arbiter.
.PARAMETER ClientDelay
  Real seconds between the host's start and the client's start. The host must load the save in this time.
.PARAMETER PlayerName
  Your Multiplayer user name.
.EXAMPLE
  .\Run-Play.ps1 -Profile ..\profiles\mypack.txt -Load D:\RimWorldLab\data\saves\colony.zip
.EXAMPLE
  .\Run-Play.ps1 -Profile ..\profiles\mypack.txt -Load D:\RimWorldLab\data\saves\colony.zip -NoArbiter -StateDump 2000 -ClientDelay 100 -Port 31802
#>
param(
    [string]$RunName = 'play',
    [Parameter(Mandatory)] [string]$Load,
    [Parameter(Mandatory)] [string]$Profile,
    [int]$Port = 31800,
    [int]$StateDump = 2000,
    [string]$ConfigDir = '',
    [switch]$NoArbiter,
    [int]$ClientDelay = 150,
    [string]$PlayerName = 'Player'
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\LabCommon.ps1"
if (-not $PSBoundParameters.ContainsKey('ConfigDir')) { $ConfigDir = $RealConfigDir }
$Load = ConvertTo-LabFullPath $Load
$runDir = New-LabRunDir $RunName
# Printed at once, so whoever watches the session can find its folder while the host loads.
"RUNDIR $runDir"
$mods = Install-LabProfileMods $Profile $runDir

# The player keeps the own prefs. The lab only keeps the game running in the background and never pausing on an error.
$playerPrefs = [ordered]@{ runInBackground = 'True'; pauseOnError = 'False'; resetModsConfigOnCrash = 'False' }
# The headless host is also muted.
$hostPrefs = Get-LabMutedPrefs
$playerPrefs.Keys | ForEach-Object { $hostPrefs[$_] = $playerPrefs[$_] }

# The harness settings of every instance. The arbiter takes these shared settings too (Set-LabArbiterEnvironment).
$shared = [ordered]@{ play = $true; out = $runDir; port = $Port; statedump = $StateDump }
$hostSaveData = New-LabSaveData "$runDir\sd_host" $mods $ConfigDir $hostPrefs
$hostSettings = [ordered]@{ host = $true; load = $Load; arbiter = -not $NoArbiter.IsPresent }
$hostArgs = New-LabInstanceArgs -Role 'host' -SaveDataDir $hostSaveData -LogFile "$runDir\host_player.log" -UserName 'HostBot' -Settings $shared, $hostSettings
Set-LabArbiterEnvironment $shared
$hostProcess = Start-LabInstance $hostArgs $runDir
Start-Sleep $ClientDelay
$clientSaveData = New-LabSaveData "$runDir\sd_client1" $mods $ConfigDir $playerPrefs
$clientArgs = New-LabInstanceArgs -Role 'client1' -SaveDataDir $clientSaveData -LogFile "$runDir\client1_player.log" -UserName $PlayerName `
    -Connect "127.0.0.1:$Port" -Settings $shared -WindowArgs @('-disable-compute-shaders')
$clientProcess = Start-LabInstance $clientArgs $runDir
$runFile = Join-Path $runDir $LabRunnerLogFileName
"host $($hostProcess.Id) client $($clientProcess.Id) run $runDir" | Tee-Object $runFile
