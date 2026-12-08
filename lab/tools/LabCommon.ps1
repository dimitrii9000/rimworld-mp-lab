# Shared code of the lab scripts: the configuration, the mod index, the mod junctions, the save data folders, the
# arguments of a game instance and the game start.
# Dot-source it from a script in this folder:  . "$PSScriptRoot\LabCommon.ps1"

# The lab folder of this repository. config.example.ps1 builds its defaults from it.
$LabRepoDir = Split-Path $PSScriptRoot -Parent

# Returns the value of the environment variable, or the default when the variable is empty.
function Get-LabSetting([string]$EnvName, [string]$Default) {
    $value = [Environment]::GetEnvironmentVariable($EnvName)
    if ($value) { return $value } else { return $Default }
}

# Returns the text of a setting as a number. Throws for an empty text, for NaN and for each text that is not a positive, finite number.
function ConvertTo-LabPositiveNumber([string]$Text, [string]$EnvName) {
    $number = [double]::NaN
    $isNumber = [double]::TryParse($Text, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$number)
    if (-not ($isNumber -and $number -gt 0 -and -not [double]::IsInfinity($number))) {
        throw "$EnvName must be a positive number, not '$Text'. Set it in the environment or in $script:LabConfigFile."
    }
    return $number
}

# Returns the configuration file to load: MPLAB_CONFIG when it is set, else lab\config.ps1 when it exists, else
# lab\config.example.ps1, but only when MPLAB_ROOT is set. Without MPLAB_ROOT, the example's default lab folder
# (D:\RimWorldLab) would get run folders and a mod index on a PC whose lab lives somewhere else.
function Get-LabConfigFile {
    $configured = Get-LabSetting 'MPLAB_CONFIG' ''
    if ($configured) { return $configured }
    $userConfig = Join-Path $LabRepoDir 'config.ps1'
    if (Test-Path $userConfig) { return $userConfig }
    if (Get-LabSetting 'MPLAB_ROOT' '') { return (Join-Path $LabRepoDir 'config.example.ps1') }
    throw "No lab configuration: $userConfig is missing. Copy config.example.ps1 to config.ps1 in $LabRepoDir and set your paths in it. To use config.example.ps1 as it is, set the MPLAB_ROOT environment variable (and the other MPLAB_* variables it names) first."
}

# Throws when the lab game folder or the game executable lies in a Steam library's steamapps\common folder.
# The lab makes junctions in $LabGame\Mods, so it must never work in the game that people play.
function Assert-LabGameIsACopy {
    foreach ($path in @($LabGame, $LabExe)) {
        $fullPath = ConvertTo-LabFullPath $path
        if ($fullPath -match '[\\/]steamapps[\\/]common([\\/]|$)') {
            throw "The lab must run on its own copy of RimWorld, not on the Steam install: $fullPath is in a steamapps\common folder. Copy the game folder into your lab folder (for example <LabRoot>\game), then point `$LabGame and `$LabExe in lab\config.ps1 (or MPLAB_GAME and MPLAB_EXE) at the copy. Configuration: $script:LabConfigFile"
        }
    }
}

$script:LabConfigFile = Get-LabConfigFile
. $script:LabConfigFile

# The user edits a copy of the configuration file, so this script checks the host start timeout after the file loads.
$LabHostStartTimeoutMinutes = ConvertTo-LabPositiveNumber $LabHostStartTimeoutMinutes 'MPLAB_HOST_START_TIMEOUT_MINUTES'

# The mod index file. lab_settings.LabSettings.MOD_INDEX_FILE_NAME keeps the file name for the Python tools.
$LabModIndexFile = Join-Path $LabModIndexAndSavesDir 'mod_index.json'

# The game version that the lab runs. lab/tools/mod_meta.py keeps the copy for the Python tools (GAME_VERSION).
$LabGameVersion = '1.6'

# packageId of the harness mod (lab/harness/mod/MpLabHarness/About/About.xml).
$HarnessPackageId = 'mplab.harness'

# The host writes this text and then True or False to host_events.log (LabHarness.HostStartedMarker in the harness).
# True means its server runs.
$LabHostStartedMarker = 'HOST programmatic='
$LabHostServerRunningText = $LabHostStartedMarker + 'True'

$LabHeadlessArgs = @('-batchmode', '-nographics')

# Resolves a relative path against the PowerShell location. .NET file calls and the game use their own working folder instead.
function ConvertTo-LabFullPath([string]$Path) {
    return $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
}

Assert-LabGameIsACopy

# Returns the mod roots that exist, in search order.
function Get-LabModRoots {
    @($WorkshopDir, $SteamCmdWorkshopDir, $LabManualModsDir, $LabOwnModsDir) | Where-Object { $_ -and (Test-Path $_) }
}

# Returns $true when the candidate copy of a mod replaces the copy chosen so far for the same packageId.
# The lab takes a copy in the own-mods folder ($LabOwnModsDir) first. Among the other copies, it takes a copy that supports
# $LabGameVersion, then the larger numeric folder name (a newer Workshop id). mod_meta.ModCopyRank applies the same rule.
function Test-PreferredModFolder([pscustomobject]$Candidate, [pscustomobject]$Chosen) {
    if ($Candidate.IsOwnMod -ne $Chosen.IsOwnMod) { return $Candidate.IsOwnMod }
    if ($Candidate.SupportsGameVersion -ne $Chosen.SupportsGameVersion) { return $Candidate.SupportsGameVersion }
    return $Candidate.Number -gt $Chosen.Number
}

# Indexes every mod folder under the mod roots by its About.xml packageId (lower case), writes $LabModIndexFile and
# returns the index (packageId -> folder).
function Update-LabModIndex {
    $index = @{}
    $chosen = @{}
    $ownModsDir = if ($LabOwnModsDir -and (Test-Path $LabOwnModsDir)) { (Resolve-Path $LabOwnModsDir).Path.TrimEnd('\') } else { '' }
    foreach ($root in Get-LabModRoots) {
        $isOwnRoot = $ownModsDir -and ((Resolve-Path $root).Path.TrimEnd('\') -eq $ownModsDir)
        foreach ($dir in Get-ChildItem $root -Directory) {
            $about = Join-Path $dir.FullName 'About\About.xml'
            if (-not (Test-Path $about)) { continue }
            # A mod with an unreadable About.xml is left out. The game cannot load that mod either.
            try { [xml]$xml = Get-Content $about -Raw -Encoding UTF8 } catch { Write-Warning "skipped $about : $($_.Exception.Message)"; continue }
            $packageId = "$($xml.ModMetaData.packageId)".Trim().ToLower()
            if (-not $packageId) { continue }
            $number = 0L; [void][long]::TryParse($dir.Name, [ref]$number)
            $rank = [pscustomobject]@{
                IsOwnMod            = [bool]$isOwnRoot
                SupportsGameVersion = @($xml.ModMetaData.supportedVersions.li) -contains $LabGameVersion
                Number              = $number
            }
            if ($chosen.ContainsKey($packageId) -and -not (Test-PreferredModFolder $rank $chosen[$packageId])) { continue }
            $index[$packageId] = $dir.FullName
            $chosen[$packageId] = $rank
        }
    }
    New-Item -ItemType Directory -Force $LabModIndexAndSavesDir | Out-Null
    $index | ConvertTo-Json | Set-Content $LabModIndexFile -Encoding UTF8
    return $index
}

# Returns the packageIds of a profile file (one per line; text after '#' is a comment), lower case, in file order.
# mod_meta.read_profile reads the same format for the Python tools.
function Read-LabProfile([string]$Path) {
    @(Get-Content $Path -Encoding UTF8 | ForEach-Object { $_.Split('#')[0].Trim().ToLower() } | Where-Object { $_ })
}

# packageIds of the official content (lab/official_package_ids.txt, in the format of a profile). The game provides this
# content, so it needs no junction in Mods\.
$OfficialPackageIds = Read-LabProfile (Join-Path $LabRepoDir 'official_package_ids.txt')

# Makes sure that $LabGame\Mods\<folder name> is a directory junction to $Target.
# Parallel runs share the junctions. A correct junction is never removed: a run may still load textures through it.
function Set-LabModJunction([string]$Target) {
    $link = Join-Path $LabGame ('Mods\' + (Split-Path $Target -Leaf))
    $current = Get-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue
    if ($current -and "$($current.Target)" -eq $Target) { return }
    if ($current) {
        if (-not ($current.Attributes -band [IO.FileAttributes]::ReparsePoint)) { Write-Warning "$link is a real folder, not a junction. It stays as it is."; return }
        # Directory.Delete without recursion removes only the junction, never the files of its target.
        [IO.Directory]::Delete($link, $false)
    }
    New-Item -ItemType Junction -Path $link -Target $Target | Out-Null
}

# Makes the junctions in $LabGame\Mods for every mod of a profile and for the harness, and returns the active mod list:
# the profile without the missing mods, with the harness at the end. Junctions of mods outside the profile stay.
# A missing mod gets a warning, and a line in <RunDir>\missing.txt when RunDir is given.
function Install-LabProfileMods([string]$ProfilePath, [string]$RunDir = '') {
    $index = Update-LabModIndex
    $mods = @()
    $missing = @()
    foreach ($packageId in Read-LabProfile $ProfilePath) {
        if ($OfficialPackageIds -contains $packageId -or $packageId -eq $HarnessPackageId) { $mods += $packageId; continue }
        if (-not $index.ContainsKey($packageId)) { $missing += $packageId; continue }
        Set-LabModJunction $index[$packageId]
        $mods += $packageId
    }
    Set-LabModJunction $HarnessModDir
    if ($mods -notcontains $HarnessPackageId) { $mods += $HarnessPackageId }
    if ($missing.Count) {
        $line = "MISSING mods: $($missing -join ', ')"
        Write-Warning $line
        if ($RunDir) { $line | Set-Content (Join-Path $RunDir 'missing.txt') -Encoding UTF8 }
    }
    return ,$mods
}

# Returns the Prefs that mute the game: every volume 0.
function Get-LabMutedPrefs {
    return [ordered]@{ volumeMaster = 0; volumeGame = 0; volumeMusic = 0; volumeAmbient = 0; volumeUI = 0 }
}

# Returns the Prefs of a bot instance: no sound, no pause, runs in the background, a 1024x768 window.
function Get-LabBotPrefs([string]$Language = '') {
    $prefs = Get-LabMutedPrefs
    $values = [ordered]@{
        devMode = 'False'; runInBackground = 'True'; pauseOnError = 'False'; automaticPauseMode = 'Never'
        resetModsConfigOnCrash = 'False'; adaptiveTrainingEnabled = 'False'
        screenWidth = 1024; screenHeight = 768; fullscreen = 'False'
    }
    foreach ($name in $values.Keys) { $prefs[$name] = $values[$name] }
    if ($Language) { $prefs['langFolderName'] = $Language }
    return $prefs
}

# Sets elements of a Prefs.xml file. The file keeps its other elements. A missing file becomes a new one.
function Set-LabPrefs([string]$Path, [Collections.IDictionary]$Values) {
    $xml = New-Object Xml.XmlDocument
    if (Test-Path $Path) { $xml.Load($Path) }
    else {
        [void]$xml.AppendChild($xml.CreateXmlDeclaration('1.0', 'utf-8', $null))
        [void]$xml.AppendChild($xml.CreateElement('PrefsData'))
    }
    foreach ($name in $Values.Keys) {
        $node = $xml.DocumentElement.SelectSingleNode($name)
        if (-not $node) { $node = $xml.DocumentElement.AppendChild($xml.CreateElement($name)) }
        $node.InnerText = [string]$Values[$name]
    }
    $settings = New-Object Xml.XmlWriterSettings
    $settings.Indent = $true
    $settings.Encoding = New-Object Text.UTF8Encoding $false
    $writer = [Xml.XmlWriter]::Create($Path, $settings)
    try { $xml.Save($writer) } finally { $writer.Close() }
}

# Creates the save data folder of one game instance and returns its path. It copies CopyConfigFrom into Config\ (when the
# folder exists), writes Config\ModsConfig.xml with the mod list and sets the Prefs in Config\Prefs.xml.
function New-LabSaveData([string]$Path, [string[]]$Mods, [string]$CopyConfigFrom = '', [Collections.IDictionary]$Prefs = @{}) {
    $Path = ConvertTo-LabFullPath $Path
    $config = Join-Path $Path 'Config'
    New-Item -ItemType Directory -Force $config | Out-Null
    if ($CopyConfigFrom -and (Test-Path $CopyConfigFrom)) { Copy-Item (Join-Path $CopyConfigFrom '*') $config -Recurse -Force }
    $version = (Get-Content (Join-Path $LabGame 'Version.txt') -Raw).Trim()
    $items = ($Mods | ForEach-Object { "    <li>$([Security.SecurityElement]::Escape($_))</li>" }) -join "`n"
    # The game activates each installed DLC that is not a known expansion. So every DLC is known here, and only the mod list activates a DLC.
    # The file of $OfficialPackageIds lists Core first, then the DLC.
    $known = ($OfficialPackageIds | Select-Object -Skip 1 | ForEach-Object { "    <li>$_</li>" }) -join "`n"
    $modsConfig = "<?xml version=`"1.0`" encoding=`"utf-8`"?>`n<ModsConfigData>`n  <version>$version</version>`n  <activeMods>`n$items`n  </activeMods>`n  <knownExpansions>`n$known`n  </knownExpansions>`n</ModsConfigData>`n"
    [IO.File]::WriteAllText((Join-Path $config 'ModsConfig.xml'), $modsConfig, (New-Object Text.UTF8Encoding $false))
    Set-LabPrefs (Join-Path $config 'Prefs.xml') $Prefs
    return $Path
}

# Returns one command-line argument with the quoting of the Windows command line: quotes around a value with a space
# or a quote, a backslash before each inner quote, and doubled backslashes before a quote.
function ConvertTo-LabArgument([string]$Value) {
    if ($Value -and $Value -notmatch '[\s"]') { return $Value }
    $escaped = $Value -replace '(\\*)"', '$1$1\"'
    $escaped = $escaped -replace '(\\+)$', '$1$1'
    return '"' + $escaped + '"'
}

# Returns the harness arguments of the setting dictionaries. Each key is a harness argument name without '-lab'.
# A value gives '-lab<name>=<value>'. $true gives '-lab<name>'. $false, $null and '' give no argument.
# Pass a switch as its IsPresent. docs/lab-reference.md lists the harness arguments.
function ConvertTo-LabSettingArgs([Collections.IDictionary[]]$Settings) {
    $arguments = @()
    foreach ($dictionary in $Settings) {
        foreach ($name in $dictionary.Keys) {
            $value = $dictionary[$name]
            if ($value -is [bool] -and $value) { $arguments += "-lab$name" }
            elseif ($value -isnot [bool] -and "$value") { $arguments += "-lab$name=$value" }
        }
    }
    return $arguments
}

# Returns the arguments of one lab game instance. Every path in them must be a full path, because the game resolves a
# relative path against the run folder.
function New-LabInstanceArgs {
    param(
        [Parameter(Mandatory)] [string]$Role,
        [Parameter(Mandatory)] [string]$SaveDataDir,
        [Parameter(Mandatory)] [string]$LogFile,
        [Collections.IDictionary[]]$Settings = @(),
        [string[]]$WindowArgs = $LabHeadlessArgs,
        [string[]]$ExtraArgs = @(),
        [string]$UserName = '',
        [string]$Connect = ''
    )
    $arguments = @($WindowArgs) + @('-lab', "-labrole=$Role") + @(ConvertTo-LabSettingArgs $Settings)
    $arguments += $ExtraArgs
    $arguments += @("-savedatafolder=$SaveDataDir", '-logFile', $LogFile)
    if ($UserName) { $arguments += "-username=$UserName" }
    if ($Connect) { $arguments += "-connect=$Connect" }
    return ,$arguments
}

# Sets MPLAB_ARGS to the harness arguments of the shared settings and to the extra arguments, one per line. Call it
# before the host starts. lab/harness/LabHarness/LabArgs.cs says how the arbiter reads the variable and why.
function Set-LabArbiterEnvironment([Collections.IDictionary]$SharedSettings, [string[]]$ExtraArgs = @()) {
    $env:MPLAB_ARGS = (@(ConvertTo-LabSettingArgs $SharedSettings) + $ExtraArgs) -join "`n"
}

# Starts one game instance ($LabExe) with these arguments and returns its process.
# The run folder is the working folder, so that the Multiplayer arbiter, a child process of the host, writes arbiter_log.txt there.
function Start-LabInstance([string[]]$ArgumentList, [string]$RunDir) {
    $line = ($ArgumentList | ForEach-Object { ConvertTo-LabArgument $_ }) -join ' '
    return Start-Process -FilePath $LabExe -ArgumentList $line -WorkingDirectory $RunDir -PassThru
}

# Returns $true when the host events file holds the line of a running server.
function Test-LabHostListening([string]$EventsFile) {
    return (Test-Path $EventsFile) -and (Select-String -Path $EventsFile -Pattern $LabHostServerRunningText -SimpleMatch -Quiet)
}

# The name of the run log in every run folder. The runners write the command lines and the start and stop lines of the
# instances to it.
$LabRunnerLogFileName = 'run.txt'

# Creates the run folder $LabRuns\<Prefix><RunName>-<yyyyMMdd-HHmmss> and returns its full path.
function New-LabRunDir([string]$RunName, [string]$Prefix = '') {
    $dir = Join-Path $LabRuns ($Prefix + $RunName + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
    return (New-Item -ItemType Directory -Force $dir).FullName
}
