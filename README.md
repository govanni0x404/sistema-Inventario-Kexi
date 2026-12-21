# Kexi — Inventario y Ventas (Chile)

Programa de escritorio para Windows 7 SP1 hasta Windows 11: C# WinForms (.NET Framework 4.8) + Firebird 3.

## Estructura
- `src/Kexi.Core`: lógica común (RUT, pesos CLP e IVA, claves, configuración del equipo)
- `src/Kexi.Data`: conexión a Firebird y scripts SQL (`Scripts/NNN_*.sql`, se aplican solos al abrir la Caja)
- `src/Kexi.App`: el programa con ventanas (`Kexi.exe`)
- `docker/docker-compose.dev.yml`: Firebird **solo para desarrollo**

## Desarrollo
```
docker compose -f docker/docker-compose.dev.yml -p kexi-dev up -d
dotnet build Kexi.sln
src\Kexi.App\bin\Debug\net48\Kexi.exe
```
Datos de conexión en desarrollo: servidor `localhost`, puerto `3050`,
base de datos `/var/lib/firebird/data/kexi.fdb`, usuario `KEXI`, clave `kexi_dev`.

Usuario inicial del sistema: `admin` / `admin` (obliga a cambiar la clave).

## Instalador
```
powershell -ExecutionPolicy Bypass -File instalador\construir.ps1
```
Deja `instalador\salida\Kexi-Instalador-X.Y.Z.exe`. La primera vez descarga Firebird 3 e Inno Setup y comprueba su huella.
En la Caja instala un Firebird propio (servicio `FirebirdServerKexi`, puerto 3055, claves al azar). Los datos quedan en
`C:\ProgramData\Kexi` y no se borran al actualizar ni al desinstalar. Si algo falla: `C:\ProgramData\Kexi\instalacion.log`.
En Windows 7 hace falta .NET Framework 4.8 (si `ndp48-*.exe` está junto al instalador, se instala solo).

## Versión
Se cambia en `Directory.Build.props` (`<Version>`) y se muestra abajo a la derecha.
