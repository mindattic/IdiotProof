#Requires -Version 5.1
<#
.SYNOPSIS
    Keeps the permanent history a rolling five-year window (IP-T793). Run nightly at 20:30 ET by
    MindAttic.Scheduler's IdiotProof.HistoryRoll job, and safe to run by hand at any time.

.DESCRIPTION
    Runs `idiotproof history roll` through scheduled-job.ps1 (so through the Hub, logged to
    %LOCALAPPDATA%\MindAttic\IdiotProof\Logs\scheduler-jobs.log with its real exit code): deletes everything
    older than -Years before today, then fills what is missing through yesterday (daily bars market-wide,
    1-minute bars for each new gapper day and the session before, market-wide news, splits and EDGAR filings).
    Every step resumes where the last run stopped, so a run cut short is finished by the next one.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\history-roll.ps1 -DryRun
#>
param(
    [int]$Years = 5,
    [int]$MaxDays = 60,
    [switch]$DryRun
)

$run = "history roll --years $Years --max-days $MaxDays$(if ($DryRun) { ' --dry-run' })"
& "$PSScriptRoot\scheduled-job.ps1" -Job 'IdiotProof.HistoryRoll' -Run $run
exit $LASTEXITCODE
