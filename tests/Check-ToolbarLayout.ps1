param([string]$Artifacts)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$checkRoot = Join-Path $projectRoot 'bin\toolbar-layout-checks'
if (-not $Artifacts) { $Artifacts = Join-Path $checkRoot 'artifacts' }
New-Item -ItemType Directory -Path $checkRoot -Force | Out-Null

$core = Join-Path $projectRoot 'bin\ServiceManager.Core.dll'
if (-not (Test-Path -LiteralPath $core)) { throw 'Run build.ps1 before running this check.' }
Copy-Item -LiteralPath $core -Destination $checkRoot -Force
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$testProgram = Join-Path $checkRoot 'ServiceManager.Tests.exe'
$testSource = Join-Path $PSScriptRoot 'ToolbarLayoutChecks.cs'
& $compiler /nologo /utf8output /target:exe /platform:x64 /optimize+ "/out:$testProgram" "/r:$checkRoot\ServiceManager.Core.dll" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll $testSource
if ($LASTEXITCODE -ne 0) { throw 'Toolbar layout check compilation failed.' }
& $testProgram ([IO.Path]::GetFullPath($Artifacts)) --require-fit
if ($LASTEXITCODE -ne 0) { throw 'Toolbar layout checks failed.' }
