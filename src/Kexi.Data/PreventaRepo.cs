using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>Preventas, ventas en espera y cotizaciones. No reservan stock: baja recién al cobrar.</summary>
    public static class PreventaRepo
    {
        private const string Select =
            "SELECT p.ID, p.NUMERO, p.TIPO, p.FECHA, p.VERSION, u.NOMBRE AS VENDEDOR_NOMBRE, e.NOMBRE AS EQUIPO_NOMBRE, p.CLIENTE_ID, c.NOMBRE AS CLIENTE_NOMBRE, c.RUT AS CLIENTE_RUT, " +
            "p.LISTA_ID, p.DESCUENTO, p.DESCUENTO_AUTORIZA_ID, p.VALIDA_HASTA, p.NOTA, p.ANULADA_EN, v.FOLIO AS VENTA_FOLIO, " +
            "COALESCE((SELECT SUM(d.TOTAL_LINEA) FROM PREVENTA_DETALLE d WHERE d.PREVENTA_ID = p.ID), 0) - p.DESCUENTO AS TOTAL " +
            "FROM PREVENTAS p JOIN USUARIOS u ON u.ID = p.USUARIO_ID JOIN EQUIPOS e ON e.ID = p.EQUIPO_ID LEFT JOIN CLIENTES c ON c.ID = p.CLIENTE_ID LEFT JOIN VENTAS v ON v.PREVENTA_ID = p.ID ";

        /// <summary>Guarda una nueva, o los cambios de una pendiente (si trae Id). Deja en <paramref name="p"/> el Id, número y versión.</summary>
        public static void Guardar(Preventa p, int usuarioId)
        {
            VentaRepo.ValidarLineas(p.Lineas, p.Descuento);
            p.Nota = string.IsNullOrWhiteSpace(p.Nota) ? null : p.Nota.Trim();
            if (p.Nota?.Length > 200) throw new ValidacionException("La nota no puede superar 200 caracteres.");
            if (p.ValidaHasta.Date < DateTime.Today) throw new ValidacionException("La fecha hasta la que vale no puede ser anterior a hoy.");
            if (p.ValidaHasta.Date > DateTime.Today.AddYears(1)) throw new ValidacionException("Puede valer como máximo un año.");
            int id = p.Id, version = p.Version;
            var autoriza = p.DescuentoAutorizaId;
            Db.EnTransaccion((cn, tx) =>
            {
                p.DescuentoAutorizaId = VentaRepo.ExigirDescuento(cn, tx, p.ClienteId, p.ListaId, p.Descuento > 0 || p.Lineas.Any(l => l.Descuento > 0), autoriza, usuarioId, p.SesionCajaId, id == 0 ? (int?)null : id)
                    ? autoriza ?? usuarioId : (int?)null;
                var datos = new
                {
                    id, p.Tipo, usuarioId, equipo = AuditoriaRepo.EquipoId(cn, tx), p.ClienteId, p.ListaId, p.Descuento, p.DescuentoAutorizaId, hasta = p.ValidaHasta.Date, p.Nota
                };
                if (id == 0)
                {
                    cn.Execute("UPDATE FOLIOS SET ULTIMO = ULTIMO + 1 WHERE TIPO = 'PREVENTA'", transaction: tx);
                    p.Numero = cn.ExecuteScalar<int>("SELECT ULTIMO FROM FOLIOS WHERE TIPO = 'PREVENTA'", transaction: tx);
                    p.Version = 1;
                    p.Id = cn.ExecuteScalar<int>("INSERT INTO PREVENTAS (NUMERO, TIPO, USUARIO_ID, EQUIPO_ID, CLIENTE_ID, LISTA_ID, DESCUENTO, DESCUENTO_AUTORIZA_ID, VALIDA_HASTA, NOTA) " +
                        "VALUES (@Numero, @Tipo, @usuarioId, @equipo, @ClienteId, @ListaId, @Descuento, @DescuentoAutorizaId, @hasta, @Nota) RETURNING ID",
                        new { p.Numero, datos.Tipo, usuarioId, datos.equipo, datos.ClienteId, datos.ListaId, datos.Descuento, datos.DescuentoAutorizaId, datos.hasta, datos.Nota }, tx);
                }
                else
                {
                    Bloquear(cn, tx, id, version);
                    p.Version = version + 1;
                    cn.Execute("UPDATE PREVENTAS SET TIPO = @Tipo, FECHA = CURRENT_TIMESTAMP, VERSION = VERSION + 1, CLIENTE_ID = @ClienteId, LISTA_ID = @ListaId, DESCUENTO = @Descuento, " +
                        "DESCUENTO_AUTORIZA_ID = @DescuentoAutorizaId, VALIDA_HASTA = @hasta, NOTA = @Nota WHERE ID = @id", datos, tx);
                    cn.Execute("DELETE FROM PREVENTA_DETALLE WHERE PREVENTA_ID = @id", new { id }, tx);
                }
                cn.Execute("INSERT INTO PREVENTA_DETALLE (PREVENTA_ID, PRODUCTO_ID, DESCRIPCION, CANTIDAD, FACTOR, PRECIO_UNITARIO, DESCUENTO) VALUES (@preventa, @ProductoId, @Descripcion, @Cantidad, @Factor, @PrecioUnitario, @Descuento)",
                    p.Lineas.Select(l => new { preventa = p.Id, l.ProductoId, l.Descripcion, l.Cantidad, l.Factor, l.PrecioUnitario, l.Descuento }).ToList(), tx);
            });
        }

        /// <summary>Reserva la preventa hasta el fin de la transacción. Falla si ya se cobró, se anuló o la cambiaron desde que se abrió.</summary>
        /// <param name="version">null = no importa si cambió.</param>
        internal static void Bloquear(IDbConnection cn, IDbTransaction tx, int id, int? version)
        {
            var p = cn.QueryFirstOrDefault<Preventa>("SELECT ID, NUMERO, TIPO, VERSION, ANULADA_EN FROM PREVENTAS WHERE ID = @id WITH LOCK", new { id }, tx)
                ?? throw new ValidacionException("Esa preventa ya no existe.");
            var folio = cn.QueryFirstOrDefault<int?>("SELECT FOLIO FROM VENTAS WHERE PREVENTA_ID = @id", new { id }, tx);
            var nombre = $"{TiposPreventa.Nombre(p.Tipo)} N° {p.Numero}";
            if (folio.HasValue) throw new ValidacionException($"{nombre}: ya se cobró, con el comprobante {folio.Value:000000}.");
            if (p.AnuladaEn.HasValue) throw new ValidacionException($"{nombre}: está anulada.");
            if (version.HasValue && version != p.Version) throw new ValidacionException($"{nombre}: la cambiaron en otro equipo. Ábrala de nuevo para ver los cambios.");
        }

        public static void Anular(int id, int usuarioId)
        {
            Db.EnTransaccion((cn, tx) =>
            {
                Bloquear(cn, tx, id, null);
                cn.Execute("UPDATE PREVENTAS SET ANULADA_EN = CURRENT_TIMESTAMP, ANULADA_POR_ID = @usuarioId WHERE ID = @id", new { id, usuarioId }, tx);
            });
        }

        public static Preventa Obtener(int id) => Obtener("p.ID = @valor", id);
        public static Preventa PorNumero(int numero) => Obtener("p.NUMERO = @valor", numero);

        private static Preventa Obtener(string donde, int valor)
        {
            using (var cn = Db.Abrir())
            {
                var p = cn.QueryFirstOrDefault<Preventa>(Select + "WHERE " + donde, new { valor });
                if (p == null) return null;
                p.Lineas = cn.Query<LineaVenta>("SELECT d.ID, d.PRODUCTO_ID, d.DESCRIPCION, d.CANTIDAD, d.FACTOR, d.PRECIO_UNITARIO, d.DESCUENTO, p.AFECTO_IVA, (p.TIPO_VENTA = 'PESO') AS ES_PESO " +
                    "FROM PREVENTA_DETALLE d JOIN PRODUCTOS p ON p.ID = d.PRODUCTO_ID WHERE d.PREVENTA_ID = @Id ORDER BY d.ID", new { p.Id }).ToList();
                p.IvaPorcentaje = decimal.Parse(cn.QueryFirstOrDefault<string>("SELECT VALOR FROM CONFIGURACION WHERE CLAVE = 'IVA_PORCENTAJE'") ?? "19", CultureInfo.InvariantCulture);
                return p;
            }
        }

        /// <param name="todas">false = las pendientes (las vencidas siguen a la vista una semana); true = además cobradas y anuladas, de los últimos 90 días.</param>
        public static List<Preventa> Listar(string tipo = null, string filtro = null, bool todas = false)
        {
            filtro = (filtro ?? "").Trim();
            if (filtro.Length > 100) filtro = filtro.Substring(0, 100);
            int? numero = int.TryParse(filtro.TrimStart('P', 'p'), out var n) ? n : (int?)null;
            using (var cn = Db.Abrir())
                return cn.Query<Preventa>(Select + "WHERE " + (todas ? "p.VALIDA_HASTA >= DATEADD(-90 DAY TO CURRENT_DATE) " : "p.VALIDA_HASTA >= DATEADD(-7 DAY TO CURRENT_DATE) AND p.ANULADA_EN IS NULL AND v.ID IS NULL ") +
                    (tipo == null ? "" : "AND p.TIPO = @tipo ") +
                    (filtro.Length == 0 ? "" : numero.HasValue ? "AND p.NUMERO = @numero " : "AND (c.NOMBRE COLLATE UNICODE_CI_AI CONTAINING @filtro OR p.NOTA COLLATE UNICODE_CI_AI CONTAINING @filtro OR u.NOMBRE COLLATE UNICODE_CI_AI CONTAINING @filtro) ") +
                    "ORDER BY p.NUMERO DESC ROWS 500", new { tipo, numero, filtro }).ToList();
        }

        /// <summary>Preventas y ventas en espera por cobrar hoy (las cotizaciones no apuran).</summary>
        public static int ContarPendientes()
        {
            using (var cn = Db.Abrir())
                return cn.ExecuteScalar<int>("SELECT COUNT(*) FROM PREVENTAS p LEFT JOIN VENTAS v ON v.PREVENTA_ID = p.ID WHERE p.VALIDA_HASTA >= CURRENT_DATE AND p.ANULADA_EN IS NULL AND v.ID IS NULL AND p.TIPO <> 'COTIZACION'");
        }
    }
}
