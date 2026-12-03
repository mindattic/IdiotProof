#Requires -Version 5.1
<#
.SYNOPSIS
    Publishes every deployable IdiotProof project: a named entry point over the repo-root run.ps1 -Redeploy.

.DESCRIPTION
    The one deploy is the repo-root run.ps1 (the MindAttic run menu, MAT-T550). It builds Release and deploys it to
    <Release folder>\IdiotProof (R:\Apps\IdiotProof here):

      Hub      Hub\idiotproof-hub.exe       hosts the Monitor and every operation
      Cli      Cli\idiotproof.exe           the `idiotproof` command line (added to the user PATH)
      Mcp      Mcp\idiotproof-mcp.exe       the MCP server Claude talks to

    A running deployed Hub is asked to stop gracefully first (it drains running operations, stops the Monitor loop
    and releases the leader lease).

    NEVER run this unattended: the deployed Hub may be trading real money. Agents run it only when
    the user explicitly asks.

.PARAMETER Launch
    Start the deployed Hub afterwards (run.ps1 -Redeploy -RunRelease).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\publish-all.ps1
    powershell -ExecutionPolicy Bypass -File tools\publish-all.ps1 -Launch
#>
param([switch]$Launch)

$ErrorActionPreference = 'Stop'
& (Join-Path (Split-Path -Parent $PSScriptRoot) 'run.ps1') -Redeploy -RunRelease:$Launch
exit $LASTEXITCODE
