param(
    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin\release')
)
$ErrorActionPreference = 'Stop'

& (Join-Path $PSScriptRoot 'build.ps1') | Out-Host
$output = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $output -Force | Out-Null
$versionSource = Join-Path $PSScriptRoot 'bin\SetupVersion.cs'
$assemblyVersion = '[assembly: System.Reflection.AssemblyVersion("' + $Version + '.0")]'
$fileVersion = '[assembly: System.Reflection.AssemblyFileVersion("' + $Version + '.0")]'
[IO.File]::WriteAllLines($versionSource, @($assemblyVersion, $fileVersion), [Text.UTF8Encoding]::new($false))

$payload = [ordered]@{
    'ServiceManager.exe' = 'bin\ServiceManager.exe'
    'ServiceManager.Core.dll' = 'bin\ServiceManager.Core.dll'
    'csm.exe' = 'bin\csm.exe'
    'LICENSE' = 'LICENSE'
    'CODEX-USAGE.md' = 'guides\Codex调用约定.md'
    'Uninstall.ps1' = 'Uninstall.ps1'
}
$resources = foreach ($name in $payload.Keys) {
    '/resource:' + (Join-Path $PSScriptRoot $payload[$name]) + ',payload.' + $name
}
$asset = Join-Path $output 'LocalServiceManager-Setup-win-x64.exe'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$setupSource = Join-Path $PSScriptRoot 'installer\Setup.cs'
& $compiler /nologo /utf8output /target:winexe /platform:x64 /optimize+ "/out:$asset" /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll @resources $versionSource $setupSource
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }

Get-FileHash -LiteralPath $asset -Algorithm SHA256
