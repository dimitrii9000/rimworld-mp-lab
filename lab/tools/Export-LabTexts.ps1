<#
.SYNOPSIS
  Loads a profile headless in single player, exports one language's translation texts and every load warning and
  error, then quits.
.DESCRIPTION
  Starts one game with -labexporttexts -labloadlog. No Multiplayer session starts.
  A text counts as untranslated when it's identical to the English text. With the default language (English), you
  only get the load log. docs/lab-reference.md lists the output files.
  The script prints "RUNDIR <run folder>" right after it creates the run folder.
.PARAMETER RunName
  Run name. The run folder is $LabRuns\<RunName>-<yyyyMMdd-HHmmss>.
.PARAMETER Language
  Language folder name to export, for example 'German (Deutsch)'. Default: $LabLanguage.
.PARAMETER Profile
  Profile file: one packageId per line, in load order.
.PARAMETER ConfigDir
  Folder whose files the script copies into the game's Config folder. Default: $LabTestConfigDir.
.EXAMPLE
  .\Export-LabTexts.ps1 -Profile ..\profiles\mypack.txt -Language 'German (Deutsch)'
.EXAMPLE
  .\Export-LabTexts.ps1 -RunName texts-pl -Profile ..\profiles\mypack.txt -Language 'Polish (Polski)'
#>
param(
    [string]$RunName = 'texts',
    [string]$Language = '',
    [Parameter(Mandatory)] [string]$Profile,
    [string]$ConfigDir = ''
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\LabCommon.ps1"
if (-not $Language) { $Language = $LabLanguage }
if (-not $PSBoundParameters.ContainsKey('ConfigDir')) { $ConfigDir = $LabTestConfigDir }
# -labtimeout stops the game after this time. The script waits as long.
$timeoutMinutes = 15
$runDir = New-LabRunDir $RunName
# Printed at once, so whoever watches the export can find its folder while the game loads.
"RUNDIR $runDir"
$mods = Install-LabProfileMods $Profile $runDir
$saveData = New-LabSaveData "$runDir\sd" $mods $ConfigDir (Get-LabBotPrefs $Language)
$settings = [ordered]@{ exporttexts = $true; out = $runDir; timeout = $timeoutMinutes; loadlog = $true }
$process = Start-LabInstance (New-LabInstanceArgs -Role 'texts' -SaveDataDir $saveData -LogFile "$runDir\player.log" -Settings $settings) $runDir
if (-not $process.WaitForExit($timeoutMinutes * 60 * 1000)) { Stop-Process $process -Force; "TIMEOUT" }
$runDir
Get-ChildItem $runDir -Filter *.json | Select-Object Name, Length | Format-Table -AutoSize
Get-Content "$runDir\texts_events.log" | Select-String 'TEXTS|FINISH|EXCEPTION'
