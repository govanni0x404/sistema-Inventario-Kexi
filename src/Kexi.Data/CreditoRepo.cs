using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>Cuentas de los clientes que compran a crédito. La deuda siempre se calcula (V_CUENTA_CLIENTES).</summary>
    public static class CreditoRepo
    {
        private const string Columnas = "c.ID AS CLIENTE_ID, c.RUT, c.NOMBRE, c.TELEFONO, c.CREDITO_LIMITE AS LIMITE, c.CREDITO_DIAS AS DIAS, " + Sumas;
        private const string Sumas =
            "COALESCE(SUM(x.MONTO), 0) AS DEUDA, COALESCE(SUM(IIF(x.MONTO > 0 AND x.VENCE < CURRENT_DATE, x.MONTO, 0)), 0) AS CARGOS_VENCIDOS, " +
            "COALESCE(SUM(IIF(x.MONTO < 0, -x.MONTO, 0)), 0) AS PAGADO, MAX(IIF(x.ORIGEN = 2, x.FECHA, NULL)) AS ULTIMO_ABONO ";
        private const string Agrupar = "GROUP BY c.ID, c.RUT, c.NOMBRE, c.TELEFONO, c.CREDITO_LIMITE, c.CREDITO_DIAS ";

        public static EstadoCredito Estado(int clienteId)
        {
            using (var cn = Db.Abrir()) return Estado(cn, null, clienteId);
        }

        private static EstadoCredito Estado(IDbConnection cn, IDbTransaction tx, int clienteId) =>
            cn.QueryFirstOrDefault<EstadoCredito>("SELECT " + Columnas + "FROM CLIENTES c LEFT JOIN V_CUENTA_CLIENTES x ON x.CLIENTE_ID = c.ID WHERE c.ID = @clienteId " + Agrupar, new { clienteId }, tx);

        /// <summary>Deja la cuenta quieta hasta el fin de la transacción: dos cajas no pueden pasarse del límite a la vez.</summary>
        internal static EstadoCredito Bloquear(IDbConnection cn, IDbTransaction tx, int clienteId)
        {
            cn.ExecuteScalar<int?>("SELECT ID FROM CLIENTES WHERE ID = @clienteId WITH LOCK", new { clienteId }, tx);
            return Estado(cn, tx, clienteId) ?? throw new ValidacionException("El cliente no existe.");
        }

        /// <summary>Clientes que deben (o todos los que tienen crédito), primero los que deben más.</summary>
        public static List<EstadoCredito> Listar(string filtro = null, bool todos = false)
        {
            filtro = (filtro ?? "").Trim();
            if (filtro.Length > 100) filtro = filtro.Substring(0, 100);
            var rut = Rut.Limpiar(filtro);
            var donde = filtro.Length == 0 ? "" : "AND (c.NOMBRE COLLATE UNICODE_CI_AI CONTAINING @filtro" + (rut.Length > 0 && rut.Length <= 9 ? " OR REPLACE(REPLACE(c.RUT, '.', ''), '-', '') STARTING WITH @rut" : "") + ") ";
            const string cliente = "SELECT c.ID AS CLIENTE_ID, c.RUT, c.NOMBRE, c.TELEFONO, c.CREDITO_LIMITE AS LIMITE, c.CREDITO_DIAS AS DIAS";
            using (var cn = Db.Abrir())
            {
                // El "+ 0" obliga a sumar la cuenta una sola vez para todos; sin él, Firebird la recorre de nuevo por cada cliente
                var r = cn.Query<EstadoCredito>(cliente + ", t.DEUDA, t.CARGOS_VENCIDOS, t.PAGADO, t.ULTIMO_ABONO FROM (SELECT x.CLIENTE_ID, " + Sumas + "FROM V_CUENTA_CLIENTES x GROUP BY x.CLIENTE_ID) t " +
                    "JOIN CLIENTES c ON c.ID = t.CLIENTE_ID + 0 WHERE " + (todos ? "1 = 1 " : "t.DEUDA > 0 ") + donde, new { filtro, rut }).ToList();
                if (todos)
                {
                    var conCuenta = new HashSet<int>(r.Select(e => e.ClienteId));
                    r.AddRange(cn.Query<EstadoCredito>(cliente + " FROM CLIENTES c WHERE c.CREDITO_LIMITE IS NOT NULL " + donde, new { filtro, rut }).Where(e => !conCuenta.Contains(e.ClienteId)));
                }
                return r.OrderByDescending(e => e.Deuda).ThenBy(e => e.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
        }

        /// <summary>Todos los movimientos de la cuenta, del más antiguo al más nuevo, con el saldo después de cada uno.</summary>
        public static List<MovimientoCuenta> Movimientos(int clienteId)
        {
            using (var cn = Db.Abrir()) return Movimientos(cn, clienteId);
        }

        private static List<MovimientoCuenta> Movimientos(IDbConnection cn, int clienteId)
        {
            var r = cn.Query<MovimientoCuenta>("SELECT FECHA, ORIGEN, DOCUMENTO_ID, FOLIO, MONTO, VENCE FROM V_CUENTA_CLIENTES WHERE CLIENTE_ID = @clienteId ORDER BY FECHA, ORIGEN, DOCUMENTO_ID", new { clienteId }).ToList();
            long saldo = 0;
            foreach (var m in r) m.Saldo = saldo += m.Monto;
            return r;
        }

        /// <summary>Revisa que se le pueda vender a crédito y deja en la venta cuándo vence. Se llama con la caja ya bloqueada.</summary>
        internal static void ExigirCupo(IDbConnection cn, IDbTransaction tx, Venta v, int usuarioId)
        {
            long monto = v.Pagos.Where(p => p.MedioPago == MediosPago.ACredito).Sum(p => p.Monto);
            v.CreditoVence = null;
            if (monto == 0) { v.CreditoAutorizaId = null; return; }
            if (!v.ClienteId.HasValue) throw new ValidacionException("Para vender a crédito, elija el cliente (F6).");
            var e = Bloquear(cn, tx, v.ClienteId.Value);
            var problema = Problema(e, monto);
            if (problema == null) v.CreditoAutorizaId = null;
            else
            {
                v.CreditoAutorizaId = v.CreditoAutorizaId ?? usuarioId;
                AuditoriaRepo.Exigir(cn, tx, v.CreditoAutorizaId, Permisos.Credito, problema + " Lo debe autorizar un administrador.");
            }
            v.CreditoVence = DateTime.Today.AddDays(e.Dias);
        }

        /// <summary>Por qué esa venta a crédito necesita autorización; null = se puede vender.</summary>
        public static string Problema(EstadoCredito e, long monto) =>
            e.Limite == null ? $"{e.Nombre} no tiene crédito."
            : e.Vencido > 0 ? $"{e.Nombre} está atrasado: {Clp.Formatear(e.Vencido)} ya vencieron."
            : e.Deuda + monto > e.Limite ? $"Se pasa del límite: {e.Nombre} debe {Clp.Formatear(e.Deuda)} y su límite es {Clp.Formatear(e.Limite.Value)}." : null;

        // ---------------------------------------------------------------- Abonos
        public static void Abonar(Abono a, Usuario quien)
        {
            if (a.Monto <= 0) throw new ValidacionException("Ingrese un monto mayor que $0.");
            a.Nota = string.IsNullOrWhiteSpace(a.Nota) ? null : a.Nota.Trim();
            if (a.Nota?.Length > 200) throw new ValidacionException("La nota no puede superar 200 caracteres.");
            bool efectivo = a.MedioPago == MediosPago.Efectivo;
            if (efectivo && a.SesionCajaId == null) throw new ValidacionException("Para recibir efectivo, primero abra la caja (F11).");
            a.Pagado = efectivo ? Clp.RedondearEfectivo(a.Monto) : a.Monto;
            if (a.Pagado <= 0) throw new ValidacionException("El monto es demasiado chico para pagarlo en efectivo.");
            Db.EnTransaccion((cn, tx) =>
            {
                if (a.MedioPago == MediosPago.ACredito || cn.ExecuteScalar<int>("SELECT COUNT(*) FROM MEDIOS_PAGO WHERE CODIGO = @m", new { m = a.MedioPago ?? "" }, tx) == 0)
                    throw new ValidacionException("Elija cómo paga.");
                MedioPagoRepo.ExigirActivas(cn, tx, new[] { a.MedioPago });
                if (a.SesionCajaId.HasValue && CajaRepo.BloquearAbierta(cn, tx, a.SesionCajaId.Value) != quien.Id && !quien.EsAdmin)
                    throw new ValidacionException("La caja la abrió otro usuario. Debe cerrarse antes de recibir dinero con el suyo.");
                var e = Bloquear(cn, tx, a.ClienteId);
                if (a.Monto > e.Deuda) throw new ValidacionException(e.Deuda <= 0 ? $"{e.Nombre} no debe nada." : $"{e.Nombre} debe {Clp.Formatear(e.Deuda)}: el abono no puede ser mayor.");
                cn.Execute("UPDATE FOLIOS SET ULTIMO = ULTIMO + 1 WHERE TIPO = 'ABONO'", transaction: tx);
                a.Folio = cn.ExecuteScalar<int>("SELECT ULTIMO FROM FOLIOS WHERE TIPO = 'ABONO'", transaction: tx);
                a.Id = cn.ExecuteScalar<int>("INSERT INTO ABONOS (FOLIO, CLIENTE_ID, USUARIO_ID, EQUIPO_ID, SESION_CAJA_ID, MEDIO_PAGO, MONTO, PAGADO, NOTA) " +
                    "VALUES (@Folio, @ClienteId, @usuario, @equipo, @SesionCajaId, @MedioPago, @Monto, @Pagado, @Nota) RETURNING ID",
                    new { a.Folio, a.ClienteId, usuario = quien.Id, equipo = AuditoriaRepo.EquipoId(cn, tx), a.SesionCajaId, a.MedioPago, a.Monto, a.Pagado, a.Nota }, tx);
            });
        }

        /// <summary>Para corregir un abono mal hecho: la deuda vuelve a subir. Queda en la auditoría.</summary>
        public static void AnularAbono(int id, int usuarioId)
        {
            Db.EnTransaccion((cn, tx) =>
            {
                AuditoriaRepo.Exigir(cn, tx, usuarioId, Permisos.Credito, "Su usuario no tiene permiso para anular abonos.");
                var a = cn.QueryFirstOrDefault<Abono>("SELECT ID, FOLIO, CLIENTE_ID, SESION_CAJA_ID, MEDIO_PAGO, MONTO, PAGADO, ANULADO_EN FROM ABONOS WHERE ID = @id", new { id }, tx) ?? throw new ValidacionException("El abono no existe.");
                if (a.SesionCajaId.HasValue)
                {
                    if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM SESIONES_CAJA WHERE ID = @SesionCajaId AND CERRADA_EN IS NOT NULL", new { a.SesionCajaId }, tx) > 0)
                        throw new ValidacionException("La caja que recibió ese abono ya se cerró: no se puede anular.");
                    CajaRepo.BloquearAbierta(cn, tx, a.SesionCajaId.Value);
                    if (a.MedioPago == MediosPago.Efectivo && CajaRepo.Resumen(cn, tx, a.SesionCajaId.Value).EfectivoEsperado < a.Pagado)
                        throw new ValidacionException("En la caja no queda efectivo suficiente para devolver ese abono.");
                }
                Bloquear(cn, tx, a.ClienteId);
                if (cn.Execute("UPDATE ABONOS SET ANULADO_EN = CURRENT_TIMESTAMP, ANULADO_POR_ID = @usuarioId WHERE ID = @id AND ANULADO_EN IS NULL", new { id, usuarioId }, tx) == 0)
                    throw new ValidacionException("Ese abono ya estaba anulado.");
                var nombre = cn.ExecuteScalar<string>("SELECT NOMBRE FROM CLIENTES WHERE ID = @ClienteId", new { a.ClienteId }, tx);
                AuditoriaRepo.Registrar(cn, tx, "ABONO_ANULADO", a.ClienteId, $"{nombre}: abono N° {a.Folio:000000} por {Clp.Formatear(a.Monto)}", null, usuarioId);
            });
        }

        public static Abono Obtener(int id)
        {
            using (var cn = Db.Abrir())
            {
                var a = cn.QueryFirstOrDefault<Abono>("SELECT a.ID, a.FOLIO, a.FECHA, a.CLIENTE_ID, c.NOMBRE AS CLIENTE_NOMBRE, c.RUT AS CLIENTE_RUT, u.NOMBRE AS USUARIO_NOMBRE, e.NOMBRE AS EQUIPO_NOMBRE, " +
                    "a.SESION_CAJA_ID, a.MEDIO_PAGO, m.NOMBRE AS MEDIO_NOMBRE, a.MONTO, a.PAGADO, a.NOTA, a.ANULADO_EN FROM ABONOS a JOIN CLIENTES c ON c.ID = a.CLIENTE_ID JOIN USUARIOS u ON u.ID = a.USUARIO_ID " +
                    "JOIN EQUIPOS e ON e.ID = a.EQUIPO_ID JOIN MEDIOS_PAGO m ON m.CODIGO = a.MEDIO_PAGO WHERE a.ID = @id", new { id });
                if (a != null) a.SaldoDespues = Movimientos(cn, a.ClienteId).FirstOrDefault(m => m.Origen == 2 && m.DocumentoId == id)?.Saldo ?? 0;
                return a;
            }
        }
    }
}
