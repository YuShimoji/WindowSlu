[CmdletBinding()]
param([switch]$ShowPath)
$ErrorActionPreference = 'Stop'
# The installed copy that the Start menu and desktop shortcuts open (see Install-WindowSlu.ps1).
$executable = Join-Path $env:LOCALAPPDATA 'Programs\WindowSlu\WindowSlu.exe'
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) { throw 'WindowSlu is not installed. Run scripts\Install-WindowSlu.ps1 first.' }
if ($ShowPath) { Write-Output $executable; return }
$existing = @(Get-Process WindowSlu -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $executable })
if ($existing.Count) { $existing | Select-Object Id,Path,MainWindowTitle; return }
# Another running copy is brought forward by WindowSlu itself (one copy per session).
Start-Process -FilePath $executable -WorkingDirectory (Split-Path $executable -Parent) -WindowStyle Normal -PassThru | Select-Object Id,Path
