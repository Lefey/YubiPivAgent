#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$SourceDir,
    [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA 'Programs\YubiPivAgent'),
    [string]$ShortcutDirectory = [Environment]::GetFolderPath('Programs'),
    [switch]$NoShortcut,
    [switch]$Start
)
$ErrorActionPreference = 'Stop'
if (-not [Environment]::Is64BitOperatingSystem) { throw 'Windows x64 is required.' }
$root = [IO.Path]::GetFullPath($InstallRoot)
$dest = Join-Path $root 'current'
$exe = Join-Path $dest 'YubiPivAgent.exe'
$marker = '.yubipivagent-install'
function Assert-InstallTarget {
    if (Test-Path -LiteralPath $dest) {
        $item = Get-Item -LiteralPath $dest -Force
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            -not (Test-Path -LiteralPath (Join-Path $dest $marker) -PathType Leaf)) {
            throw "Refusing to replace an unmanaged directory: $dest"
        }
    }
    $agents = @(Get-Process -Name YubiPivAgent -ErrorAction SilentlyContinue)
    foreach ($agent in $agents) {
        if ($Start -or $agent.Path -eq $exe) {
            throw 'Exit YubiPivAgent from the tray before updating or starting it.'
        }
    }
}
Assert-InstallTarget
$id = [Guid]::NewGuid().ToString('N')
if (-not $SourceDir) {
    $SourceDir = Join-Path $PSScriptRoot "obj\install-build-$id"
    $project = Join-Path $PSScriptRoot 'YubiPivAgent.csproj'
    & dotnet build $project -c Release -o $SourceDir
    if ($LASTEXITCODE -ne 0) { throw 'Build failed. Check .NET SDK and NuGet access.' }
}
$source = (Resolve-Path -LiteralPath $SourceDir).ProviderPath
$required = @('YubiPivAgent.exe','YubiPivAgent.exe.config','PivAdmin.py','Wpf.Ui.dll','Renci.SshNet.dll','BouncyCastle.Cryptography.dll')
foreach ($name in $required) {
    if (-not (Test-Path -LiteralPath (Join-Path $source $name) -PathType Leaf)) {
        throw "Incomplete Release build. Missing $name in $source"
    }
}
$assembly = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $source 'YubiPivAgent.exe'))
if ($assembly.Name -ne 'YubiPivAgent') { throw 'Unexpected application assembly.' }
$stage = Join-Path $root "staging-$id"
$backup = Join-Path $root "backup-$id"
[void][IO.Directory]::CreateDirectory($stage)
foreach ($name in $required[0..2]) {
    Copy-Item -LiteralPath (Join-Path $source $name) -Destination $stage
}
Get-ChildItem -LiteralPath $source -File -Filter '*.dll' | Copy-Item -Destination $stage
[IO.File]::WriteAllText((Join-Path $stage $marker), $assembly.Version.ToString())
Assert-InstallTarget
$previous = Test-Path -LiteralPath $dest
if ($previous) { [IO.Directory]::Move($dest,$backup) }
try {
    [IO.Directory]::Move($stage,$dest)
    if (-not $NoShortcut) {
        [void][IO.Directory]::CreateDirectory($ShortcutDirectory)
        $link = Join-Path $ShortcutDirectory 'YubiPivAgent.lnk'
        $shell = New-Object -ComObject WScript.Shell
        $shortcut = $shell.CreateShortcut($link)
        $shortcut.TargetPath = $exe
        $shortcut.Arguments = ''
        $shortcut.WorkingDirectory = $dest
        $shortcut.IconLocation = "$exe,0"
        $shortcut.Save()
    }
} catch {
    if ((Test-Path -LiteralPath $dest) -and -not (Test-Path -LiteralPath $stage)) {
        [IO.Directory]::Move($dest,$stage)
    }
    if ($previous) { [IO.Directory]::Move($backup,$dest) }
    throw
}
Write-Host "Installed YubiPivAgent $($assembly.Version.ToString(3)): $exe"
if ($previous) { Write-Host "Previous version: $backup" }
if (-not (Test-Path -LiteralPath (Join-Path $env:LOCALAPPDATA 'Programs\Python\Python315\python.exe'))) {
    Write-Warning 'PIV management requires Python 3.15 with yubikey-manager. See README.md.'
}
if ($Start) { Start-Process -FilePath $exe -WorkingDirectory $dest }
