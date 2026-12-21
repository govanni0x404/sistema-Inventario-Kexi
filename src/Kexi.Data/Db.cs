using System;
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

        public static FbConnection Abrir()
        {
            if (_cadena == null) throw new InvalidOperationException("La base de datos no está configurada.");
            var cn = new FbConnection(_cadena);
            cn.Open();
            return cn;
        }

        /// <summary>
        /// Ejecuta el trabajo en una transacción: se guarda todo o nada. Si otro equipo está moviendo
        /// los mismos datos, espera su turno; si aun así chocan, deshace y reintenta desde cero.
        /// </summary>
        public static void EnTransaccion(Action<FbConnection, FbTransaction> trabajo)
        {
            const int intentos = 5;
            for (int i = 1; ; i++)
            {
                try
                {
                    using (var cn = Abrir())
                    using (var tx = cn.BeginTransaction(new FbTransactionOptions
                    {
                        TransactionBehavior = FbTransactionBehavior.ReadCommitted | FbTransactionBehavior.RecVersion |
                                              FbTransactionBehavior.Write | FbTransactionBehavior.Wait,
                        WaitTimeout = TimeSpan.FromSeconds(10)
                    }))
                    {
                        trabajo(cn, tx);
                        tx.Commit();
                        return;
                    }
                }
                catch (FbException ex) when (EsChoque(ex))
                {
                    if (i == intentos)
                        throw new ValidacionException("Otro equipo está usando estos mismos datos. No se guardó nada: intente de nuevo.");
                    System.Threading.Thread.Sleep(40 * i);
                }
            }
        }

        // 335544336 = deadlock, 335544345 = lock_conflict, 335544510 = lock_timeout
        private static bool EsChoque(FbException ex) =>
            ex.ErrorCode == 335544336 || ex.ErrorCode == 335544345 || ex.ErrorCode == 335544510;

        /// <summary>Prueba la conexión y devuelve null si funciona, o el mensaje de error.</summary>
        public static string ProbarConexion(ConfigEquipo cfg)
        {
            try
            {
                using (var cn = new FbConnection(ArmarCadena(cfg)))
                {
                    cn.Open();
                    using (var cmd = new FbCommand("SELECT 1 FROM RDB$DATABASE", cn)) cmd.ExecuteScalar();
                }
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }
    }
}
