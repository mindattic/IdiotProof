#Requires -Version 5.1
<#
.SYNOPSIS
    The Release build run.ps1 -Redeploy deploys (IP-T786, MAT-T550): the Hub, CLI and MCP server, each in its own
    subfolder of one app folder.

.DESCRIPTION
    Called by deploy-lib.ps1's Publish-AppConfig as this repo's build step (the run.ps1 override's Plan), with -Out
    the staging folder it then swaps into <Release folder>\IdiotProof (R:\Apps\IdiotProof here):
      Hub\idiotproof-hub.exe   hosts the Monitor and every operation (a web app: self-contained, not single-file)
      Cli\idiotproof.exe       the `idiotproof` command line
      Mcp\idiotproof-mcp.exe   the MCP server Claude talks to
    The three stay in separate folders because each publish brings its own appsettings and runtime files. Each goes
    through deploy-lib's Publish-DotNet, so it gets the same Release shape every MindAttic app gets.

    Never run it on its own: run .\run.ps1 -Redeploy. The deployed Hub may be trading real money.
#>
param([Parameter(Mandatory)][string]$Out)

$ErrorActionPreference = 'Stop'
if (-not (Get-Command Publish-DotNet -ErrorAction SilentlyContinue)) {
    throw 'publish-release.ps1 runs inside run.ps1 -Redeploy (it needs deploy-lib.ps1''s Publish-DotNet).'
}

$repo = Split-Path -Parent $PSScriptRoot
foreach ($c in @(
        @{ Folder = 'Hub'; Project = 'IdiotProof.Hub\IdiotProof.Hub.csproj' },
        @{ Folder = 'Cli'; Project = 'IdiotProof.Cli\IdiotProof.Cli.csproj' },
        @{ Folder = 'Mcp'; Project = 'IdiotProof.Mcp\IdiotProof.Mcp.csproj' })) {
    Publish-DotNet -Projects (Join-Path $repo $c.Project) -Out (Join-Path $Out $c.Folder) -Config Release
}
$global:LASTEXITCODE = 0
