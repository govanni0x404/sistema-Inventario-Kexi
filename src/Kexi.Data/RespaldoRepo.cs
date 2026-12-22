using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Dapper;
using FirebirdSql.Data.FirebirdClient;
using FirebirdSql.Data.Services;
using Kexi.Core;

namespace Kexi.Data
{
    public static class TipoRespaldo
    {
        public const string Manual = "manual", Automatico = "automatico", AntesDeRestaurar = "antes-de-restaurar", AntesDeImportar = "antes-de-importar", AntesDeActualizar = "antes-de-actualizar", AntesDePonerEnCero = "antes-de-poner-en-0";

        public static string Nombre(string tipo) =>
            tipo == Automatico ? "Automático" : tipo == AntesDeRestaurar ? "Antes de restaurar" : tipo == AntesDeImportar ? "Antes de importar" : tipo == AntesDeActualizar ? "Antes de actualizar Kexi" : tipo == AntesDePonerEnCero ? "Antes de poner el inventario en 0" : "Manual";
    }

    public class ArchivoRespaldo
    {
        public string Ruta { get; set; }
        public DateTime Fecha { get; set; }
        public string Tipo { get; set; }
        public long Bytes { get; set; }
    }

    /// <summary>Lo que trae adentro un respaldo ya revisado.</summary>
    public class InfoRespaldo
    {
        public string Ruta { get; set; }
        public DateTime Fecha { get; set; }
        public string VersionKexi { get; set; }
        public int Esquema { get; set; }
        public string Negocio { get; set; }
        public int Productos { get; set; }
        public int Ventas { get; set; }
    }

    /// <summary>El usuario de Kexi no puede crear bases de datos: falta el permiso que da el administrador de Firebird.</summary>
    public class FaltaPermisoException : ValidacionException
    {
        public FaltaPermisoException() : base("Falta un permiso de Firebird para poder restaurar.") { }
    }

    /// <summary>
    /// Respaldos de la base de datos. Cada uno es un .zip con el respaldo estándar de Firebird (kexi.fbk)
    /// y un texto con sus datos y su huella SHA-256, para detectar archivos dañados.
    /// Se puede seguir vendiendo mientras se respalda.
    /// </summary>
    public static class RespaldoRepo
    {
        public const int AutomaticosQueSeGuardan = 30;
        private const string ArchivoFbk = "kexi.fbk", ArchivoDatos = "datos.txt", FormatoFecha = "yyyy-MM-dd HH.mm.ss";
        private static readonly Regex Nombre = new Regex(@"^Kexi (\d{4}-\d\d-\d\d \d\d\.\d\d\.\d\d) (manual|automatico|antes-de-restaurar|antes-de-importar|antes-de-actualizar|antes-de-poner-en-0)\.zip$", RegexOptions.IgnoreCase);
        private static readonly object Turno = new object(); // un respaldo o restauración a la vez

        // ---------------------------------------------------------------- Respaldar

        /// <summary>Crea un respaldo, lo revisa y devuelve su ruta. Si algo falla no deja archivos a medias.</summary>
        public static string Crear(string carpeta, string tipo)
        {
            lock (Turno)
            {
                Directory.CreateDirectory(carpeta);
                BorrarRestos(carpeta);
                var fecha = DateTime.Now;
                string final;
                while (File.Exists(final = Path.Combine(carpeta, $"Kexi {fecha.ToString(FormatoFecha, CultureInfo.InvariantCulture)} {tipo}.zip"))) fecha = fecha.AddSeconds(1);
                var temporal = final + ".tmp";
                try
                {
                    var datos = new StringBuilder();
                    using (var cn = Db.Abrir())
                    {
                        datos.AppendLine("Fecha=" + fecha.ToString(FormatoFecha, CultureInfo.InvariantCulture));
                        datos.AppendLine("VersionKexi=" + VersionApp.Texto);
                        datos.AppendLine("Esquema=" + cn.ExecuteScalar<int>("SELECT MAX(VERSION) FROM VERSION_ESQUEMA"));
                        datos.AppendLine("Negocio=" + cn.ExecuteScalar<string>("SELECT VALOR FROM CONFIGURACION WHERE CLAVE = 'NEGOCIO_NOMBRE'"));
                        datos.AppendLine("Productos=" + cn.ExecuteScalar<int>("SELECT COUNT(*) FROM PRODUCTOS"));
                        datos.AppendLine("Ventas=" + cn.ExecuteScalar<int>("SELECT COUNT(*) FROM VENTAS"));
                    }
                    using (var archivo = new FileStream(temporal, FileMode.Create))
                    using (var zip = new ZipArchive(archivo, ZipArchiveMode.Create))
                    using (var sha = SHA256.Create())
                    {
                        using (var salida = new CryptoStream(zip.CreateEntry(ArchivoFbk, CompressionLevel.Fastest).Open(), sha, CryptoStreamMode.Write))
                            new FbStreamingBackup(Db.CadenaPara(null)) { OutputStream = salida }.Execute();
                        datos.AppendLine("Sha256=" + Hex(sha.Hash));
                        using (var w = new StreamWriter(zip.CreateEntry(ArchivoDatos).Open(), new UTF8Encoding(false))) w.Write(datos.ToString());
                    }
                    Revisar(temporal); // se vuelve a leer del disco: así se detecta un pendrive malo
                    File.Move(temporal, final);
                    return final;
                }
                finally
                {
                    if (File.Exists(temporal)) try { File.Delete(temporal); } catch (IOException) { }
                }
            }
        }

        /// <summary>Copia un respaldo a la segunda carpeta (pendrive, otro disco) y revisa la copia.</summary>
        public static void Copiar(string respaldo, string carpetaCopia)
        {
            var destino = Path.Combine(carpetaCopia, Path.GetFileName(respaldo));
            if (File.Exists(destino)) return;
            var temporal = destino + ".tmp";
            try
            {
                Directory.CreateDirectory(carpetaCopia);
                BorrarRestos(carpetaCopia);
                File.Copy(respaldo, temporal, true);
                Revisar(temporal);
                File.Move(temporal, destino);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ValidacionException || ex is ArgumentException || ex is NotSupportedException)
            {
                try { if (File.Exists(temporal)) File.Delete(temporal); } catch (Exception) { }
                throw new ValidacionException($"El respaldo se guardó en este equipo, pero no se pudo copiar a {carpetaCopia}. ¿Está conectado el pendrive o disco?");
            }
        }

        /// <summary>
        /// Respaldo diario: hace el de hoy si falta, lo copia a la segunda carpeta si falta y borra los
        /// automáticos más antiguos. Nunca borra los manuales. Se puede llamar muchas veces al día.
        /// </summary>
        public static ArchivoRespaldo Diario(string carpeta, string carpetaCopia)
        {
            var hoy = Listar(carpeta).FirstOrDefault(r => r.Tipo == TipoRespaldo.Automatico && r.Fecha.Date == DateTime.Today);
            if (hoy == null)
            {
                var ruta = Crear(carpeta, TipoRespaldo.Automatico);
                hoy = Listar(carpeta).First(r => r.Ruta == ruta);
                BorrarAntiguos(carpeta);
            }
            if (!string.IsNullOrEmpty(carpetaCopia))
            {
                Copiar(hoy.Ruta, carpetaCopia);
                BorrarAntiguos(carpetaCopia);
            }
            return hoy;
        }

        /// <summary>Respaldos de una carpeta, del más nuevo al más antiguo.</summary>
        public static List<ArchivoRespaldo> Listar(string carpeta)
        {
            var r = new List<ArchivoRespaldo>();
            if (string.IsNullOrEmpty(carpeta) || !Directory.Exists(carpeta)) return r;
            foreach (var f in new DirectoryInfo(carpeta).GetFiles("Kexi *.zip"))
            {
                var m = Nombre.Match(f.Name);
                if (m.Success && DateTime.TryParseExact(m.Groups[1].Value, FormatoFecha, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha))
                    r.Add(new ArchivoRespaldo { Ruta = f.FullName, Fecha = fecha, Tipo = m.Groups[2].Value.ToLowerInvariant(), Bytes = f.Length });
            }
            return r.OrderByDescending(x => x.Fecha).ToList();
        }

        /// <summary>Respaldo previo a una importación, para poder volver atrás. Se conservan los últimos 5.</summary>
        public static void CrearAntesDeImportar(string carpeta)
        {
            Crear(carpeta, TipoRespaldo.AntesDeImportar);
            BorrarAntiguos(carpeta, TipoRespaldo.AntesDeImportar, 5);
        }

        private static void BorrarAntiguos(string carpeta, string tipo = TipoRespaldo.Automatico, int conservar = AutomaticosQueSeGuardan)
        {
            foreach (var viejo in Listar(carpeta).Where(r => r.Tipo == tipo).Skip(conservar))
                try { File.Delete(viejo.Ruta); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>Restos de un respaldo interrumpido (por ejemplo, por un corte de luz).</summary>
        private static void BorrarRestos(string carpeta)
        {
            foreach (var f in new DirectoryInfo(carpeta).GetFiles("Kexi *.zip.tmp").Where(f => f.LastWriteTime < DateTime.Now.AddDays(-1)))
                try { f.Delete(); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        // ---------------------------------------------------------------- Revisar

        /// <summary>
        /// Comprueba que el archivo esté completo y sin daños, y devuelve sus datos. Es obligatorio antes de
        /// restaurar: con un respaldo cortado, Firebird se queda esperando para siempre.
        /// </summary>
        public static InfoRespaldo Revisar(string ruta)
        {
            try
            {
                using (var zip = ZipFile.OpenRead(ruta))
                {
                    var fbk = zip.GetEntry(ArchivoFbk);
                    var txt = zip.GetEntry(ArchivoDatos);
                    if (fbk == null || txt == null) throw new ValidacionException("Ese archivo no es un respaldo de Kexi.");
                    var datos = new Dictionary<string, string>();
                    using (var lector = new StreamReader(txt.Open(), Encoding.UTF8))
                        for (string l; (l = lector.ReadLine()) != null;)
                        {
                            int i = l.IndexOf('=');
                            if (i > 0) datos[l.Substring(0, i)] = l.Substring(i + 1);
                        }
                    using (var sha = SHA256.Create())
                    using (var s = fbk.Open())
                        if (fbk.Length == 0 || Hex(sha.ComputeHash(s)) != datos["Sha256"]) throw new InvalidDataException();
                    return new InfoRespaldo
                    {
                        Ruta = ruta, Fecha = DateTime.ParseExact(datos["Fecha"], FormatoFecha, CultureInfo.InvariantCulture),
                        VersionKexi = datos["VersionKexi"], Esquema = int.Parse(datos["Esquema"]), Negocio = datos["Negocio"],
                        Productos = int.Parse(datos["Productos"]), Ventas = int.Parse(datos["Ventas"])
                    };
                }
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is KeyNotFoundException || ex is FormatException || ex is EndOfStreamException)
            {
                throw new ValidacionException("Ese respaldo está dañado o incompleto. Use otro.");
            }
        }

        // ---------------------------------------------------------------- Restaurar

        /// <summary>
        /// Reemplaza todos los datos por los del respaldo. La base real no se toca hasta haber restaurado
        /// y revisado el respaldo en una base aparte y haber guardado una copia de lo actual.
        /// Devuelve la ruta de esa copia.
        /// </summary>
        public static string Restaurar(string respaldo, string carpetaSeguridad, Action<string> avance)
        {
            lock (Turno)
            {
                Db.Pausada = true;
                try { return RestaurarSinPausa(respaldo, carpetaSeguridad, avance); }
                finally { Db.Pausada = false; }
            }
        }

        private static string RestaurarSinPausa(string respaldo, string carpetaSeguridad, Action<string> avance)
        {
            avance("Revisando el archivo...");
            var info = Revisar(respaldo);
            if (info.Esquema > Migrador.VersionPrograma)
                throw new ValidacionException($"Ese respaldo es de un Kexi más nuevo ({info.VersionKexi}). Actualice Kexi antes de restaurarlo.");
            string real;
            using (var cn = Db.Abrir()) real = cn.ExecuteScalar<string>("SELECT MON$DATABASE_NAME FROM MON$DATABASE");
            ExigirNadieConectado();

            avance("Probando el respaldo en una base aparte...");
            var prueba = Regex.Replace(real, @"\.[^.\\/]*$", "") + "_prueba_" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".fdb";
            try
            {
                Enviar(respaldo, prueba, FbRestoreFlags.Create);
                using (var cn = new FbConnection(Db.CadenaPara(prueba)))
                {
                    cn.Open();
                    if (cn.ExecuteScalar<int>("SELECT MAX(VERSION) FROM VERSION_ESQUEMA") != info.Esquema ||
                        cn.ExecuteScalar<int>("SELECT COUNT(*) FROM PRODUCTOS") < info.Productos ||
                        cn.ExecuteScalar<int>("SELECT COUNT(*) FROM VENTAS") < info.Ventas ||
                        cn.ExecuteScalar<int>("SELECT COUNT(*) FROM USUARIOS WHERE ROL = 'ADMIN' AND ACTIVO") == 0)
                        throw new ValidacionException("El respaldo no trae todos los datos. No se cambió nada: use otro.");
                }
            }
            catch (FbException ex) when (ex.ErrorCode == 335544352) // isc_no_priv
            {
                throw new FaltaPermisoException();
            }
            finally
            {
                // Si no alcanzó a crearse, la librería falla de varias formas: no debe tapar el error verdadero
                try { FbConnection.DropDatabase(Db.CadenaPara(prueba)); } catch (Exception) { }
            }

            avance("Guardando una copia de los datos actuales...");
            var seguridad = Crear(carpetaSeguridad, TipoRespaldo.AntesDeRestaurar);

            avance("Restaurando. No apague el equipo...");
            ExigirNadieConectado();
            try
            {
                Enviar(respaldo, real, FbRestoreFlags.Replace);
                FbConnection.ClearAllPools();
                Migrador.Ejecutar(permitirCambios: true); // un respaldo antiguo se pone al día
            }
            catch (FbException ex) when (ex.Message.Contains("could not drop database"))
            {
                // Otro equipo se conectó justo ahora: Firebird no tocó nada y ya puede haber ventas nuevas, no hay que volver atrás
                throw new ValidacionException("Otro equipo se conectó en ese momento. No se cambió nada: cierre Kexi en los demás equipos e intente de nuevo.");
            }
            catch (Exception ex)
            {
                avance("Algo falló. Volviendo a los datos que había...");
                VolverAtras(seguridad, real, ex);
            }
            return seguridad;
        }

        private static void VolverAtras(string seguridad, string real, Exception causa)
        {
            FbConnection.ClearAllPools();
            try
            {
                bool existe;
                try { using (var cn = new FbConnection(Db.CadenaPara(real))) { cn.Open(); existe = true; } }
                catch (FbException) { existe = false; }
                // Si Firebird no alcanzó a borrarla, igual se repone: pudo quedar con los datos del respaldo
                Enviar(seguridad, real, existe ? FbRestoreFlags.Replace : FbRestoreFlags.Create);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"No se pudo restaurar ({causa.Message}) ni volver atrás ({ex.Message}).\n\nSus datos están a salvo en:\n{seguridad}\n\nNo borre ese archivo.", ex);
            }
            finally
            {
                FbConnection.ClearAllPools();
            }
            throw new InvalidOperationException("No se pudo restaurar, pero sus datos quedaron como estaban.\n\nDetalle: " + causa.Message, causa);
        }

        private static void Enviar(string respaldo, string rutaBd, FbRestoreFlags modo)
        {
            using (var zip = ZipFile.OpenRead(respaldo))
            using (var s = zip.GetEntry(ArchivoFbk).Open())
                new FbStreamingRestore(Db.CadenaPara(rutaBd)) { InputStream = s, Options = modo, Verbose = true }.Execute();
        }

        private static void ExigirNadieConectado()
        {
            for (int intento = 1; ; intento++)
            {
                FbConnection.ClearAllPools(); // las conexiones de este mismo programa
                List<string> otros;
                using (var cn = new FbConnection(Db.CadenaPara(null)))
                {
                    cn.Open();
                    otros = cn.Query<string>("SELECT DISTINCT COALESCE(MON$REMOTE_HOST, MON$REMOTE_ADDRESS) FROM MON$ATTACHMENTS " +
                                             "WHERE MON$ATTACHMENT_ID <> CURRENT_CONNECTION AND MON$REMOTE_ADDRESS IS NOT NULL").ToList();
                }
                if (otros.Count == 0) return;
                if (intento == 4)
                    throw new ValidacionException($"La base de datos está en uso desde: {string.Join(", ", otros)}.\n\nCierre Kexi en los demás equipos e intente de nuevo. No se cambió nada.");
                System.Threading.Thread.Sleep(500);
            }
        }

        /// <summary>Da al usuario de Kexi el permiso para restaurar. Se hace una sola vez; la clave no se guarda.</summary>
        public static void DarPermiso(string claveSysdba)
        {
            var usuario = new FbConnectionStringBuilder(Db.CadenaPara(null)).UserID.ToUpperInvariant();
            if (!Regex.IsMatch(usuario, "^[A-Z][A-Z0-9_$]*$")) throw new ValidacionException("El nombre de usuario de la base de datos no es válido.");
            try
            {
                using (var cn = new FbConnection(new FbConnectionStringBuilder(Db.CadenaPara(null)) { UserID = "SYSDBA", Password = claveSysdba }.ToString()))
                {
                    cn.Open();
                    cn.Execute("GRANT CREATE DATABASE TO USER " + usuario);
                }
            }
            catch (FbException ex) when (ex.ErrorCode == 335544472) // isc_login
            {
                throw new ValidacionException("La clave de SYSDBA no es correcta.");
            }
        }

        private static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", "");
    }
}
