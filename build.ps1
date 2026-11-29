$ErrorActionPreference = 'Stop'
$sourceRoot = Join-Path $PSScriptRoot 'src'
$buildRoot = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force -Path $buildRoot | Out-Null
$compilerPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = Get-ChildItem -LiteralPath $sourceRoot -Filter '*.cs' | ForEach-Object FullName
$references = @('/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:Accessibility.dll', '/r:System.Web.Extensions.dll', '/r:System.Management.dll', '/r:Microsoft.CSharp.dll')
& $compilerPath /nologo /utf8output /target:library /platform:x64 /optimize+ "/out:$buildRoot\ServiceManager.Core.dll" @references @sources
if ($LASTEXITCODE -ne 0) { throw 'Core build failed.' }
$entryPath = Join-Path $buildRoot 'Entry.cs'
[IO.File]::WriteAllText($entryPath, 'using System; class Program { [STAThread] static int Main(string[] args) { return LocalServiceManager.Entry.Main(args); } }', [Text.UTF8Encoding]::new($false))
& $compilerPath /nologo /utf8output /target:winexe /platform:x64 /optimize+ "/out:$buildRoot\ServiceManager.exe" "/r:$buildRoot\ServiceManager.Core.dll" $entryPath
if ($LASTEXITCODE -ne 0) { throw 'GUI build failed.' }
& $compilerPath /nologo /utf8output /target:exe /platform:x64 /optimize+ "/out:$buildRoot\csm.exe" "/r:$buildRoot\ServiceManager.Core.dll" $entryPath
if ($LASTEXITCODE -ne 0) { throw 'CLI build failed.' }
Get-ChildItem -LiteralPath $buildRoot -File | Where-Object Extension -in '.exe','.dll' | Select-Object Name,Length
