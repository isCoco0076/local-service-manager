[CmdletBinding()]
param([switch]$Open)
$ErrorActionPreference = 'Stop'
$installRoot = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Codex\ServiceManager'
$binaryRoot = Join-Path $PSScriptRoot 'bin'
$fileNames = @('ServiceManager.exe', 'ServiceManager.Core.dll', 'csm.exe')
foreach ($fileName in $fileNames) {
    if (!(Test-Path -LiteralPath (Join-Path $binaryRoot $fileName))) { throw "Missing build output: $fileName. Run build.ps1 first." }
}
New-Item -ItemType Directory -Force -Path $installRoot | Out-Null
$changedFiles = @($fileNames | Where-Object {
    $targetFile = Join-Path $installRoot $_
    !(Test-Path -LiteralPath $targetFile) -or ((Get-FileHash -LiteralPath (Join-Path $binaryRoot $_)).Hash -ne (Get-FileHash -LiteralPath $targetFile).Hash)
})
if ($changedFiles.Count -gt 0) {
    $ownedProcesses = @(Get-Process -Name ServiceManager,csm -ErrorAction SilentlyContinue | Where-Object {
        try { $_.Path -and ([IO.Path]::GetDirectoryName($_.Path) -eq $installRoot) } catch { $false }
    })
    if ($ownedProcesses.Count -gt 0) { throw 'Close the manager window and stop managed services before updating. No process has been stopped.' }
    foreach ($fileName in $changedFiles) { Copy-Item -LiteralPath (Join-Path $binaryRoot $fileName) -Destination (Join-Path $installRoot $fileName) -Force }
}
$cliPath = Join-Path $installRoot 'csm.exe'
$guidePath = Join-Path $PSScriptRoot 'guides\Codex调用约定.md'
if (Test-Path -LiteralPath $guidePath) { Copy-Item -LiteralPath $guidePath -Destination (Join-Path $installRoot 'CODEX-USAGE.md') -Force }
$desktopRoot = [Environment]::GetFolderPath('Desktop')
$shortcutPath = Join-Path $desktopRoot '本机服务管理器.lnk'
$shell = New-Object -ComObject WScript.Shell
if (Test-Path -LiteralPath $shortcutPath) {
    $existingShortcut = $shell.CreateShortcut($shortcutPath)
    if ($existingShortcut.TargetPath -ne (Join-Path $installRoot 'ServiceManager.exe')) { throw 'A different desktop shortcut uses the same name; it was not replaced.' }
}
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = Join-Path $installRoot 'ServiceManager.exe'
$shortcut.Arguments = '--open'
$shortcut.WorkingDirectory = $installRoot
$shortcut.Description = 'Local service manager: discovery, start, stop, logs and ignore rules'
$shortcut.Save()
Write-Output "Installed: $installRoot"
Write-Output "Desktop shortcut: $shortcutPath"
if ($Open) { & $cliPath open; if ($LASTEXITCODE -ne 0) { throw 'Could not open the manager window.' } }
