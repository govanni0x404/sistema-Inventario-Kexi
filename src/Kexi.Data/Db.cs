using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using FirebirdSql.Data.FirebirdClient;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>Crea conexiones a la base de datos de la Caja principal.</summary>
    public static class Db
    {
        private static string _cadena;

        static Db()
        {
            // Columnas tipo PRECIO_VENTA se asignan a propiedades tipo PrecioVenta
            Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;
        }

        public static void Configurar(ConfigEquipo cfg)
        {
            _cadena = ArmarCadena(cfg);
            _servidor = cfg.Servidor;
            _puerto = cfg.Puerto;
            Interlocked.Exchange(ref _ultimoUso, unchecked(Environment.TickCount - 1_000_000));
        }

        public static string ArmarCadena(ConfigEquipo cfg)
        {
            var b = new FbConnectionStringBuilder
            {
                DataSource = cfg.Servidor,
                Port = cfg.Puerto,
                Database = cfg.RutaBd,
                UserID = cfg.Usuario,
                Password = cfg.Clave,
                Charset = "UTF8",
                Dialect = 3,
                Pooling = true,          // reutiliza conexiones: más rápido
                MinPoolSize = 1,
                MaxPoolSize = 20,
                ConnectionTimeout = 5,   // en red local, 5 segundos es más que suficiente
                ServerType = FbServerType.Default
            };
            return b.ToString();
        }

        /// <summary>Cadena sin reutilizar conexiones, para respaldar y restaurar. ruta null = la base en uso.</summary>
        internal static string CadenaPara(string ruta)
        {
            if (_cadena == null) throw new InvalidOperationException("La base de datos no está configurada.");
            var b = new FbConnectionStringBuilder(_cadena) { Pooling = false };
            if (ruta != null) b.Database = ruta;
            return b.ToString();
        }

        private const int IscUnica = 335544665, IscPrivilegio = 335544472, IscArchivo = 335544344;
        private static readonly HashSet<int> CodigosRed = new HashSet<int>
        {
            335544721, 335544722, 335544723, 335544724, 335544725, 335544726, 335544727, // red: conectar, leer, escribir
            335544741, 335544856, 335544528                                              // conexión perdida o cerrada por el servidor
        };
        private static string _servidor;
        private static int _puerto;
        private static long _ultimoUso; // Environment.TickCount de la última vez que se comprobó la red

        /// <summary>true mientras se restaura un respaldo: nadie más debe conectarse.</summary>
        public static volatile bool Pausada;

        /// <summary>
        /// La ventana que espera cuando la red se corta justo al guardar. Recibe una función que comprueba
        /// (true = se guardó, false = no se guardó, null = aún sin red) y devuelve el resultado final.
        /// </summary>
        public static Func<Func<bool?>, bool?> EsperarResultado { get; set; }

        /// <summary>true si el error es de conexión con la Caja, y no de los datos.</summary>
        public static bool EsRed(Exception ex)
        {
            for (; ex != null; ex = ex.InnerException)
                if (ex is SinConexionException || ex is SocketException || (ex is FbException f && CodigosRed.Contains(f.ErrorCode))) return true;
            return false;
        }

        public static FbConnection Abrir()
        {
            var cn = new FbConnection(_cadena ?? throw new InvalidOperationException("La base de datos no está configurada."));
            try
            {
                // Tras una pausa, la conexión guardada puede estar muerta (cable, wifi, Caja reiniciada): se prueba antes de usarla
                bool probar = Math.Abs(unchecked(Environment.TickCount - Interlocked.Read(ref _ultimoUso))) > 5000;
                if (probar) Alcanzar(_servidor, _puerto);
                cn.Open();
                if (probar)
                    try { Ping(cn); }
                    catch (Exception)
                    {
                        Soltar(cn);
                        FbConnection.ClearAllPools();
                        cn = new FbConnection(_cadena);
                        cn.Open();
                        Ping(cn);
                    }
                if (probar) Interlocked.Exchange(ref _ultimoUso, Environment.TickCount); // solo cuenta si de verdad respondió
                return cn;
            }
            catch (Exception)
            {
                Soltar(cn);
                OlvidarConexiones();
                throw;
            }
        }

        /// <summary>
        /// Comprueba en 3 segundos que la Caja responda. Sin esto, con la Caja apagada
        /// Windows tarda más de 20 segundos en rendirse y Kexi quedaría congelado.
        /// </summary>
        private static void Alcanzar(string servidor, int puerto)
        {
            using (var tcp = new TcpClient())
            {
                bool ok = false;
                try
                {
                    var t = tcp.ConnectAsync(servidor, puerto);
                    // Si se rinde antes, el error tardío no debe quedar sin atender
                    t.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    ok = t.Wait(3000);
                }
                catch (AggregateException) { }
                if (!ok) throw new SinConexionException("No hay conexión con la Caja principal.");
            }
        }

        private static void Ping(FbConnection cn)
        {
            using (var cmd = new FbCommand("SELECT 1 FROM RDB$DATABASE", cn)) cmd.ExecuteScalar();
        }

        private static void Soltar(IDisposable x)
        {
            try { x?.Dispose(); } catch (Exception) { } // con la red cortada, hasta cerrar puede fallar
        }

        /// <summary>Descarta las conexiones guardadas: la próxima vez se conecta de nuevo.</summary>
        public static void OlvidarConexiones()
        {
            Interlocked.Exchange(ref _ultimoUso, unchecked(Environment.TickCount - 1_000_000));
            try { FbConnection.ClearAllPools(); } catch (Exception) { }
        }

        private static FbTransactionOptions Opciones(int esperaSegundos) => new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.ReadCommitted | FbTransactionBehavior.RecVersion |
                                  FbTransactionBehavior.Write | FbTransactionBehavior.Wait,
            WaitTimeout = TimeSpan.FromSeconds(esperaSegundos)
        };

        private const int EsperaBloqueo = 10;
        internal static int SegundosTrabada = 90;

        /// <summary>
        /// Ejecuta el trabajo en una transacción: se guarda todo o nada. Si otro equipo está moviendo
        /// los mismos datos, espera su turno; si aun así chocan, deshace y reintenta desde cero.
        /// Si la red se corta justo al confirmar, averigua si quedó guardado: nunca se duplica una venta.
        /// </summary>
        public static void EnTransaccion(Action<FbConnection, FbTransaction> trabajo)
        {
            const int intentos = 5;
            for (int i = 1; ; i++)
            {
                var clave = Guid.NewGuid().ToString("N");
                bool confirmando = false;
                FbConnection cn = null;
                FbTransaction tx = null;
                try
                {
                    cn = Abrir();
                    tx = cn.BeginTransaction(Opciones(EsperaBloqueo));
                    using (var cmd = new FbCommand("INSERT INTO OPERACIONES (CLAVE) VALUES (@c)", cn, tx))
                    {
                        cmd.Parameters.AddWithValue("@c", clave);
                        cmd.ExecuteNonQuery();
                    }
                    trabajo(cn, tx);
                    confirmando = true;
                    tx.Commit();
                    return;
                }
                catch (FbException ex) when (EsChoque(ex))
                {
                    Soltar(tx);
                    Soltar(cn);
                    if (i == intentos)
                        throw new ValidacionException("Otro equipo está usando estos mismos datos. No se guardó nada: intente de nuevo.");
                    LiberarTrabadas();
                    Thread.Sleep(40 * i);
                }
                catch (Exception ex) when (confirmando || EsRed(ex))
                {
                    Soltar(tx);
                    Soltar(cn);
                    OlvidarConexiones();
                    if (confirmando)
                    {
                        if (SeGuardo(clave)) return;
                        throw new SinConexionException("Se cortó la conexión y la operación no se guardó. Puede repetirla.");
                    }
                    // Todavía no se confirmaba nada: repetir es seguro
                    if (i >= 2) throw new SinConexionException("No hay conexión con la Caja principal. No se guardó nada.", ex);
                    Thread.Sleep(300);
                }
                finally
                {
                    Soltar(tx);
                    Soltar(cn);
                }
            }
        }

        private static bool SeGuardo(string clave)
        {
            bool? r = null;
            for (int i = 0; i < 3 && r == null; i++)
            {
                if (i > 0) Thread.Sleep(500);
                r = Comprobar(clave);
            }
            if (r == null && EsperarResultado != null) r = EsperarResultado(() => Comprobar(clave));
            return r ?? throw new ResultadoInciertoException();
        }

        /// <summary>
        /// ¿Quedó guardada la operación? Intenta ocupar su clave: si lo logra, la operación no se guardó y ya nunca
        /// podrá guardarse; si la clave existe, sí se guardó. Si todavía está en curso en el servidor, espera.
        /// </summary>
        private static bool? Comprobar(string clave)
        {
            FbConnection cn = null;
            FbTransaction tx = null;
            try
            {
                cn = Abrir();
                try
                {
                    tx = cn.BeginTransaction(Opciones(3));
                    using (var cmd = new FbCommand("INSERT INTO OPERACIONES (CLAVE, ANULADA) VALUES (@c, TRUE)", cn, tx))
                    {
                        cmd.Parameters.AddWithValue("@c", clave);
                        cmd.ExecuteNonQuery();
                    }
                    tx.Commit();
                    return false;
                }
                catch (FbException ex) when (EsRepetido(ex))
                {
                    Soltar(tx);
                    tx = null;
                    // Puede ser la operación, o una comprobación anterior cuya respuesta también se perdió
                    using (var cmd = new FbCommand("SELECT ANULADA FROM OPERACIONES WHERE CLAVE = @c", cn))
                    {
                        cmd.Parameters.AddWithValue("@c", clave);
                        var anulada = cmd.ExecuteScalar();
                        return anulada == null ? (bool?)null : !Convert.ToBoolean(anulada);
                    }
                }
            }
            catch (Exception)
            {
                Soltar(tx);
                Soltar(cn);
                OlvidarConexiones();
                return null;
            }
            finally
            {
                Soltar(tx);
                Soltar(cn);
            }
        }

        /// <summary>
        /// Si un equipo se apagó en medio de una venta, el servidor puede dejar sus datos bloqueados por horas.
        /// Corta solo transacciones de Kexi que guardan datos (se reconocen por su tiempo de espera), sin nada en curso (estado 0) y con
        /// más de un minuto y medio: una normal dura menos de un segundo.
        /// </summary>
        private static void LiberarTrabadas()
        {
            try
            {
                using (var cn = Abrir())
                using (var cmd = new FbCommand(
                    "DELETE FROM MON$ATTACHMENTS WHERE MON$ATTACHMENT_ID <> CURRENT_CONNECTION AND MON$ATTACHMENT_ID IN " +
                    "(SELECT t.MON$ATTACHMENT_ID FROM MON$TRANSACTIONS t WHERE t.MON$STATE = 0 AND t.MON$READ_ONLY = 0 " +
                    $"AND t.MON$LOCK_TIMEOUT = {EsperaBloqueo} AND t.MON$TIMESTAMP < DATEADD(-{SegundosTrabada} SECOND TO CURRENT_TIMESTAMP))", cn))
                    cmd.ExecuteNonQuery();
            }
            catch (FbException) { }
        }

        /// <summary>true si el dato ya existe (código de barras, nombre o clave únicos).</summary>
        internal static bool EsRepetido(FbException ex) =>
            ex.ErrorCode == IscUnica || ex.Errors.Cast<FbError>().Any(e => e.Number == IscUnica);

        // 335544336 = deadlock, 335544345 = lock_conflict, 335544510 = lock_timeout
        private static bool EsChoque(FbException ex) =>
            ex.ErrorCode == 335544336 || ex.ErrorCode == 335544345 || ex.ErrorCode == 335544510;

        /// <summary>Prueba la conexión y devuelve null si funciona, o el mensaje de error.</summary>
        public static string ProbarConexion(ConfigEquipo cfg)
        {
            try
            {
                Alcanzar(cfg.Servidor, cfg.Puerto);
                using (var cn = new FbConnection(ArmarCadena(cfg)))
                {
                    cn.Open();
                    using (var cmd = new FbCommand("SELECT 1 FROM RDB$DATABASE", cn)) cmd.ExecuteScalar();
                }
                return null;
            }
            catch (Exception ex)
            {
                if (EsRed(ex)) return $"No responde {cfg.Servidor} (puerto {cfg.Puerto}). Revise que la Caja esté encendida, en la misma red y que la dirección sea correcta.";
                var codigo = (ex as FbException)?.ErrorCode;
                if (codigo == IscPrivilegio) return "El usuario o la clave de la base de datos no son correctos.";
                if (codigo == IscArchivo) return "La Caja responde, pero no existe esa base de datos. Revise el campo \"Base de datos\".";
                return ex.Message;
            }
        }
    }
}
