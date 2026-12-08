<#
.SYNOPSIS
  Checks that a Mac and this Windows PC simulate the same game: a headless host on the Mac (started over SSH) and a
  headless bot client here.
.DESCRIPTION
  Different operating system, different CPU architecture: do both computers end up with the same game state? After
  the run, compare the snapshots with "statediff.py <run folder> host client1 --all-sessions".
  docs/windows-and-mac.md (Cross-test with the lab) walks through the setup and the cleanup.

  What you prepare by hand before the first run:
    * SSH key login from this PC to the Mac (Remote Login on the Mac). The script uses BatchMode, so it can't type a
      password. Set $MacSsh and $MacLanAddress in lab\config.ps1.
    * In the Mac game's Mods folder ($MacAppDir/Mods): the same mods as your profile, byte-identical, including the
      harness mod, the same lab copy of Multiplayer that this PC uses, and your sync-fix mod with the ARM trace fix.
      The script neither copies nor checks mod files; use hash_mods.py to compare both Mods folders. We recommend a
      separate copy of RimWorld.app for the lab, because the default $MacAppDir is the real install.
    * $MacLabDir/sd/Config on the Mac with Prefs.xml and ModsConfig.xml. ModsConfig.xml lists the profile's mods in
      the same order, with the harness last. The script doesn't write either file on the Mac; it only sets the
      volumes in Prefs.xml to 0. It stops before it starts the host if either file is missing.
    * The Mac's firewall must let the game accept connections on -Port, because the host listens on 0.0.0.0
      (-labbind). This PC only connects out, so its firewall needs no change.
    * For -Load: the save file inside $MacLabDir.

  What the script does:
    1. It mutes the Mac's game (every volume in Prefs.xml set to 0).
    2. It starts the host with caffeinate, so the Mac doesn't sleep.
    3. It waits for the host's start line for up to $LabHostStartTimeoutMinutes minutes (set in lab\config.ps1),
       then starts the local client.
    4. After the client quits, it copies the Mac's output folder into the local run folder.
  It prints "RUNDIR <run folder>" right after it creates the local run folder, and "done <run folder>" at the end.
.PARAMETER RunName
  Run name. The local run folder is $LabRuns\mac_<RunName>-<yyyyMMdd-HHmmss>. The output folder on the Mac is
  $MacLabDir/out_<local run folder name>, new for each run.
.PARAMETER Profile
  Local profile file: one packageId per line, in load order. The Mac must have the same mods.
.PARAMETER Ticks
  Played ticks before the host stops the run. 60,000 ticks are one in-game day.
.PARAMETER Seed
  Seed for the world, the kit order, the fuzz and the events deck.
.PARAMETER Port
  The host's port on the Mac.
.PARAMETER Scenario
  Scenario names separated by commas, as in Run-LabTest.ps1.
.PARAMETER TimeoutMin
  Real minutes after which the harness ends the run, loading time included. The script waits TimeoutMin + 20
  minutes for the local client.
.PARAMETER StateDump
  Make each peer write a state snapshot every N game ticks. 0 turns it off.
.PARAMETER ForceRejoin
  Comma-separated played-tick marks. The local client rejoins at each mark.
.PARAMETER Fuzz
  Real seconds between two fuzz clicks on each peer. 0 or less turns the fuzz off.
.PARAMETER Load
  Save file (.zip) inside $MacLabDir for the host to host. Empty: a new colony with the kit and 8 extra colonists.
.PARAMETER Language
  The local client's language folder name. Default: $LabLanguage. The Mac uses the Prefs in $MacLabDir/sd.
.PARAMETER ConfigDir
  Folder whose files the script copies into the local client's Config folder. Default: $LabTestConfigDir.
.EXAMPLE
  .\Run-MacTest.ps1 -Profile ..\profiles\mypack.txt -RunName cross1 -Ticks 30000
.EXAMPLE
  .\Run-MacTest.ps1 -Profile ..\profiles\mypack.txt -RunName cross2 -Ticks 120000 -ForceRejoin '40000,80000' -StateDump 2000 -Load colony.zip
#>
param(
    [string]$RunName = 'mac',
    [Parameter(Mandatory)] [string]$Profile,
    [int]$Ticks = 60000,
    [string]$Seed = 'mplab',
    [int]$Port = 31600,
    [string[]]$Scenario = @(),
    [int]$TimeoutMin = 120,
    [int]$StateDump = 2000,
    [string]$ForceRejoin = '20000,40000',
    [double]$Fuzz = 0.8,
    [string]$Load = '',
    [string]$Language = '',
    [string]$ConfigDir = ''
)
# 'Continue': PowerShell 5.1 turns the stderr lines of ssh into error records in some hosts, and 'Stop' would end the run.
$ErrorActionPreference = 'Continue'
. "$PSScriptRoot\LabCommon.ps1"
if (-not $MacSsh -or -not $MacLanAddress) { throw 'Set $MacSsh and $MacLanAddress in lab\config.ps1 (or MPLAB_MAC_SSH / MPLAB_MAC_LAN_ADDRESS).' }
if (-not $Language) { $Language = $LabLanguage }
if (-not $PSBoundParameters.ContainsKey('ConfigDir')) { $ConfigDir = $LabTestConfigDir }
$SshOptions = @('-o', 'BatchMode=yes', '-o', 'ConnectTimeout=10')
$runDir = New-LabRunDir $RunName 'mac_'
# Printed at once, so whoever watches the run can find its folder while it runs.
"RUNDIR $runDir"
$runFile = Join-Path $runDir $LabRunnerLogFileName
$mods = Install-LabProfileMods $Profile $runDir
$clientSaveData = New-LabSaveData "$runDir\sd_client1" $mods $ConfigDir (Get-LabBotPrefs $Language)
$OutputEncoding = New-Object Text.UTF8Encoding $false

# Runs bash text on the Mac and returns its output. The text goes through stdin: with inline ssh arguments,
# Windows strips the quotes and PowerShell expands $variables. tr and sed remove CR and a UTF-8 BOM.
function Invoke-MacBash([string]$BashText) {
    ("set -euo pipefail`n" + $BashText) | ssh @SshOptions $MacSsh "tr -d '\r' | sed '1s/^\xEF\xBB\xBF//' | bash -s"
}

# Copies the output folder of the Mac into the local run folder.
# cmd /c pipes the tar stream as bytes. A PowerShell 5.1 pipe between two programs re-encodes the bytes as text.
function Copy-MacRunOutput([string]$MacDir, [string]$LocalDir) {
    cmd /c "ssh $($SshOptions -join ' ') $MacSsh ""tar -cf - -C $MacDir ."" | tar -xf - -C `"$LocalDir`""
}

# Throws when the Mac's save data folder lacks Prefs.xml or ModsConfig.xml, or when SSH fails. Without Prefs.xml the
# host setup fails on the Mac, and the script would wait out the whole host start timeout.
function Assert-MacSaveDataReady {
    $macConfig = "$MacLabDir/sd/Config"
    $checkOutput = @(Invoke-MacBash @"
for f in "$macConfig/Prefs.xml" "$macConfig/ModsConfig.xml"; do [ -f "`$f" ] || echo "MISSING `$f"; done
echo checked
"@)
    if ($checkOutput -notcontains 'checked') {
        $message = "Can't check the Mac's lab folder over SSH ($MacSsh). Check that key login works with: ssh -o BatchMode=yes $MacSsh true"
    } else {
        $missing = @($checkOutput | Where-Object { "$_".StartsWith('MISSING ') } | ForEach-Object { "$_".Substring(8) })
        if (-not $missing.Count) { return }
        $message = "The Mac's save data folder isn't ready. Missing on the Mac: $($missing -join ', '). Put Prefs.xml and ModsConfig.xml into $macConfig (ModsConfig.xml lists the profile's mods in the same order, with the harness last), then run again. $runDir\sd_client1\Config holds this PC's copies to start from."
    }
    $message | Out-File -Append $runFile
    throw $message
}

# A new folder for each run. The host_events.log of an earlier run would show a started host before this host starts.
$macOut = "$MacLabDir/out_$(Split-Path $runDir -Leaf)"
# The harness settings of both peers (New-LabInstanceArgs).
$shared = [ordered]@{ ticks = $Ticks; speed = 4; timeout = $TimeoutMin; port = $Port; seed = $Seed; fuzz = $Fuzz; statedump = $StateDump; scenario = ($Scenario -join ',') }
$hostSettings = [ordered]@{
    host = $true; out = $macOut; bind = '0.0.0.0'; players = 2
    load = $(if ($Load) { "$MacLabDir/$Load" }); kit = -not $Load; kitcolonists = $(if (-not $Load) { 8 })
}
$hostArgs = New-LabInstanceArgs -Role 'host' -SaveDataDir "$MacLabDir/sd" -LogFile "$macOut/host_player.log" -UserName 'HostBot' -Settings $shared, $hostSettings
# The host command line goes over ssh as one bash line. Bash gets each argument in double quotes, so $HOME in the Mac paths still expands.
$hostLine = ($hostArgs | ForEach-Object { '"' + $_ + '"' }) -join ' '
$volumeKeys = (Get-LabMutedPrefs).Keys -join ' '
Assert-MacSaveDataReady
Invoke-MacBash @"
export PATH=/usr/bin:/bin:/usr/sbin:/sbin
mkdir -p "$macOut"
F=$MacLabDir/sd/Config/Prefs.xml
for v in $volumeKeys; do if grep -q "<`$v>" `$F; then sed -i "" "s|<`$v>[^<]*</`$v>|<`$v>0</`$v>|" `$F; else sed -i "" "s|</PrefsData>|<`$v>0</`$v></PrefsData>|" `$F; fi; done
grep -c "<volumeMaster>0<" `$F || true
cd "$macOut"
nohup caffeinate -i "$MacExe" $hostLine > /dev/null 2>&1 &
echo started
"@
$deadline = (Get-Date).AddMinutes($LabHostStartTimeoutMinutes)
$hostStarted = $false
while ((Get-Date) -lt $deadline -and -not $hostStarted) {
    Start-Sleep 15
    $count = Invoke-MacBash "/usr/bin/grep -c '$LabHostServerRunningText' `"$macOut/host_events.log`" 2>/dev/null || true"
    $hostStarted = "$count" -match '^[1-9]'
}
"host up: $hostStarted" | Tee-Object $runFile
if (-not $hostStarted) { return }
$clientSettings = [ordered]@{ out = $runDir; rejoin = $true; forcerejoin = $ForceRejoin }
$clientArgs = New-LabInstanceArgs -Role 'client1' -SaveDataDir $clientSaveData -LogFile "$runDir\client1_player.log" -UserName 'Bot1' `
    -Connect "${MacLanAddress}:$Port" -Settings $shared, $clientSettings
$client = Start-LabInstance $clientArgs $runDir
$client.WaitForExit(($TimeoutMin + 20) * 60000) | Out-Null
if (-not $client.HasExited) { Stop-Process $client -Force }
Start-Sleep 20
Copy-MacRunOutput $macOut $runDir
"done $runDir" | Tee-Object -Append $runFile
