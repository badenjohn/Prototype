param(
    [string]$Mods = "C:\Program Files (x86)\Steam\steamapps\common\Lethal Company\Mods",
    [int]$TimeoutSec = 900
)

# Windows refuses to overwrite a DLL the game has mapped, so wait for the process to exit
# first. Build output is already final by the time this runs.
$src = Join-Path $PSScriptRoot "bin\Release\Prototype.dll"
if (-not (Test-Path $src)) { Write-Host "missing $src - build first"; exit 1 }

$deadline = (Get-Date).AddSeconds($TimeoutSec)
while ((Get-Process -Name "Lethal Company" -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 3
}

if (Get-Process -Name "Lethal Company" -ErrorAction SilentlyContinue) {
    Write-Host "timed out waiting for Lethal Company to close"
    exit 1
}

Copy-Item $src (Join-Path $Mods "Prototype.dll") -Force
$i = Get-Item (Join-Path $Mods "Prototype.dll")
Write-Host "deployed $($i.Length) bytes -> $($i.FullName)"
