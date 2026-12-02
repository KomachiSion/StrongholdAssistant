param(
    [string]$Commit = 'master',
    [switch]$DryRun,
    [switch]$Assets,
    [string]$SourceDirectory,
    [string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$arguments = @('-B', '-X', 'utf8', (Join-Path $PSScriptRoot 'gamedata/update.py'), '--commit', $Commit)
if ($DryRun) { $arguments += '--dry-run' }
if ($Assets) { $arguments += '--assets' }
if ($SourceDirectory) { $arguments += @('--source', $SourceDirectory) }
if ($OutputDirectory) { $arguments += @('--output', $OutputDirectory) }
& python @arguments
if ($LASTEXITCODE -ne 0) { throw "Game data update failed ($LASTEXITCODE)." }
