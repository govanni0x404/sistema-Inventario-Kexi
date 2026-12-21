using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using FirebirdSql.Data.FirebirdClient;
using Kexi.Core;
using Kexi.Data;
using Microsoft.Win32;

namespace Kexi.App
{
    /// <summary>
    /// Lo que hace el instalador después de copiar los archivos (con permisos de administrador):
    /// Kexi.exe /preparar-caja | /preparar-secundario | /quitar-servicio   [/silencioso]
    /// Se puede repetir: al actualizar conserva los datos, la clave y la configuración.
    /// </summary>
    internal static class Instalacion
    {
        private const string Servicio = "FirebirdServerKexi", Regla = "Kexi - Base de datos";
        private const int Puerto = 3055; // propio: no choca con el Firebird de otro programa (3050)

        private static string Firebird => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Firebird");
        private static string Datos => Path.Combine(ConfigEquipo.Carpeta, "Datos");

        /// <summary>null si los argumentos no son del instalador; si no, el código de salida.</summary>
        public static int? Atender(string[] args)
        {
            Action accion;
            switch (args.FirstOrDefault())
            {
                case "/preparar-caja": accion = PrepararCaja; break;
                case "/preparar-secundario": accion = PrepararSecundario; break;
                case "/quitar-servicio": accion = QuitarServicio; break;
                default: return null;
            }
            try
            {
                accion();
                Anotar("Listo: " + args[0]);
                return 0;
            }
            catch (Exception ex)
            {
                Anotar("ERROR en " + args[0] + ": " + ex);
                if (!args.Contains("/silencioso"))
                    MessageBox.Show("No se pudo terminar de preparar Kexi:\n\n" + ex.Message + "\n\nEl detalle quedó en " + RutaLog +
                        "\n\nSus datos no se borraron. Puede ejecutar el instalador de nuevo.", "Kexi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static void PrepararCaja()
        {
            var cfg = ConfigEquipo.Cargar();
            bool propia = cfg.Puerto == Puerto && cfg.Modo == ModoEquipo.Caja;
            if (ConfigEquipo.Existe && !propia && cfg.Modo == ModoEquipo.Caja && Db.ProbarConexion(cfg) == null)
            {
                Anotar("Este equipo ya usa otra base de datos que funciona: se respeta.");
                return;
            }

            Directory.CreateDirectory(Datos);
            // Todos los usuarios de Windows pueden usar Kexi, pero la base solo la toca el servicio (SID: sirve en cualquier idioma)
            Correr("icacls", $"\"{ConfigEquipo.Carpeta}\" /grant *S-1-5-32-545:(OI)(CI)M", obligatorio: false);
            Correr("icacls", $"\"{Datos}\" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F", obligatorio: true);

            bool existeServicio = ServicioExiste();
            if (existeServicio) Detener();
            EscribirConfiguracionFirebird();

            // La misma clave de antes si la hay: así los equipos secundarios siguen conectando tras actualizar o reinstalar
            var clave = propia && Regex.IsMatch(cfg.Clave, "^[A-Za-z0-9]{8,40}$") ? cfg.Clave : ClaveAlAzar(12);
            CrearUsuarios(clave);

            if (!existeServicio) Correr(Path.Combine(Firebird, "instsvc.exe"), "install -auto -name Kexi", obligatorio: true);
            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + Servicio, true))
                k?.SetValue("Environment", new[] { "FIREBIRD=" + Firebird, "FIREBIRD_LOCK=" + Bloqueos }, RegistryValueKind.MultiString);
            Correr("sc", $"failure {Servicio} reset= 86400 actions= restart/5000/restart/5000/restart/60000", obligatorio: false); // si se cae, se levanta solo
            Correr("net", "start " + Servicio, obligatorio: true);

            Correr("netsh", $"advfirewall firewall delete rule name=\"{Regla}\"", obligatorio: false);
            // Solo la red local puede llegar a la base
            Correr("netsh", $"advfirewall firewall add rule name=\"{Regla}\" dir=in action=allow protocol=TCP localport={Puerto} remoteip=localsubnet", obligatorio: false);

            cfg.Modo = ModoEquipo.Caja;
            cfg.Servidor = "localhost";
            cfg.Puerto = Puerto;
            cfg.RutaBd = "kexi";
            cfg.Usuario = "KEXI";
            cfg.Clave = clave;
            Db.Configurar(cfg);

            if (!File.Exists(Path.Combine(Datos, "kexi.fdb")))
            {
                Esperar(() => FbConnection.CreateDatabase(Db.ArmarCadena(cfg), 8192, true, false));
                Anotar("Base de datos creada.");
            }
            else
            {
                Esperar(() => { using (Db.Abrir()) { } });
                Anotar("Se conserva la base de datos que ya existía.");
                try { RespaldoRepo.Crear(cfg.CarpetaRespaldos, TipoRespaldo.Manual); }
                catch (Exception ex) { Anotar("Aviso: no se hizo el respaldo previo: " + ex.Message); }
            }
            Migrador.Ejecutar(permitirCambios: true);
            cfg.Guardar(); // al final: si algo falla antes, Kexi no queda apuntando a una base a medias
        }

        private static void PrepararSecundario()
        {
            var cfg = ConfigEquipo.Cargar();
            Directory.CreateDirectory(ConfigEquipo.Carpeta);
            Correr("icacls", $"\"{ConfigEquipo.Carpeta}\" /grant *S-1-5-32-545:(OI)(CI)M", obligatorio: false);
            if (ConfigEquipo.Existe && cfg.Clave.Length > 0 && (cfg.Modo == ModoEquipo.Secundario || Db.ProbarConexion(cfg) == null)) return;
            // Sin clave: al abrir, Kexi pide la dirección y la clave de la Caja
            cfg.Modo = ModoEquipo.Secundario;
            cfg.Servidor = "";
            cfg.Puerto = Puerto;
            cfg.RutaBd = "kexi";
            cfg.Usuario = "KEXI";
            cfg.Clave = "";
            cfg.Guardar();
        }

        private static void QuitarServicio()
        {
            Correr("netsh", $"advfirewall firewall delete rule name=\"{Regla}\"", obligatorio: false);
            if (!ServicioExiste()) return;
            Detener();
            // instsvc responde "bien" aunque no lo haya quitado: hay que comprobarlo
            for (int i = 0; i < 10 && ServicioExiste(); i++)
            {
                if (i > 0) Thread.Sleep(1000);
                Correr("sc", "delete " + Servicio, obligatorio: false);
            }
            if (ServicioExiste()) Anotar("Aviso: Windows terminará de quitar el servicio al reiniciar.");
        }

        private static void Detener()
        {
            using (var s = new ServiceController(Servicio))
            {
                if (s.Status == ServiceControllerStatus.Stopped) return;
                if (s.Status != ServiceControllerStatus.StopPending) s.Stop();
                s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(60));
            }
            Anotar("Servicio detenido.");
        }

        private static string Bloqueos => Path.Combine(Datos, "bloqueos");

        private static void EscribirConfiguracionFirebird()
        {
            Directory.CreateDirectory(Bloqueos);
            File.WriteAllText(Path.Combine(Firebird, "firebird.conf"),
                "# Escrito por el instalador de Kexi: los cambios a mano se pierden al actualizar\r\n" +
                $"RemoteServicePort = {Puerto}\r\nRemotePipeName = kexi\r\nIpcName = KEXI\r\nServerMode = Super\r\n" +
                "DefaultDbCachePages = 4096\r\n" + // 32 MB: rápido sin ahogar un equipo con poca memoria
                "AuthServer = Srp256, Srp\r\nUserManager = Srp\r\n" +
                $"DatabaseAccess = Restrict {Datos}\r\nExternalFileAccess = None\r\nUdfAccess = None\r\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(Firebird, "databases.conf"),
                $"kexi = {Path.Combine(Datos, "kexi.fdb")}\r\n" +
                "security.db = $(dir_secDb)/security3.fdb\r\n{\r\n  RemoteAccess = false\r\n  DefaultDbCachePages = 50\r\n}\r\n", new UTF8Encoding(false));
        }

        /// <summary>Con el servicio detenido, Firebird abre sus usuarios directo desde el disco.</summary>
        private static void CrearUsuarios(string clave)
        {
            var sysdba = ClaveAlAzar(20);
            var salida = Correr(Path.Combine(Firebird, "isql.exe"), "-q -b -user SYSDBA security.db", obligatorio: true, entrada:
                $"CREATE OR ALTER USER SYSDBA PASSWORD '{sysdba}' USING PLUGIN Srp;\r\n" +
                $"CREATE OR ALTER USER KEXI PASSWORD '{clave}' USING PLUGIN Srp;\r\nCOMMIT;\r\n" +
                "GRANT CREATE DATABASE TO USER KEXI;\r\nCOMMIT;\r\nEXIT;\r\n"); // sin este permiso no se puede restaurar un respaldo
            if (salida.Contains("SQLSTATE")) throw new InvalidOperationException("Firebird no pudo crear los usuarios.");
            File.WriteAllText(Path.Combine(Datos, "clave-sysdba.txt"), "Administrador de Firebird (solo para soporte)\r\nUsuario: SYSDBA\r\nClave: " + sysdba + "\r\n");
        }

        private static string ClaveAlAzar(int largo)
        {
            const string letras = "abcdefghjkmnpqrstuvwxyz23456789"; // sin caracteres que se confunden (l, 1, o, 0, i)
            var sb = new StringBuilder();
            using (var azar = RandomNumberGenerator.Create())
            {
                var b = new byte[1];
                while (sb.Length < largo)
                {
                    azar.GetBytes(b);
                    if (b[0] < 256 / letras.Length * letras.Length) sb.Append(letras[b[0] % letras.Length]);
                }
            }
            return sb.ToString();
        }

        private static bool ServicioExiste()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + Servicio)) return k != null;
        }

        /// <summary>El servicio puede tardar unos segundos en responder, sobre todo en un equipo antiguo.</summary>
        private static void Esperar(Action a)
        {
            var limite = DateTime.Now.AddSeconds(60);
            while (true)
                try { a(); return; }
                catch (Exception ex) when (Db.EsRed(ex) && DateTime.Now < limite) { Thread.Sleep(1000); }
        }

        private static string Correr(string programa, string argumentos, bool obligatorio, string entrada = null)
        {
            var info = new ProcessStartInfo(programa, argumentos)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                RedirectStandardInput = entrada != null, WorkingDirectory = Path.GetDirectoryName(Firebird)
            };
            // Si otro programa instaló su Firebird, que no se mezclen
            info.EnvironmentVariables["FIREBIRD"] = Firebird;
            info.EnvironmentVariables["FIREBIRD_LOCK"] = Bloqueos;
            info.EnvironmentVariables.Remove("ISC_USER");
            info.EnvironmentVariables.Remove("ISC_PASSWORD");
            using (var p = Process.Start(info))
            {
                var error = p.StandardError.ReadToEndAsync();
                var normal = p.StandardOutput.ReadToEndAsync();
                if (entrada != null)
                {
                    p.StandardInput.Write(entrada);
                    p.StandardInput.Close();
                }
                if (!p.WaitForExit(120_000))
                {
                    p.Kill();
                    throw new InvalidOperationException(Path.GetFileName(programa) + " no respondió.");
                }
                var texto = (normal.Result + error.Result).Trim();
                Anotar($"{Path.GetFileName(programa)} {(entrada == null ? argumentos : "")} -> {p.ExitCode} {texto}");
                if (obligatorio && p.ExitCode != 0) throw new InvalidOperationException($"Falló {Path.GetFileName(programa)}: {texto}");
                return texto;
            }
        }

        private static string RutaLog => Path.Combine(ConfigEquipo.Carpeta, "instalacion.log");

        private static void Anotar(string texto)
        {
            try
            {
                Directory.CreateDirectory(ConfigEquipo.Carpeta);
                File.AppendAllText(RutaLog, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {VersionApp.Texto} {texto}\r\n");
            }
            catch (Exception) { }
        }
    }
}
