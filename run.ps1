#Requires -Version 5.1
<#
.SYNOPSIS
    This repo's run menu: 1) Redeploy  2) Run Debug  3) Run Release  (the MindAttic standard, MAT-T279, MAT-T550).
    Agents never run it unless the user asks: the deployed Hub may be trading real money.

.DESCRIPTION
    Copied from MindAttic.Agency\shared\templates\run.ps1 (Write-RunPs1 in deploy-lib.ps1). run.bat beside it
    (Write-RunBat) opens the same menu on a double-click. Everything else lives in deploy-lib.ps1's Invoke-AppRun:
      1) Redeploy     build Release and deploy it flat to <Release folder>\IdiotProof (R:\Apps\IdiotProof here):
                        Hub\idiotproof-hub.exe   hosts the Monitor and every operation
                        Cli\idiotproof.exe       the `idiotproof` command line (put on the user PATH)
                        Mcp\idiotproof-mcp.exe   the MCP server for Claude
                      (tools\publish-release.ps1 builds them, IP-T786)
      2) Run Debug    not available: run the Hub from the repo with `idiotproof hub start` (idiotproof.cmd)
      3) Run Release  starts the deployed Hub through the deployed CLI's `hub start`
    Picks combine: 13 is Deploy & Run (redeploy, then start the deployed Hub).

    Redeploy first asks a running deployed Hub to stop gracefully (`idiotproof hub stop`: drain the running
    operations, stop the Monitor loop, release the leader lease); the deploy swap ends it only if it doesn't exit.
    Afterwards it puts Cli\ on the user PATH (dropping an older IdiotProof\Cli entry), points GAPPER_STUDY_DIR at the
    repo's gapper study (IP-T515) and runs the Hub's --write-settings-manifest (LAMP, IP-T347).

    Finding deploy-lib.ps1, first match wins:
      1. $env:MINDATTIC_DEPLOY_LIB, the full path of a deploy-lib.ps1 (a dev copy, or a workspace elsewhere)
      2. walking up from this folder, at each ancestor <dir>:
           <dir>\MindAttic.Agency\shared\deploy-lib.ps1           (the canonical copy, current with main)
           <dir>\mindattic-agent-standard\shared\deploy-lib.ps1   (the workspace-root mirror; lags until
                                                                    sync-workspace-copy.ps1 runs)
      3. the same two under D:\Projects\MindAttic (repos in another workspace root, e.g. D:\Projects\GunGreenEyes)

.EXAMPLE
    .\run.ps1                    the menu
    .\run.ps1 -Redeploy          build and deploy, nothing started
    .\run.ps1 -RunRelease        start the deployed Hub, no build
    .\run.ps1 -Redeploy -RunRelease             Deploy & Run
    .\run.ps1 -Redeploy -DryRun  print what would be built and launched, do nothing
#>
param(
    [switch]$Redeploy,
    [switch]$RunDebug,
    [switch]$RunRelease,
    [switch]$DryRun,
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$AppArgs = @()
)
$ErrorActionPreference = 'Stop'

# The override block: every key is optional; delete what you don't need. See deploy-lib.ps1's header for each key.
$Override = @{
    ReleaseExe  = 'Cli\idiotproof.exe'
    ReleaseArgs = @('hub', 'start')
    Plan        = @{ Kind = 'outscript'; Script = "$PSScriptRoot\tools\publish-release.ps1"; Param = 'Out' }
    PreBuild    = {
        param($Config, $Out)
        $target = $Out -replace '\.staging$', ''
        $cli = Join-Path $target 'Cli\idiotproof.exe'
        $hub = Join-Path $target 'Hub\idiotproof-hub.exe'
        $running = @(Get-Process idiotproof-hub -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -ieq $hub } catch { $false } })
        if ($running.Count -and (Test-Path -LiteralPath $cli)) {
            Write-Host '  Asking the running Hub to stop gracefully...' -ForegroundColor DarkYellow
            & $cli hub stop | Out-Host
            foreach ($p in $running) { try { $null = $p.WaitForExit(60000) } catch { } }
        }
    }
    PostBuild   = {
        param($Config, $Out)
        $cliDir = Join-Path $Out 'Cli'
        $parts = @(([Environment]::GetEnvironmentVariable('Path', 'User') -split ';') | Where-Object { $_ -ne '' })
        $kept = @($parts | Where-Object { $_.TrimEnd('\') -notlike '*\IdiotProof\Cli' -or $_.TrimEnd('\') -ieq $cliDir })
        if (-not ($kept | Where-Object { $_.TrimEnd('\') -ieq $cliDir })) { $kept += $cliDir }
        if (($kept -join ';') -ne ($parts -join ';')) {
            [Environment]::SetEnvironmentVariable('Path', ($kept -join ';'), 'User')
            Write-Host "  User PATH now has $cliDir for idiotproof (new shells see it)." -ForegroundColor Green
        }
        $studyDir = Join-Path $PSScriptRoot 'docs\research\gapper-study-2026-11'
        if ((Test-Path (Join-Path $studyDir 'params.json')) -and [Environment]::GetEnvironmentVariable('GAPPER_STUDY_DIR', 'User') -ne $studyDir) {
            [Environment]::SetEnvironmentVariable('GAPPER_STUDY_DIR', $studyDir, 'User')
            Write-Host "  Set GAPPER_STUDY_DIR=$studyDir for the Hub." -ForegroundColor Green
        }
        $hubExe = Join-Path $Out 'Hub\idiotproof-hub.exe'
        if (Test-Path $hubExe) { & $hubExe --write-settings-manifest | Out-Null }
    }
}

function Find-DeployLib {
    if ($env:MINDATTIC_DEPLOY_LIB -and (Test-Path -LiteralPath $env:MINDATTIC_DEPLOY_LIB)) { return $env:MINDATTIC_DEPLOY_LIB }
    $roots = @()
    $d = $PSScriptRoot
    while ($d) { $roots += $d; $d = Split-Path -Parent $d }
    $roots += 'D:\Projects\MindAttic'
    foreach ($r in $roots) {
        foreach ($rel in 'MindAttic.Agency\shared\deploy-lib.ps1', 'mindattic-agent-standard\shared\deploy-lib.ps1') {
            $p = Join-Path $r $rel
            if (Test-Path -LiteralPath $p) { return $p }
        }
    }
    throw 'deploy-lib.ps1 not found: clone MindAttic.Agency beside this repo, or set MINDATTIC_DEPLOY_LIB to its path.'
}

. (Find-DeployLib)
Invoke-AppRun -Repo $PSScriptRoot -Redeploy:$Redeploy -RunDebug:$RunDebug -RunRelease:$RunRelease -DryRun:$DryRun `
    -AppArgs $AppArgs -Override $Override
