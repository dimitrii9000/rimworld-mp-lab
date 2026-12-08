<#
.SYNOPSIS
  Rebuilds $LabModIndexAndSavesDir\mod_index.json, the index packageId -> mod folder, with the same rules as the runners.
.DESCRIPTION
  Each runner rebuilds the index before its run. The Python tools check_order.py and list_profile_dlls.py read it,
  so run this script after you add or update mods and before you run one of those tools.
.EXAMPLE
  .\Update-LabModIndex.ps1
#>
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\LabCommon.ps1"
$index = Update-LabModIndex
"$($index.Count) mods indexed -> $LabModIndexFile"
