#Requires -Version 5.1
<#
.SYNOPSIS
    Prints the deployed IdiotProof folder, <Release folder>\IdiotProof (R:\Apps\IdiotProof here), for the tools that
    call the deployed CLI or Hub (IP-T786, MAT-T550).

.DESCRIPTION
    The Release folder is resolved the way MindAttic's shared paths.ps1 and HubHosting.ReleaseFolder resolve it:
    MINDATTIC_RELEASE, then ReleaseFolder in %LOCALAPPDATA%\MindAttic\Setup\setup.json, then <Temp folder>\Apps
    (MINDATTIC_TEMP, then setup.json TempFolder, then R:\).

.EXAMPLE
    & "$PSScriptRoot\deploy-folder.ps1"            R:\Apps\IdiotProof
#>
$setup = $null
$setupFile = Join-Path $env:LOCALAPPDATA 'MindAttic\Setup\setup.json'
if (Test-Path -LiteralPath $setupFile) { try { $setup = Get-Content -LiteralPath $setupFile -Raw | ConvertFrom-Json } catch { } }

function Get-Folder([string]$EnvName, [string]$SetupName) {
    foreach ($v in @([Environment]::GetEnvironmentVariable($EnvName), [Environment]::GetEnvironmentVariable($EnvName, 'User'),
            $(if ($setup) { $setup.$SetupName }))) {
        if ($v -and $v.Trim()) {
            $p = $v.Trim().TrimEnd('\', '/')
            if ($p -match '^[A-Za-z]:$') { $p += '\' }
            return $p
        }
    }
    return $null
}

$release = Get-Folder 'MINDATTIC_RELEASE' 'ReleaseFolder'
if (-not $release) {
    $temp = Get-Folder 'MINDATTIC_TEMP' 'TempFolder'
    if (-not $temp) { $temp = 'R:\' }
    $release = Join-Path $temp 'Apps'
}
Join-Path $release 'IdiotProof'
