[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PublishDirectory,
    [string]$ReceiptDirectory
)
# Superseded by Install-WindowSlu.ps1 (v2.5.0): WindowSlu is no longer run from this checkout's bin folder,
# but installed to %LOCALAPPDATA%\Programs\WindowSlu so that the shortcuts always open the newest copy.
$ErrorActionPreference = 'Stop'
if ($ReceiptDirectory) { Write-Warning 'ReceiptDirectory is ignored; the receipt is written next to the installed executable.' }
Write-Warning 'Update-LocalApp.ps1 is replaced by Install-WindowSlu.ps1; forwarding the publish folder to it.'
& (Join-Path $PSScriptRoot 'Install-WindowSlu.ps1') -PublishDirectory $PublishDirectory
