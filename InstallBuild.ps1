$ErrorActionPreference = 'Stop'
$built = Join-Path $PSScriptRoot 'bin\Release\net48'
$destination = Join-Path $PSScriptRoot 'YubiPivAgent.exe'
$inUse = Get-Process -Name YubiPivAgent -ErrorAction SilentlyContinue | Where-Object Path -eq $destination
if ($inUse) { throw 'Exit YubiPivAgent from the tray before installing this build.' }
$lib = Join-Path $PSScriptRoot 'lib'
[void][IO.Directory]::CreateDirectory($lib)
Get-ChildItem -LiteralPath $built -Filter '*.dll' | Copy-Item -Destination $lib -Force
[xml]$config = Get-Content -LiteralPath (Join-Path $built 'YubiPivAgent.exe.config') -Raw
$assembly = $config.SelectSingleNode("//*[local-name()='assemblyBinding']")
$probe = $config.CreateElement('probing', 'urn:schemas-microsoft-com:asm.v1')
$probe.SetAttribute('privatePath','lib')
[void]$assembly.AppendChild($probe)
$config.Save("$destination.config")
Copy-Item -LiteralPath (Join-Path $built 'YubiPivAgent.exe') -Destination $destination -Force
