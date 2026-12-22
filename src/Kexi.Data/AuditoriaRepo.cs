using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>Quién hizo qué, cuándo y en qué equipo.</summary>
    public static class AuditoriaRepo
    {
        /// <summary>Anota algo en la misma transacción del cambio: si el cambio no se guarda, la anotación tampoco.</summary>
        internal static void Registrar(IDbConnection cn, IDbTransaction tx, string accion, int? entidadId, string descripcion, Cambios cambios = null, int? usuarioId = null)
        {
            descripcion = descripcion?.Length > 200 ? descripcion.Substring(0, 200) : descripcion;
            int id = cn.ExecuteScalar<int>(
                "INSERT INTO AUDITORIA (ACCION, USUARIO_ID, EQUIPO_ID, ENTIDAD_ID, DESCRIPCION) VALUES (@accion, @usuario, @equipo, @entidadId, @descripcion) RETURNING ID",
                new { accion, usuario = usuarioId ?? Sesion.Usuario?.Id, equipo = EquipoId(cn, tx), entidadId, descripcion }, tx);
            if (cambios == null) return;
            foreach (var (campo, antes, despues) in cambios)
                cn.Execute("INSERT INTO AUDITORIA_CAMBIOS (AUDITORIA_ID, CAMPO, ANTES, DESPUES) VALUES (@id, @campo, @antes, @despues)", new { id, campo, antes, despues }, tx);
        }

        /// <summary>Anota algo que no cambia datos (entrar a Kexi, restaurar). Si no se puede, no detiene el trabajo.</summary>
        public static void Anotar(string accion, string descripcion, int? usuarioId = null)
        {
            try
            {
                Db.EnTransaccion((cn, tx) =>
                {
                    // Tras restaurar un respaldo, el usuario de la sesión puede no existir en los datos recuperados
                    int? u = usuarioId ?? Sesion.Usuario?.Id;
                    if (u != null && cn.ExecuteScalar<int>("SELECT COUNT(*) FROM USUARIOS WHERE ID = @u", new { u }, tx) == 0) u = null;
                    cn.Execute("INSERT INTO AUDITORIA (ACCION, USUARIO_ID, EQUIPO_ID, DESCRIPCION) VALUES (@accion, @u, @equipo, @descripcion)",
                        new { accion, u, equipo = EquipoId(cn, tx), descripcion = descripcion?.Length > 200 ? descripcion.Substring(0, 200) : descripcion }, tx);
                });
            }
            catch (Exception) { }
        }

        /// <summary>Este equipo en la tabla EQUIPOS; lo agrega la primera vez.</summary>
        internal static int EquipoId(IDbConnection cn, IDbTransaction tx, string nombre = null)
        {
            nombre = (nombre ?? ConfigEquipo.Actual?.NombreEquipo ?? "").Trim();
            if (nombre.Length == 0) nombre = Environment.MachineName;
            if (nombre.Length > 60) nombre = nombre.Substring(0, 60);
            return cn.QueryFirstOrDefault<int?>("SELECT ID FROM EQUIPOS WHERE NOMBRE = @nombre", new { nombre }, tx)
                ?? cn.ExecuteScalar<int>("INSERT INTO EQUIPOS (NOMBRE) VALUES (@nombre) RETURNING ID", new { nombre }, tx);
        }

        /// <summary>Falla si el usuario no tiene el permiso. Se revisa al guardar, por si se lo quitaron con Kexi abierto.</summary>
        internal static void Exigir(IDbConnection cn, IDbTransaction tx, int? usuarioId, string permiso, string mensaje)
        {
            if (!cn.Query<string>(UsuarioRepo.SelectPermisos, new { id = usuarioId ?? 0 }, tx).Contains(permiso)) throw new ValidacionException(mensaje);
        }

        internal static void ExigirAdmin(IDbConnection cn, IDbTransaction tx)
        {
            if (Sesion.Usuario != null && !EsAdmin(cn, tx, Sesion.Usuario.Id)) throw new ValidacionException("Esto solo lo puede hacer un administrador.");
        }

        internal static bool EsAdmin(IDbConnection cn, IDbTransaction tx, int usuarioId) =>
            cn.ExecuteScalar<int>("SELECT COUNT(*) FROM USUARIOS WHERE ID = @usuarioId AND ACTIVO AND ROL = 'ADMIN'", new { usuarioId }, tx) > 0;

        // ---------------------------------------------------------------- Reporte
        public static readonly (string codigo, string nombre)[] Grupos =
        {
            (null, "Todo"), ("PRODUCTOS", "Precios y productos"), ("STOCK", "Stock"), ("DESCUENTOS", "Descuentos"), ("CORTESIAS", "Cortesías"), ("DEVOLUCIONES", "Devoluciones"),
            ("CAJA", "Caja"), ("CREDITO", "Crédito de clientes"), ("USUARIOS", "Usuarios y accesos"), ("CONFIGURACION", "Configuración")
        };

        private class Hecho
        {
            public int Id { get; set; }
            public DateTime Fecha { get; set; }
            public string Quien { get; set; }
            public string Equipo { get; set; }
            public string Que { get; set; }
            public string Detalle { get; set; }
            public long Monto { get; set; }
            public long Otro { get; set; }
            public string Texto { get; set; }
        }

        private const int Maximo = 5000;

        /// <param name="grupo">Uno de <see cref="Grupos"/>; null = todo.</param>
        public static Reporte Reporte(DateTime desde, DateTime hasta, string grupo, int? usuarioId)
        {
            var r = ReporteRepo.Nuevo("Auditoría", desde, hasta);
            r.Columnas.AddRange(new[]
            {
                new ColumnaReporte("Fecha", TipoColumna.FechaHora, 16), new ColumnaReporte("Quién", TipoColumna.Texto, 20), new ColumnaReporte("Equipo", TipoColumna.Texto, 14),
                new ColumnaReporte("Qué hizo", TipoColumna.Texto, 28), new ColumnaReporte("Detalle", TipoColumna.Texto, 80)
            });
            var prm = new { desde = desde.Date, hasta = hasta.Date.AddDays(1), usuarioId, grupo };
            string Donde(string fecha, string usuario) => $"WHERE {fecha} >= @desde AND {fecha} < @hasta " + (usuarioId.HasValue ? $"AND {usuario} = @usuarioId " : "");
            var hechos = new List<Hecho>();
            using (var cn = Db.Abrir())
            {
                void Leer(string g, string sql, Action<Hecho> completar = null)
                {
                    if (grupo != null && grupo != g) return;
                    var filas = cn.Query<Hecho>($"SELECT FIRST {Maximo + 1} " + sql.Substring("SELECT ".Length), prm).ToList();
                    if (completar != null) filas.ForEach(completar);
                    hechos.AddRange(filas);
                }

                if (grupo == null || grupo == "PRODUCTOS" || grupo == "STOCK" || grupo == "USUARIOS" || grupo == "CREDITO" || grupo == "CONFIGURACION")
                {
                    var filtro = Donde("a.FECHA", "a.USUARIO_ID") + (grupo != null ? "AND x.GRUPO = @grupo " : "");
                    const string de = "FROM AUDITORIA a JOIN AUDITORIA_ACCIONES x ON x.CODIGO = a.ACCION ";
                    var cambios = cn.Query<(int id, string campo, string antes, string despues)>(
                        "SELECT c.AUDITORIA_ID, c.CAMPO, c.ANTES, c.DESPUES " + de + "JOIN AUDITORIA_CAMBIOS c ON c.AUDITORIA_ID = a.ID " + filtro, prm).ToLookup(c => c.id);
                    Leer(grupo ?? "", $"SELECT a.ID, a.FECHA, u.NOMBRE AS QUIEN, e.NOMBRE AS EQUIPO, x.NOMBRE AS QUE, a.DESCRIPCION AS DETALLE {de}" +
                        "JOIN EQUIPOS e ON e.ID = a.EQUIPO_ID LEFT JOIN USUARIOS u ON u.ID = a.USUARIO_ID " + filtro + "ORDER BY a.FECHA DESC",
                        h => h.Detalle = string.Join(" · ", new[] { h.Detalle }.Concat(cambios[h.Id].Select(c => $"{c.campo}: {c.antes ?? "(vacío)"} → {c.despues ?? "(vacío)"}")).Where(t => !string.IsNullOrEmpty(t))));
                }
                Leer("STOCK", "SELECT d.ID, d.FECHA, u.NOMBRE AS QUIEN, e.NOMBRE AS EQUIPO, t.NOMBRE AS QUE, d.OBSERVACION AS DETALLE, " +
                    "(SELECT COUNT(*) FROM INVENTARIO_DETALLE x WHERE x.DOCUMENTO_ID = d.ID) AS MONTO, " +
                    "(SELECT CAST(MIN(p.NOMBRE) AS VARCHAR(150)) FROM INVENTARIO_DETALLE x JOIN PRODUCTOS p ON p.ID = x.PRODUCTO_ID WHERE x.DOCUMENTO_ID = d.ID) AS TEXTO " +
                    "FROM INVENTARIO_DOCUMENTOS d JOIN TIPOS_INVENTARIO t ON t.CODIGO = d.TIPO JOIN USUARIOS u ON u.ID = d.USUARIO_ID LEFT JOIN EQUIPOS e ON e.ID = d.EQUIPO_ID " +
                    Donde("d.FECHA", "d.USUARIO_ID") + "AND d.TIPO <> 'CORTESIA' ORDER BY d.FECHA DESC",
                    h => h.Detalle = h.Texto + (h.Monto > 1 ? $" y {h.Monto - 1} producto(s) más" : "") + (h.Detalle == null ? "" : " · " + h.Detalle));
                Leer("STOCK", "SELECT d.ID, d.FECHA, u.NOMBRE AS QUIEN, e.NOMBRE AS EQUIPO, 'Trasladó mercadería' AS QUE, d.OBSERVACION AS DETALLE, " +
                    "(SELECT COUNT(*) FROM TRASLADO_DETALLE x WHERE x.TRASLADO_ID = d.ID) AS MONTO, o.NOMBRE || ' → ' || h.NOMBRE AS TEXTO " +
                    "FROM TRASLADOS d JOIN BODEGAS o ON o.ID = d.ORIGEN_ID JOIN BODEGAS h ON h.ID = d.DESTINO_ID JOIN USUARIOS u ON u.ID = d.USUARIO_ID JOIN EQUIPOS e ON e.ID = d.EQUIPO_ID " +
                    Donde("d.FECHA", "d.USUARIO_ID") + "ORDER BY d.FECHA DESC",
                    h => h.Detalle = $"{h.Texto}: {h.Monto} producto(s)" + (h.Detalle == null ? "" : " · " + h.Detalle));
                Leer("CORTESIAS", "SELECT d.ID, d.FECHA, u.NOMBRE AS QUIEN, e.NOMBRE AS EQUIPO, 'Regaló productos' AS QUE, m.NOMBRE || IIF(k.ID IS NULL, '', ' · Para ' || k.NOMBRE) AS DETALLE, a.NOMBRE AS TEXTO, c.FOLIO AS OTRO, " +
                    "(SELECT SUM(x.VALOR_VENTA) FROM INVENTARIO_DETALLE x WHERE x.DOCUMENTO_ID = d.ID) AS MONTO FROM CORTESIAS c JOIN INVENTARIO_DOCUMENTOS d ON d.ID = c.DOCUMENTO_ID JOIN MOTIVOS_CORTESIA m ON m.ID = c.MOTIVO_ID " +
                    "JOIN USUARIOS u ON u.ID = d.USUARIO_ID JOIN USUARIOS a ON a.ID = c.AUTORIZA_ID LEFT JOIN EQUIPOS e ON e.ID = d.EQUIPO_ID LEFT JOIN CLIENTES k ON k.ID = c.CLIENTE_ID " + Donde("d.FECHA", "d.USUARIO_ID") + "ORDER BY d.FECHA DESC",
                    h => h.Detalle = $"Cortesía N° {h.Otro:000000} por {Clp.Formatear(h.Monto)}: {h.Detalle} · Autorizó {h.Texto}");
                Leer("DESCUENTOS", "SELECT * FROM (SELECT v.ID, v.FECHA, u.NOMBRE AS QUIEN, e.NOMBRE AS EQUIPO, 'Hizo un descuento' AS QUE, a.NOMBRE AS DETALLE, v.FOLIO AS OTRO, " +
                    "v.DESCUENTO + (SELECT SUM(d.DESCUENTO) FROM VENTA_DETALLE d WHERE d.VENTA_ID = v.ID) AS MONTO " +
                    "FROM VENTAS v JOIN SESIONES_CAJA s ON s.ID = v.SESION_CAJA_ID JOIN USUARIOS u ON u.ID = s.USUARIO_ID JOIN EQUIPOS e ON e.ID = s.EQUIPO_ID " +
                    "LEFT JOIN USUARIOS a ON a.ID = v.DESCUENTO_AUTORIZA_ID " + Donde("v.FECHA", "s.USUARIO_ID") + ") q WHERE q.MONTO > 0 ORDER BY q.FECHA DESC",
                    h => h.Detalle = $"Venta N° {h.Otro:000000}: {Clp.Formatear(h.Monto)}" + (h.Detalle == null ? "" : " · Autorizó " + h.Detalle));
                Leer("DEVOLUCIONES", "SELECT n.ID, n.FECHA, u.NOMBRE AS QUIEN, e.NOMBRE AS EQUIPO, 'Autorizó una devolución' AS QUE, n.MOTIVO AS DETALLE, n.MONTO_DEVUELTO AS MONTO, v.FOLIO AS OTRO " +
                    "FROM NOTAS_CREDITO n JOIN VENTAS v ON v.ID = n.VENTA_ID JOIN USUARIOS u ON u.ID = n.USUARIO_ID LEFT JOIN SESIONES_CAJA s ON s.ID = n.SESION_CAJA_ID " +
                    "LEFT JOIN EQUIPOS e ON e.ID = COALESCE(n.EQUIPO_ID, s.EQUIPO_ID) " + Donde("n.FECHA", "n.USUARIO_ID") + "ORDER BY n.FECHA DESC",
                    h => h.Detalle = $"Venta N° {h.Otro:000000}: {Clp.Formatear(h.Monto)} · {h.Detalle}");
                Leer("CREDITO", "SELECT v.ID, v.FECHA, u.NOMBRE AS QUIEN, e.NOMBRE AS EQUIPO, 'Vendió a crédito con autorización' AS QUE, a.NOMBRE AS TEXTO, c.NOMBRE AS DETALLE, v.FOLIO AS OTRO, " +
                    "(SELECT SUM(p.MONTO) FROM VENTA_PAGOS p WHERE p.VENTA_ID = v.ID AND p.MEDIO_PAGO = 'A_CREDITO') AS MONTO " +
                    "FROM VENTAS v JOIN SESIONES_CAJA s ON s.ID = v.SESION_CAJA_ID JOIN USUARIOS u ON u.ID = s.USUARIO_ID JOIN EQUIPOS e ON e.ID = s.EQUIPO_ID JOIN CLIENTES c ON c.ID = v.CLIENTE_ID " +
                    "JOIN USUARIOS a ON a.ID = v.CREDITO_AUTORIZA_ID " + Donde("v.FECHA", "s.USUARIO_ID") + "ORDER BY v.FECHA DESC",
                    h => h.Detalle = $"Venta N° {h.Otro:000000} a {h.Detalle}: {Clp.Formatear(h.Monto)} · Autorizó {h.Texto}");
                Leer("CREDITO", "SELECT a.ID, a.FECHA, u.NOMBRE AS QUIEN, e.NOMBRE AS EQUIPO, 'Recibió un abono' AS QUE, c.NOMBRE AS DETALLE, a.FOLIO AS OTRO, a.MONTO, IIF(a.ANULADO_EN IS NULL, '', ' · Anulado') AS TEXTO " +
                    "FROM ABONOS a JOIN CLIENTES c ON c.ID = a.CLIENTE_ID JOIN USUARIOS u ON u.ID = a.USUARIO_ID JOIN EQUIPOS e ON e.ID = a.EQUIPO_ID " +
                    Donde("a.FECHA", "a.USUARIO_ID") + "ORDER BY a.FECHA DESC", h => h.Detalle = $"{h.Detalle}: abono N° {h.Otro:000000} por {Clp.Formatear(h.Monto)}{h.Texto}");
                const string deCaja = "FROM SESIONES_CAJA s JOIN EQUIPOS e ON e.ID = s.EQUIPO_ID JOIN USUARIOS u ON u.ID = ";
                Leer("CAJA", "SELECT s.ID, s.ABIERTA_EN AS FECHA, u.NOMBRE AS QUIEN, e.NOMBRE AS EQUIPO, 'Abrió la caja' AS QUE, s.MONTO_INICIAL AS MONTO " +
                    deCaja + "s.USUARIO_ID " + Donde("s.ABIERTA_EN", "s.USUARIO_ID") + "ORDER BY s.ABIERTA_EN DESC", h => h.Detalle = "Con " + Clp.Formatear(h.Monto));
                Leer("CAJA", "SELECT s.ID, s.CERRADA_EN AS FECHA, u.NOMBRE AS QUIEN, e.NOMBRE AS EQUIPO, 'Cerró la caja' AS QUE, s.OBSERVACION AS DETALLE, s.EFECTIVO_DECLARADO AS MONTO " +
                    deCaja + "COALESCE(s.CERRADA_POR_ID, s.USUARIO_ID) " + Donde("s.CERRADA_EN", "COALESCE(s.CERRADA_POR_ID, s.USUARIO_ID)") + "ORDER BY s.CERRADA_EN DESC",
                    h =>
                    {
                        long dif = h.Monto - CajaRepo.Resumen(cn, null, h.Id).EfectivoEsperado;
                        h.Detalle = $"Contó {Clp.Formatear(h.Monto)}: " + (dif == 0 ? "cuadró" : dif > 0 ? "sobraron " + Clp.Formatear(dif) : "faltaron " + Clp.Formatear(-dif)) + (h.Detalle == null ? "" : " · " + h.Detalle);
                    });
                Leer("CAJA", "SELECT m.ID, m.FECHA, u.NOMBRE AS QUIEN, e.NOMBRE AS EQUIPO, IIF(m.TIPO = 'INGRESO', 'Ingresó efectivo', 'Retiró efectivo') AS QUE, " + CajaRepo.TextoMotivo + " AS DETALLE, m.MONTO " +
                    "FROM CAJA_MOVIMIENTOS m JOIN SESIONES_CAJA s ON s.ID = m.SESION_CAJA_ID JOIN EQUIPOS e ON e.ID = s.EQUIPO_ID JOIN USUARIOS u ON u.ID = m.USUARIO_ID LEFT JOIN MOTIVOS_CAJA k ON k.ID = m.MOTIVO_ID " +
                    Donde("m.FECHA", "m.USUARIO_ID") + "ORDER BY m.FECHA DESC", h => h.Detalle = Clp.Formatear(h.Monto) + " · " + h.Detalle);
            }
            foreach (var h in hechos.OrderByDescending(h => h.Fecha).ThenByDescending(h => h.Id).Take(Maximo))
                r.Filas.Add(new object[] { h.Fecha, h.Quien, h.Equipo, h.Que.Trim(), h.Detalle });
            r.Notas.Add("Los cambios de precio, de usuarios y los accesos se anotan desde la versión 0.15.0; lo demás se ve desde siempre.");
            if (hechos.Count > Maximo) r.Notas.Add($"Se muestran los {Maximo:N0} más nuevos. Para ver el resto, elija menos días.");
            return r;
        }
    }
}
