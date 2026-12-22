using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    public static class CajaRepo
    {
        public const long MontoMaximo = 999_999_999;

        /// <summary>Caja abierta en este equipo, o null.</summary>
        public static SesionCaja Abierta(string equipo)
        {
            using (var cn = Db.Abrir())
                return cn.QueryFirstOrDefault<SesionCaja>(
                    "SELECT s.ID, s.USUARIO_ID, u.NOMBRE AS USUARIO_NOMBRE, e.NOMBRE AS EQUIPO_NOMBRE, s.ABIERTA_EN, s.MONTO_INICIAL " +
                    "FROM SESIONES_CAJA s JOIN EQUIPOS e ON e.ID = s.EQUIPO_ID JOIN USUARIOS u ON u.ID = s.USUARIO_ID " +
                    "WHERE e.NOMBRE = @e AND s.CERRADA_EN IS NULL", new { e = Recortar(equipo) });
        }

        public static SesionCaja Abrir(string equipo, int usuarioId, long montoInicial)
        {
            ValidarMonto(montoInicial, permiteCero: true);
            equipo = Recortar(equipo);
            Db.EnTransaccion((cn, tx) =>
            {
                var equipoId = cn.QueryFirstOrDefault<int?>("SELECT ID FROM EQUIPOS WHERE NOMBRE = @equipo", new { equipo }, tx)
                    ?? cn.ExecuteScalar<int>("INSERT INTO EQUIPOS (NOMBRE) VALUES (@equipo) RETURNING ID", new { equipo }, tx);
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM SESIONES_CAJA WHERE EQUIPO_ID = @equipoId AND CERRADA_EN IS NULL", new { equipoId }, tx) > 0)
                    throw new ValidacionException("La caja de este equipo ya está abierta.");
                cn.Execute("INSERT INTO SESIONES_CAJA (EQUIPO_ID, USUARIO_ID, MONTO_INICIAL) VALUES (@equipoId, @usuarioId, @montoInicial)",
                    new { equipoId, usuarioId, montoInicial }, tx);
            });
            return Abierta(equipo);
        }

        public static ResumenCaja Resumen(int sesionId)
        {
            using (var cn = Db.Abrir()) return Resumen(cn, null, sesionId);
        }

        internal static ResumenCaja Resumen(IDbConnection cn, IDbTransaction tx, int sesionId)
        {
            var r = cn.QueryFirst<ResumenCaja>(
                "SELECT s.MONTO_INICIAL, " +
                "(SELECT COUNT(*) FROM VENTAS v WHERE v.SESION_CAJA_ID = s.ID) AS CANTIDAD_VENTAS, " +
                "COALESCE((SELECT SUM(m.MONTO) FROM CAJA_MOVIMIENTOS m WHERE m.SESION_CAJA_ID = s.ID AND m.TIPO = 'INGRESO'), 0) AS INGRESOS, " +
                "COALESCE((SELECT SUM(m.MONTO) FROM CAJA_MOVIMIENTOS m WHERE m.SESION_CAJA_ID = s.ID AND m.TIPO = 'RETIRO'), 0) AS RETIROS, " +
                "COALESCE((SELECT SUM(n.MONTO_DEVUELTO) FROM NOTAS_CREDITO n WHERE n.SESION_CAJA_ID = s.ID AND n.MEDIO_PAGO = 'EFECTIVO'), 0) AS DEVUELTO_EFECTIVO, " +
                "COALESCE((SELECT SUM(n.MONTO_DEVUELTO) FROM NOTAS_CREDITO n WHERE n.SESION_CAJA_ID = s.ID AND n.MEDIO_PAGO NOT IN ('EFECTIVO', 'A_CREDITO')), 0) AS DEVUELTO_OTROS, " +
                "COALESCE((SELECT SUM(a.PAGADO) FROM ABONOS a WHERE a.SESION_CAJA_ID = s.ID AND a.ANULADO_EN IS NULL AND a.MEDIO_PAGO = 'EFECTIVO'), 0) AS ABONOS_EFECTIVO, " +
                "COALESCE((SELECT SUM(a.PAGADO) FROM ABONOS a WHERE a.SESION_CAJA_ID = s.ID AND a.ANULADO_EN IS NULL AND a.MEDIO_PAGO <> 'EFECTIVO'), 0) AS ABONOS_OTROS " +
                "FROM SESIONES_CAJA s WHERE s.ID = @sesionId", new { sesionId }, tx);
            foreach (var p in cn.Query<PagoVenta>(
                "SELECT p.MEDIO_PAGO, SUM(p.MONTO) AS MONTO FROM VENTA_PAGOS p JOIN VENTAS v ON v.ID = p.VENTA_ID " +
                "WHERE v.SESION_CAJA_ID = @sesionId GROUP BY p.MEDIO_PAGO", new { sesionId }, tx))
            {
                switch (p.MedioPago)
                {
                    case MediosPago.Efectivo: r.Efectivo = p.Monto; break;
                    case MediosPago.Debito: r.Debito = p.Monto; break;
                    case MediosPago.Credito: r.Credito = p.Monto; break;
                    case MediosPago.Transferencia: r.Transferencia = p.Monto; break;
                    case MediosPago.ACredito: r.ACredito = p.Monto; break;
                }
            }
            return r;
        }

        /// <summary>Ingreso o retiro de efectivo que no es una venta (ej: sencillo, pago a un proveedor, depósito).</summary>
        /// <param name="motivo">El detalle; obligatorio si no hay <paramref name="motivoId"/> o si es "otro".</param>
        public static int Movimiento(int sesionId, bool esIngreso, long monto, string motivo, int usuarioId, int? motivoId = null)
        {
            ValidarMonto(monto, permiteCero: false);
            motivo = (motivo ?? "").Trim();
            int id = 0;
            if (motivo.Length == 0 && motivoId == null) throw new ValidacionException("Escriba el motivo.");
            if (motivo.Length > 200) throw new ValidacionException("El motivo no puede superar 200 caracteres.");
            Db.EnTransaccion((cn, tx) =>
            {
                AuditoriaRepo.Exigir(cn, tx, usuarioId, Permisos.MovimientoCaja, "Su usuario no tiene permiso para ingresar ni retirar efectivo.");
                if (motivoId.HasValue)
                {
                    var m = cn.QueryFirstOrDefault<MotivoCaja>("SELECT ID, NOMBRE, PIDE_DETALLE FROM MOTIVOS_CAJA WHERE ID = @motivoId AND TIPO = @tipo", new { motivoId, tipo = Tipo(esIngreso) }, tx) ?? throw new ValidacionException("Elija el motivo.");
                    if (m.PideDetalle && motivo.Length == 0) throw new ValidacionException("Escriba en el detalle de qué se trata.");
                }
                BloquearAbierta(cn, tx, sesionId);
                if (!esIngreso)
                {
                    var hay = Resumen(cn, tx, sesionId).EfectivoEsperado;
                    if (monto > hay) throw new ValidacionException($"En la caja solo hay {Clp.Formatear(hay)} en efectivo.");
                }
                id = cn.ExecuteScalar<int>("INSERT INTO CAJA_MOVIMIENTOS (SESION_CAJA_ID, TIPO, MONTO, MOTIVO, USUARIO_ID, MOTIVO_ID) VALUES (@sesionId, @tipo, @monto, @motivo, @usuarioId, @motivoId) RETURNING ID",
                    new { sesionId, tipo = Tipo(esIngreso), monto, motivo = motivo.Length == 0 ? null : motivo, usuarioId, motivoId }, tx);
            });
            return id;
        }

        private static string Tipo(bool esIngreso) => esIngreso ? "INGRESO" : "RETIRO";

        public static List<MotivoCaja> Motivos(bool esIngreso)
        {
            using (var cn = Db.Abrir())
                return cn.Query<MotivoCaja>("SELECT ID, NOMBRE, PIDE_DETALLE FROM MOTIVOS_CAJA WHERE TIPO = @tipo ORDER BY ORDEN", new { tipo = Tipo(esIngreso) }).ToList();
        }

        internal const string TextoMotivo = "COALESCE(k.NOMBRE || COALESCE(': ' || m.MOTIVO, ''), m.MOTIVO)";
        private const string SelectMovimiento = "SELECT m.ID, m.FECHA, (m.TIPO = 'INGRESO') AS ES_INGRESO, m.MONTO, " + TextoMotivo + " AS MOTIVO, u.NOMBRE AS USUARIO_NOMBRE, e.NOMBRE AS EQUIPO_NOMBRE FROM CAJA_MOVIMIENTOS m " +
            "JOIN SESIONES_CAJA s ON s.ID = m.SESION_CAJA_ID JOIN EQUIPOS e ON e.ID = s.EQUIPO_ID JOIN USUARIOS u ON u.ID = m.USUARIO_ID LEFT JOIN MOTIVOS_CAJA k ON k.ID = m.MOTIVO_ID ";

        public static MovimientoCaja ObtenerMovimiento(int id)
        {
            using (var cn = Db.Abrir()) return cn.QueryFirst<MovimientoCaja>(SelectMovimiento + "WHERE m.ID = @id", new { id });
        }

        // ---------------------------------------------------------------- Historial
        public const int MaximoHistorial = 300;
        private const string SelectCierre = "s.ID, e.NOMBRE AS EQUIPO_NOMBRE, u.NOMBRE AS USUARIO_NOMBRE, s.ABIERTA_EN, s.CERRADA_EN, c.NOMBRE AS CERRADA_POR, s.EFECTIVO_DECLARADO AS CONTADO, s.OBSERVACION " +
            "FROM SESIONES_CAJA s JOIN EQUIPOS e ON e.ID = s.EQUIPO_ID JOIN USUARIOS u ON u.ID = s.USUARIO_ID LEFT JOIN USUARIOS c ON c.ID = s.CERRADA_POR_ID ";

        /// <param name="usuarioId">Solo las que abrió esa persona; null = todas.</param>
        public static List<CierreCaja> Historial(DateTime desde, int? usuarioId)
        {
            using (var cn = Db.Abrir())
            {
                var r = cn.Query<CierreCaja>($"SELECT FIRST {MaximoHistorial} " + SelectCierre + "WHERE s.ABIERTA_EN >= @desde " + (usuarioId.HasValue ? "AND s.USUARIO_ID = @usuarioId " : "") + "ORDER BY s.ABIERTA_EN DESC, s.ID DESC",
                    new { desde = desde.Date, usuarioId }).ToList();
                foreach (var c in r) c.Resumen = Resumen(cn, null, c.Id);
                return r;
            }
        }

        public static CierreCaja Obtener(int id)
        {
            using (var cn = Db.Abrir())
            {
                var c = cn.QueryFirst<CierreCaja>("SELECT " + SelectCierre + "WHERE s.ID = @id", new { id });
                c.Resumen = Resumen(cn, null, id);
                c.Movimientos = cn.Query<MovimientoCaja>(SelectMovimiento + "WHERE m.SESION_CAJA_ID = @id ORDER BY m.ID", new { id }).ToList();
                c.Conteo = cn.Query<(int, int)>("SELECT DENOMINACION, CANTIDAD FROM CAJA_CONTEO WHERE SESION_CAJA_ID = @id ORDER BY DENOMINACION DESC", new { id }).ToList();
                return c;
            }
        }

        /// <param name="conteo">Cuántos billetes o monedas de cada valor, si se contó así; debe sumar lo contado.</param>
        public static void Cerrar(int sesionId, long efectivoContado, string observacion, Usuario quien, List<(int valor, int cantidad)> conteo = null)
        {
            ValidarMonto(efectivoContado, permiteCero: true);
            observacion = string.IsNullOrWhiteSpace(observacion) ? null : observacion.Trim();
            if (observacion?.Length > 300) throw new ValidacionException("La observación no puede superar 300 caracteres.");
            conteo = conteo?.Where(c => c.cantidad != 0).ToList() ?? new List<(int valor, int cantidad)>();
            if (conteo.Count > 0 && (conteo.Any(c => c.cantidad < 0 || !CierreCaja.Denominaciones.Contains(c.valor)) || conteo.Sum(c => (long)c.valor * c.cantidad) != efectivoContado))
                throw new ValidacionException("Los billetes y monedas no suman el efectivo contado.");
            Db.EnTransaccion((cn, tx) =>
            {
                if (BloquearAbierta(cn, tx, sesionId) != quien.Id && !quien.EsAdmin)
                    throw new ValidacionException("Solo quien abrió la caja o un administrador puede cerrarla.");
                cn.Execute("UPDATE SESIONES_CAJA SET CERRADA_EN = CURRENT_TIMESTAMP, EFECTIVO_DECLARADO = @efectivoContado, " +
                           "OBSERVACION = @observacion, CERRADA_POR_ID = @u WHERE ID = @sesionId",
                    new { efectivoContado, observacion, u = quien.Id, sesionId }, tx);
                foreach (var c in conteo) cn.Execute("INSERT INTO CAJA_CONTEO (SESION_CAJA_ID, DENOMINACION, CANTIDAD) VALUES (@sesionId, @valor, @cantidad)", new { sesionId, c.valor, c.cantidad }, tx);
            });
        }

        /// <summary>Bloquea la caja mientras dura la transacción y devuelve el usuario que la abrió. Falla si ya se cerró.</summary>
        internal static int BloquearAbierta(IDbConnection cn, IDbTransaction tx, int sesionId)
        {
            var s = cn.QueryFirstOrDefault<SesionCaja>(
                "SELECT ID, USUARIO_ID FROM SESIONES_CAJA WHERE ID = @sesionId AND CERRADA_EN IS NULL FOR UPDATE WITH LOCK", new { sesionId }, tx);
            if (s == null) throw new ValidacionException("La caja está cerrada. Ábrala para continuar.");
            return s.UsuarioId;
        }

        private static void ValidarMonto(long monto, bool permiteCero)
        {
            if (monto < 0 || (monto == 0 && !permiteCero)) throw new ValidacionException("Ingrese un monto mayor que $0.");
            if (monto > MontoMaximo) throw new ValidacionException("El monto es demasiado grande.");
        }

        private static string Recortar(string equipo)
        {
            equipo = (equipo ?? "").Trim();
            return equipo.Length > 60 ? equipo.Substring(0, 60) : equipo;
        }
    }
}
