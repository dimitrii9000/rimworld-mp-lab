<#
.SYNOPSIS
  Runs an automated RimWorld Multiplayer soak test on this PC: a host, an optional arbiter and N headless bot clients.
.DESCRIPTION
  The script makes the mod junctions, adds the harness mod ($HarnessPackageId) at the end of the mod list and starts
  the host. It waits for the host's server for up to $LabHostStartTimeoutMinutes minutes (set in lab\config.ps1), then
  starts the clients. When every game has quit, it writes result.txt into the run folder.
  It prints "RUNDIR <run folder>" right after it creates the run folder, and again at the end.
.PARAMETER RunName
  Run name. The run folder is $LabRuns\<RunName>-<yyyyMMdd-HHmmss>.
.PARAMETER Profile
  Profile file: one packageId per line, in load order (Core and DLC included). Text after # is a comment.
.PARAMETER Ticks
  Played ticks before the host stops the run. 60,000 ticks are one in-game day.
.PARAMETER Clients
  Number of bot clients. 0 runs the host alone.
.PARAMETER Speed
  Game speed that the host and the clients vote for: 0 paused, 1 normal, 2 fast, 3 superfast, 4 ultrafast.
.PARAMETER TimeoutMin
  Real minutes after which the harness ends the run, loading time included. The script kills the games that still
  run after TimeoutMin + 5 minutes.
.PARAMETER Arbiter
  Start the Multiplayer arbiter next to the host.
.PARAMETER Async
  Turn on the server setting "async time".
.PARAMETER Multifaction
  Turn on the server setting "multifaction".
.PARAMETER Kit
  Make the host spawn the test kit (modded buildings, items and extra colonists) before it starts the server.
.PARAMETER KitColonists
  Number of extra colonists in the kit.
.PARAMETER Fuzz
  Real seconds between two fuzz clicks on the host and on each client. 0 or less turns the fuzz off.
.PARAMETER FuzzModOnly
  Make the fuzz prefer gizmos from mod assemblies.
.PARAMETER Rejoin
  Make a client rejoin about 12 real seconds after a desync.
.PARAMETER Graphics
  Run the host in a window instead of headless.
.PARAMETER ClientGraphics
  Run client 1 in a window instead of headless.
.PARAMETER ClientRes
  Window size for -Graphics and -ClientGraphics, for example 1024x768.
.PARAMETER ConfigDir
  Folder whose files the script copies into each game's Config folder. Default: $LabTestConfigDir. If the folder
  doesn't exist, nothing is copied.
.PARAMETER Seed
  Seed for the world, the kit order, the fuzz and the events deck.
.PARAMETER Port
  The host's port on 127.0.0.1. Give every parallel run its own port.
.PARAMETER Scenario
  Scenario names separated by commas, for example caravan,events. docs/lab-reference.md (Scenarios) lists them.
.PARAMETER Language
  Language folder name, for example 'German (Deutsch)'. Default: $LabLanguage.
.PARAMETER Load
  Path to a Multiplayer save (.zip) that the host hosts instead of a new colony.
.PARAMETER VehMode
  Caravan scenario only. 'ui' (the default) uses Vehicle Framework's seat dialog, and 'auto' skips it.
.PARAMETER ForceRejoin
  Comma-separated played-tick marks. Client 1 rejoins at each mark.
.PARAMETER StateDump
  Make each peer write a state snapshot every N game ticks. 0 turns it off.
.PARAMETER Extra
  Comma-separated extra harness arguments for every game, for example '-labloadlog,-labslow'. A value can't
  contain a comma.
.PARAMETER MapUpdate
  Make the host and the clients run the map update and a camera as if each were a separate player's PC
  (-labmapupdate).
.EXAMPLE
  .\Run-LabTest.ps1 -RunName smoke -Profile ..\profiles\example-minimal.txt -Ticks 60000 -Clients 1
.EXAMPLE
  .\Run-LabTest.ps1 -RunName soak1 -Profile ..\profiles\mypack.txt -Ticks 120000 -Speed 4 -Arbiter -Kit -Fuzz 0.8 -Rejoin -ForceRejoin '40000,80000' -StateDump 2000 -Port 31600
#>
param(
    [Parameter(Mandatory)] [string]$RunName,
    [Parameter(Mandatory)] [string]$Profile,
    [int]$Ticks = 60000,
    [int]$Clients = 1,
    [int]$Speed = 3,
    [int]$TimeoutMin = 45,
    [switch]$Arbiter,
    [switch]$Async,
    [switch]$Multifaction,
    [switch]$Kit,
    [int]$KitColonists = 6,
    [double]$Fuzz = -1,
    [switch]$FuzzModOnly,
    [switch]$Rejoin,
    [switch]$Graphics,
    [switch]$ClientGraphics,
    [string]$ClientRes = "1024x768",
    [string]$ConfigDir = "",
    [string]$Seed = "mplab",
    [int]$Port = 30577,
    [string[]]$Scenario = @(),
    [string]$Language = "",
    [string]$Load = "",
    [string]$VehMode = "",
    [string]$ForceRejoin = "",
    [int]$StateDump = 0,
    [string]$Extra = "",
    [switch]$MapUpdate
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\LabCommon.ps1"
if (-not $Language) { $Language = $LabLanguage }
if (-not $PSBoundParameters.ContainsKey('ConfigDir')) { $ConfigDir = $LabTestConfigDir }
if ($Load) { $Load = ConvertTo-LabFullPath $Load }
$runDir = New-LabRunDir $RunName
# Printed now and again at the end, so whoever watches the run can find its folder while it runs.
"RUNDIR $runDir"
$runFile = Join-Path $runDir $LabRunnerLogFileName
$resultFile = Join-Path $runDir 'result.txt'
$mods = Install-LabProfileMods $Profile $runDir
$botPrefs = Get-LabBotPrefs $Language

# Returns the window arguments of an instance: a window of $ClientRes, or headless.
function Get-WindowArgs([bool]$Windowed) {
    if (-not $Windowed) { return $LabHeadlessArgs }
    $size = $ClientRes.Split('x')
    return @('-screen-width', $size[0], '-screen-height', $size[1], '-screen-fullscreen', '0')
}

# The harness settings of every instance. The arbiter takes these shared settings too (Set-LabArbiterEnvironment).
$shared = [ordered]@{
    out = $runDir; ticks = $Ticks; speed = $Speed; timeout = $TimeoutMin; port = $Port; seed = $Seed
    scenario = ($Scenario -join ','); vehmode = $VehMode; statedump = $(if ($StateDump -gt 0) { $StateDump })
    mapupdate = $MapUpdate.IsPresent; fuzz = $(if ($Fuzz -gt 0) { $Fuzz }); fuzzmod = ($Fuzz -gt 0 -and $FuzzModOnly.IsPresent)
}
$extraArgs = @($Extra -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })

$processes = @()
$hostSaveData = New-LabSaveData "$runDir\sd_host" $mods $ConfigDir $botPrefs
$hostSettings = [ordered]@{
    host = $true; load = $Load; players = 1 + $Clients + $(if ($Arbiter) { 1 } else { 0 }); arbiter = $Arbiter.IsPresent
    async = $Async.IsPresent; mf = $Multifaction.IsPresent; kit = $Kit.IsPresent; kitcolonists = $(if ($Kit) { $KitColonists })
}
$hostArgs = New-LabInstanceArgs -Role 'host' -SaveDataDir $hostSaveData -LogFile "$runDir\host_player.log" -UserName 'HostBot' `
    -Settings $shared, $hostSettings -WindowArgs (Get-WindowArgs $Graphics.IsPresent) -ExtraArgs $extraArgs
"HOST args: $($hostArgs -join ' ')" | Out-File $runFile
Set-LabArbiterEnvironment $shared $extraArgs
$processes += Start-LabInstance $hostArgs $runDir

# Wait until the host listens.
$hostEvents = "$runDir\host_events.log"
$deadline = (Get-Date).AddMinutes($LabHostStartTimeoutMinutes)
$hostStarted = $false
while ((Get-Date) -lt $deadline -and -not $hostStarted -and -not $processes[0].HasExited) {
    Start-Sleep -Seconds 5
    $hostStarted = Test-LabHostListening $hostEvents
}
# The host can write the line and quit between two checks.
if (-not $hostStarted) { $hostStarted = Test-LabHostListening $hostEvents }
if (-not $hostStarted) {
    "HOST FAILED to start a server" | Tee-Object -Append $runFile
} else {
    Start-Sleep -Seconds 10
    for ($i = 1; $i -le $Clients; $i++) {
        $role = "client$i"
        $saveData = New-LabSaveData "$runDir\sd_$role" $mods $ConfigDir $botPrefs
        $clientSettings = [ordered]@{ rejoin = $Rejoin.IsPresent; forcerejoin = $(if ($i -eq 1) { $ForceRejoin }) }
        $clientArgs = New-LabInstanceArgs -Role $role -SaveDataDir $saveData -LogFile "$runDir\${role}_player.log" -UserName "Bot$i" `
            -Connect "127.0.0.1:$Port" -Settings $shared, $clientSettings -WindowArgs (Get-WindowArgs ($ClientGraphics.IsPresent -and $i -eq 1)) -ExtraArgs $extraArgs
        "CLIENT args: $($clientArgs -join ' ')" | Out-File -Append $runFile
        $processes += Start-LabInstance $clientArgs $runDir
        Start-Sleep -Seconds 5
    }
}

# Wait until every instance quits by itself, or until the global timeout.
$deadline = (Get-Date).AddMinutes($TimeoutMin + 5)
while ((Get-Date) -lt $deadline -and ($processes | Where-Object { -not $_.HasExited })) { Start-Sleep -Seconds 10 }
$processes | Where-Object { -not $_.HasExited } | ForEach-Object { "killing $($_.Id)" | Out-File -Append $runFile; Stop-Process -Id $_.Id -Force }
# The arbiter is a child process of the host. Its command line holds the run folder too.
$exeName = Split-Path $LabExe -Leaf
Get-CimInstance Win32_Process -Filter "Name='$exeName'" | Where-Object { $_.CommandLine -like "*$runDir*" } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }

# --- Collect results -------------------------------------------------------------------------
$desyncDirs = Get-ChildItem $runDir -Recurse -Directory -Filter 'MpDesyncs' -ErrorAction SilentlyContinue
"=== RESULT $RunName ===" | Tee-Object -Append $resultFile
Get-ChildItem $runDir -Filter '*_summary.txt' | ForEach-Object { "--- $($_.Name)"; Get-Content $_.FullName } | Tee-Object -Append $resultFile
# docs/lab-reference.md (The run folder) lists these event lines. LabRunLoop, the kit, LabScenarios and LabWorldTickLines
# write them.
$resultLinePattern = '\] (DESYNC #|HARNESS EXCEPTION|KIT |FINISH |' + [regex]::Escape($LabHostStartedMarker) + '|\S+ FAIL |\S+ tick patch failed |\S+ line failed )'
Get-ChildItem $runDir -Filter '*_events.log' | ForEach-Object { Select-String -Path $_.FullName -CaseSensitive -Pattern $resultLinePattern } | ForEach-Object { $_.Line } | Tee-Object -Append $resultFile
if ($desyncDirs) {
    $reports = $desyncDirs | ForEach-Object { Get-ChildItem $_.FullName } | ForEach-Object { $_.FullName }
    "desync reports: " + ($reports -join '; ') | Tee-Object -Append $resultFile
}
"RUNDIR $runDir"
