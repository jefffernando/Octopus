[CmdletBinding()]
param(
    [string]$DataPath = $env:OCTOPUS_DATA,
    [string]$ListenUrl = 'http://127.0.0.1:5080',
    [switch]$Bootstrap
)
$ErrorActionPreference = 'Stop'
$binary = Join-Path $PSScriptRoot 'Octopus.Board.dll'
if (!(Test-Path -LiteralPath $binary)) { throw 'Ejecutá este archivo desde la carpeta publicada de Octopus Board.' }
if (!(Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Instalá ASP.NET Core Runtime 10 para ejecutar Octopus Board.' }
if (!$DataPath) { $DataPath = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Octopus/Board' }
$env:OCTOPUS_DATA = [IO.Path]::GetFullPath($DataPath)
if ($Bootstrap -or !(Test-Path -LiteralPath (Join-Path $env:OCTOPUS_DATA 'board.db'))) {
    if (!$env:OCTOPUS_ADMIN_LOGIN) { $env:OCTOPUS_ADMIN_LOGIN = Read-Host 'Usuario administrador inicial' }
    if (!$env:OCTOPUS_ADMIN_PASSWORD) {
        $secret = Read-Host 'Contraseña inicial (mínimo 12 caracteres)' -AsSecureString
        $env:OCTOPUS_ADMIN_PASSWORD = [Net.NetworkCredential]::new('', $secret).Password
    }
}
Write-Host "Octopus Board · $ListenUrl"
& dotnet $binary --urls $ListenUrl --contentRoot $PSScriptRoot
exit $LASTEXITCODE
