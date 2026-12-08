# Lab configuration: every path and per-machine setting the lab scripts use.
#
# How to use it:
#   1. Copy this file to lab\config.ps1 (Git ignores config.ps1) and edit the values in your copy.
#   2. Or leave this file as it is and set environment variables instead. Each setting below names its variable.
#      LabCommon.ps1 loads this file only when lab\config.ps1 is missing and MPLAB_ROOT is set; without MPLAB_ROOT
#      it stops, so the default D:\RimWorldLab below never gets used by accident.
# LabCommon.ps1 defines Get-LabSetting and $LabRepoDir (this lab folder) before it loads this file.

# --- Lab layout -------------------------------------------------------------------------------------------------
# Lab root. The default layout below it:
#   game\        a copy of RimWorld that only the lab uses. Never your real install: the lab scripts refuse a
#                $LabGame or $LabExe in a steamapps\common folder.
#   runs\        one folder per run (logs, summaries, state dumps, desync reports)
#   data\        mod_index.json, test config templates and saves to load
#   labmods\     local mods that you copy in by hand for tests
#   buildmods\   your own mods under test, and the lab copy of Multiplayer (see docs/lab-reference.md, MpWmiPatch).
#                When several folders hold the same mod, Test-PreferredModFolder in LabCommon.ps1 picks the copy.
$LabRoot                = Get-LabSetting 'MPLAB_ROOT'                     'D:\RimWorldLab'
$LabGame                = Get-LabSetting 'MPLAB_GAME'                     (Join-Path $LabRoot 'game')
$LabRuns                = Get-LabSetting 'MPLAB_RUNS'                     (Join-Path $LabRoot 'runs')
$LabModIndexAndSavesDir = Get-LabSetting 'MPLAB_MOD_INDEX_AND_SAVES_DIR'  (Join-Path $LabRoot 'data')
$LabManualModsDir       = Get-LabSetting 'MPLAB_MANUAL_MODS_DIR'          (Join-Path $LabRoot 'labmods')
$LabOwnModsDir          = Get-LabSetting 'MPLAB_OWN_MODS_DIR'             (Join-Path $LabRoot 'buildmods')

# Game executable inside $LabGame.
$LabExe          = Get-LabSetting 'MPLAB_EXE'            (Join-Path $LabGame 'RimWorldWin64.exe')

# --- Mod sources ----------------------------------------------------------------------------------------------
# RimWorld's Steam Workshop content folder (app id 294100). The scripts find mods there by their About.xml packageId.
$WorkshopDir         = Get-LabSetting 'MPLAB_WORKSHOP'          'C:\Program Files (x86)\Steam\steamapps\workshop\content\294100'
# Optional Workshop content folder of steamcmd (the command-line Steam client), for the Workshop items that you
# download with steamcmd instead of the Steam client, for example on a PC without a Steam login.
$SteamCmdWorkshopDir = Get-LabSetting 'MPLAB_STEAMCMD_WORKSHOP' (Join-Path $LabRoot 'tools\steamcmd\steamapps\workshop\content\294100')

# The harness mod folder (About\About.xml, LoadFolders.xml, 1.6\Assemblies\MpLabHarness.dll).
# Default: the skeleton in this repository. The harness build writes its DLLs there (lab\harness\Directory.Build.props).
$HarnessModDir = Get-LabSetting 'MPLAB_HARNESS_MOD' (Join-Path $LabRepoDir 'harness\mod\MpLabHarness')

# --- Game settings for lab instances --------------------------------------------------------------------------
# Optional folder with Config files (Prefs.xml, mod settings) that a runner copies into each game's save data folder.
# A runner's -ConfigDir parameter overrides it. Run-Play.ps1 copies $RealConfigDir instead.
$LabTestConfigDir = Get-LabSetting 'MPLAB_TESTCONFIG' (Join-Path $LabModIndexAndSavesDir 'testconfig\Config')
# Language folder name for the lab games, for example 'German (Deutsch)'. Empty means the game default.
# A runner's -Language parameter overrides it.
$LabLanguage = Get-LabSetting 'MPLAB_LANGUAGE' ''
# Your real game's Config folder. Run-Play.ps1 only reads it, so you keep your own key bindings and prefs.
$RealConfigDir = Get-LabSetting 'MPLAB_REAL_CONFIG' (Join-Path $env:USERPROFILE 'AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Config')

# --- Runners ----------------------------------------------------------------------------------------------------
# Real minutes that a runner waits for the host's server. Raise it for a pack that takes longer to load.
$LabHostStartTimeoutMinutes = Get-LabSetting 'MPLAB_HOST_START_TIMEOUT_MINUTES' '15'

# --- Mac host for Run-MacTest.ps1 (optional: only if you test against a Mac) ------------------------------------
# The Mac's SSH target, in the form user@host. It needs key-based login, because the script uses BatchMode.
$MacSsh        = Get-LabSetting 'MPLAB_MAC_SSH'          ''
# The Mac's LAN address or host name. The local client connects to it.
$MacLanAddress = Get-LabSetting 'MPLAB_MAC_LAN_ADDRESS'  ''
# Lab folder on the Mac. Use a full path: the host runs from a subfolder, so a relative path would resolve from there.
# The single quotes keep $HOME for the Mac's shell.
$MacLabDir     = Get-LabSetting 'MPLAB_MAC_LAB_DIR'      '$HOME/rwlab'
# RimWorld app folder and executable on the Mac. The lab puts the harness and the lab copy of Multiplayer into
# $MacAppDir/Mods, so we recommend a separate copy of RimWorld.app for the lab.
# Warning: the default below is the real install, the game you play. If you keep it, move the lab files out and
# your own Multiplayer back after every test.
$MacAppDir     = Get-LabSetting 'MPLAB_MAC_APP_DIR'      '/Applications/RimWorld.app'
$MacExe        = Get-LabSetting 'MPLAB_MAC_EXE'          "$MacAppDir/Contents/MacOS/RimWorld by Ludeon Studios"
