# Arma el instalador de Kexi: salida\Kexi-Instalador-X.Y.Z.exe
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Set-Location $PSScriptRoot
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'

# Se bajan una sola vez, y se comprueba que sean exactamente los archivos revisados
function Get-Paquete($nombre, $url, $sha256) {
    if (Test-Path "cache\$nombre") { return }
    New-Item -ItemType Directory -Force cache | Out-Null
    Write-Host "Descargando $nombre..."
    Invoke-WebRequest $url -OutFile "cache\$nombre.zip" -UseBasicParsing
    if ((Get-FileHash "cache\$nombre.zip" -Algorithm SHA256).Hash -ne $sha256) { throw "El archivo descargado de $nombre no es el esperado. No se usa." }
    Expand-Archive "cache\$nombre.zip" "cache\$nombre" -Force
}
Get-Paquete inno 'https://www.nuget.org/api/v2/package/Tools.InnoSetup/6.4.3' '9D67A2B1155CA5BC825475CEB907AA357C5FEB42E474CFD5347EDDEEF5AD92A5'
Get-Paquete firebird 'https://github.com/FirebirdSQL/firebird/releases/download/v3.0.14/Firebird-3.0.14.33856-0-Win32.zip' 'CE79BDFE00C582590C22D82B6A8261F308E2890DE0F53E435D5A6B1588679282'

if (Test-Path salida\app) { Remove-Item salida\app -Recurse -Force }
& "$env:ProgramFiles\dotnet\dotnet.exe" build ..\src\Kexi.App\Kexi.App.csproj -c Release -nologo -v q "-p:OutDir=$PSScriptRoot\salida\app\"
if ($LASTEXITCODE) { throw 'Kexi no compila.' }
& cache\inno\tools\ISCC.exe /Q kexi.iss
if ($LASTEXITCODE) { throw 'No se pudo armar el instalador.' }
Get-ChildItem salida\*.exe | ForEach-Object { "{0}  ({1:N1} MB)" -f $_.FullName, ($_.Length / 1MB) }
