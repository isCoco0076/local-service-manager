$ErrorActionPreference = 'Stop'
$installRoot = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Codex\ServiceManager'
$cliPath = Join-Path $installRoot 'csm.exe'
if (!(Test-Path -LiteralPath $cliPath)) { & (Join-Path $PSScriptRoot 'Install.ps1') }
& $cliPath open
if ($LASTEXITCODE -ne 0) { throw 'Could not open the manager. Run csm.exe list for diagnostics.' }
