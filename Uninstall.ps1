[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$installRoot = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Codex\ServiceManager'
$cliPath = Join-Path $installRoot 'csm.exe'
if (!(Test-Path -LiteralPath $cliPath)) { throw 'Installed manager not found.' }
$servicesJson = & $cliPath list
if ($LASTEXITCODE -ne 0) { throw 'Cannot inspect services. Uninstall cancelled.' }
$configuredServices = @($servicesJson | ConvertFrom-Json)
foreach ($service in $configuredServices) {
    & $cliPath stop $service.Id | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not stop $($service.Id); uninstall cancelled." }
}
& $cliPath unregister-ui | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Cannot remove the UI task; uninstall cancelled.' }
$scheduler = New-Object -ComObject Schedule.Service
$scheduler.Connect()
$folder = $scheduler.GetFolder('\')
$registeredTasks = @($folder.GetTasks(0))
foreach ($task in $registeredTasks) {
    if ($task.Name -notlike 'CodexServiceManager.*') { continue }
    if ($task.Definition.RegistrationInfo.Description -ne "Local Service Manager v1; $installRoot") { continue }
    if ($task.Definition.Actions.Count -ne 1 -or $task.Definition.Actions.Item(1).Path -ne (Join-Path $installRoot 'ServiceManager.exe')) { throw 'Task ownership check failed.' }
    if ($task.State -in @(2,4)) { throw 'A managed task is still running; uninstall cancelled.' }
    $folder.DeleteTask($task.Name, 0)
}
$shortcutPath = Join-Path ([Environment]::GetFolderPath('Desktop')) '本机服务管理器.lnk'
if (Test-Path -LiteralPath $shortcutPath) {
    $shell = New-Object -ComObject WScript.Shell
    if ($shell.CreateShortcut($shortcutPath).TargetPath -eq (Join-Path $installRoot 'ServiceManager.exe')) { Remove-Item -LiteralPath $shortcutPath }
}
foreach ($fileName in @('ServiceManager.exe', 'ServiceManager.Core.dll', 'csm.exe')) {
    $filePath = Join-Path $installRoot $fileName
    if (Test-Path -LiteralPath $filePath) { Remove-Item -LiteralPath $filePath }
}
Write-Output "Uninstalled. Configuration and logs are preserved in: $installRoot"
