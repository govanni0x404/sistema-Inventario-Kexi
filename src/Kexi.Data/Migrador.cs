using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using FirebirdSql.Data.FirebirdClient;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>
    /// Crea o actualiza las tablas de la base de datos automáticamente al abrir el programa.
    /// Cada script "Scripts/NNN_nombre.sql" se ejecuta una sola vez y queda anotado en VERSION_ESQUEMA.
    /// </summary>
    public static class Migrador
    {
        /// <param name="permitirCambios">
        /// true solo en la Caja principal. Un equipo secundario nunca cambia la BD:
        /// si encuentra actualizaciones pendientes, pide actualizar primero la Caja.
        /// </param>
        public static int Ejecutar(bool permitirCambios)
        {
            int aplicados = 0;
            using (var cn = Db.Abrir())
            {
                var scripts = LeerScripts();

                var existentes = ExisteTablaVersion(cn) ? VersionesAplicadas(cn) : new HashSet<int>();
                if (existentes.Count > 0 && existentes.Max() > scripts.Max(s => s.version))
                    throw new InvalidOperationException(
                        "La base de datos es de una versión más nueva de Kexi. Actualice Kexi en este equipo.");

                if (!permitirCambios)
                {
                    if (scripts.Any(s => !existentes.Contains(s.version)))
                        throw new InvalidOperationException(
                            "La base de datos de la Caja principal es de una versión anterior a este programa. " +
                            "Actualice e inicie Kexi primero en la Caja principal.");
                    return 0;
                }

                AsegurarTablaVersion(cn);
                var hechos = VersionesAplicadas(cn);

                foreach (var (version, nombre, sql) in scripts)
                {
                    if (hechos.Contains(version)) continue;

                    // En Firebird, cada sentencia DDL debe confirmarse antes de usar la tabla nueva,
                    // por eso cada sentencia va en su propia transacción.
                    foreach (var sentencia in Separar(sql))
                        if (!YaHecha(cn, sentencia)) EjecutarSql(cn, sentencia);

                    EjecutarSql(cn, "INSERT INTO VERSION_ESQUEMA (VERSION, NOMBRE) VALUES (@v, @n)",
                        ("@v", version), ("@n", nombre));
                    aplicados++;
                }

                CrearAdminSiNoExiste(cn);
                ProductoRepo.CompletarCodigosPrincipales(cn);
                EjecutarSql(cn, "DELETE FROM OPERACIONES WHERE FECHA < DATEADD(-7 DAY TO CURRENT_TIMESTAMP)");
            }
            return aplicados;
        }

        /// <summary>
        /// true si la tabla, columna o índice que crea esta sentencia ya existe: así un script que se cortó
        /// a la mitad (apagón) se puede repetir completo.
        /// </summary>
        private static bool YaHecha(FbConnection cn, string sentencia)
        {
            var m = Regex.Match(sentencia, @"^\s*(?:CREATE\s+(TABLE)\s+(\w+)|CREATE\s+(?:UNIQUE\s+|ASCENDING\s+|DESCENDING\s+)*(INDEX)\s+(\w+)|ALTER\s+TABLE\s+(\w+)\s+ADD\s+(?!CONSTRAINT\b)(\w+))", RegexOptions.IgnoreCase);
            if (!m.Success) return false;
            var (sql, a, b) = m.Groups[1].Success ? ("SELECT COUNT(*) FROM RDB$RELATIONS WHERE RDB$RELATION_NAME = @a", m.Groups[2].Value, (string)null)
                : m.Groups[3].Success ? ("SELECT COUNT(*) FROM RDB$INDICES WHERE RDB$INDEX_NAME = @a", m.Groups[4].Value, null)
                : ("SELECT COUNT(*) FROM RDB$RELATION_FIELDS WHERE RDB$RELATION_NAME = @a AND RDB$FIELD_NAME = @b", m.Groups[5].Value, m.Groups[6].Value);
            using (var cmd = new FbCommand(sql, cn))
            {
                cmd.Parameters.AddWithValue("@a", a.ToUpperInvariant());
                if (b != null) cmd.Parameters.AddWithValue("@b", b.ToUpperInvariant());
                return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
            }
        }

        /// <summary>Versión del esquema que usa este programa.</summary>
        public static int VersionPrograma => LeerScripts().Max(s => s.version);

        private static bool ExisteTablaVersion(FbConnection cn)
        {
            using (var cmd = new FbCommand(
                "SELECT COUNT(*) FROM RDB$RELATIONS WHERE RDB$RELATION_NAME = 'VERSION_ESQUEMA'", cn))
                return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        }

        /// <summary>Versión del esquema aplicada en la BD (0 si está vacía).</summary>
        public static int VersionActual()
        {
            using (var cn = Db.Abrir())
            {
                if (!ExisteTablaVersion(cn)) return 0;
                using (var cmd = new FbCommand("SELECT COALESCE(MAX(VERSION), 0) FROM VERSION_ESQUEMA", cn))
                    return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        private static void AsegurarTablaVersion(FbConnection cn)
        {
            if (ExisteTablaVersion(cn)) return;
            EjecutarSql(cn, @"CREATE TABLE VERSION_ESQUEMA (
                VERSION    INTEGER NOT NULL PRIMARY KEY,
                NOMBRE     VARCHAR(100) NOT NULL,
                APLICADO_EN TIMESTAMP DEFAULT CURRENT_TIMESTAMP NOT NULL)");
        }

        private static HashSet<int> VersionesAplicadas(FbConnection cn)
        {
            var set = new HashSet<int>();
            using (var cmd = new FbCommand("SELECT VERSION FROM VERSION_ESQUEMA", cn))
            using (var r = cmd.ExecuteReader())
                while (r.Read()) set.Add(r.GetInt32(0));
            return set;
        }

        /// <summary>Usuario inicial "admin" / clave "admin", obligado a cambiar la clave al entrar.</summary>
        private static void CrearAdminSiNoExiste(FbConnection cn)
        {
            using (var cmd = new FbCommand("SELECT COUNT(*) FROM USUARIOS", cn))
                if (Convert.ToInt32(cmd.ExecuteScalar()) > 0) return;

            EjecutarSql(cn,
                "INSERT INTO USUARIOS (USUARIO, NOMBRE, HASH_CLAVE, ROL, DEBE_CAMBIAR_CLAVE) " +
                "VALUES ('admin', 'Administrador', @h, 'ADMIN', TRUE)",
                ("@h", ClaveHasher.Hashear("admin")));
        }

        private static List<(int version, string nombre, string sql)> LeerScripts()
        {
            var asm = Assembly.GetExecutingAssembly();
            const string prefijo = "Kexi.Data.Scripts.";
            return asm.GetManifestResourceNames()
                .Where(n => n.StartsWith(prefijo) && n.EndsWith(".sql"))
                .Select(n =>
                {
                    var archivo = n.Substring(prefijo.Length);
                    var version = int.Parse(archivo.Substring(0, 3));
                    using (var s = asm.GetManifestResourceStream(n))
                    using (var lector = new StreamReader(s, Encoding.UTF8))
                        return (version, archivo, lector.ReadToEnd());
                })
                .OrderBy(x => x.version)
                .ToList();
        }

        /// <summary>Separa el script por ";" al final de línea e ignora los comentarios "--".</summary>
        internal static IEnumerable<string> Separar(string sql)
        {
            var actual = new StringBuilder();
            foreach (var lineaCruda in sql.Replace("\r", "").Split('\n'))
            {
                var linea = lineaCruda;
                int com = linea.IndexOf("--", StringComparison.Ordinal);
                if (com >= 0) linea = linea.Substring(0, com);
                if (linea.Trim().Length == 0) continue;

                var t = linea.TrimEnd();
                if (t.EndsWith(";"))
                {
                    actual.AppendLine(t.Substring(0, t.Length - 1));
                    var s = actual.ToString().Trim();
                    if (s.Length > 0) yield return s;
                    actual.Clear();
                }
                else actual.AppendLine(linea);
            }
            var resto = actual.ToString().Trim();
            if (resto.Length > 0) yield return resto;
        }

        private static void EjecutarSql(FbConnection cn, string sql, params (string, object)[] parametros)
        {
            using (var tx = cn.BeginTransaction())
            using (var cmd = new FbCommand(sql, cn, tx))
            {
                foreach (var (nombre, valor) in parametros) cmd.Parameters.AddWithValue(nombre, valor);
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
        }
    }
}
