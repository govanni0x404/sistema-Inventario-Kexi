using System.Collections.Generic;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    public static class CortesiaRepo
    {
        public static List<(int id, string nombre)> Motivos()
        {
            using (var cn = Db.Abrir()) return cn.Query<(int, string)>("SELECT ID, NOMBRE FROM MOTIVOS_CORTESIA ORDER BY ORDEN").ToList();
        }

        /// <summary>Saca los productos de la bodega y deja el motivo y quién lo autorizó. Deja en <paramref name="c"/> el Id y el folio.</summary>
        public static void Registrar(Cortesia c, int usuarioId)
        {
            c.Nota = string.IsNullOrWhiteSpace(c.Nota) ? null : c.Nota.Trim();
            if (c.Nota?.Length > 300) throw new ValidacionException("La nota no puede superar 300 caracteres.");
            if (c.Lineas.Count == 0) throw new ValidacionException("Agregue al menos un producto.");
            Db.EnTransaccion((cn, tx) =>
            {
                AuditoriaRepo.Exigir(cn, tx, c.AutorizaId ?? usuarioId, Permisos.Cortesia, "Regalar productos lo debe autorizar un administrador.");
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM MOTIVOS_CORTESIA WHERE ID = @MotivoId", new { c.MotivoId }, tx) == 0) throw new ValidacionException("Elija el motivo.");
                if (c.PreventaId.HasValue)
                {
                    PreventaRepo.Bloquear(cn, tx, c.PreventaId.Value, c.PreventaVersion);
                    cn.Execute("UPDATE PREVENTAS SET ANULADA_EN = CURRENT_TIMESTAMP, ANULADA_POR_ID = @usuarioId WHERE ID = @id", new { id = c.PreventaId, usuarioId }, tx);
                }
                BodegaRepo.ExigirActiva(cn, tx, c.BodegaId);
                bool sinStock = cn.QueryFirstOrDefault<string>("SELECT VALOR FROM CONFIGURACION WHERE CLAVE = 'PERMITIR_VENTA_SIN_STOCK'", transaction: tx) == "SI";
                var salen = new List<(int producto, decimal cantidad, long? costo, long valor)>();
                foreach (var g in c.Lineas.GroupBy(l => l.ProductoId).OrderBy(g => g.Key)) // siempre en el mismo orden: dos equipos no se bloquean entre sí
                {
                    var p = StockRepo.Bloquear(cn, tx, g.Key);
                    if (p == null || !p.Activo) throw new ValidacionException($"\"{g.First().Descripcion}\" ya no está disponible.");
                    foreach (var l in g) InventarioRepo.ValidarCantidad(new LineaInventario { ProductoId = p.Id, Cantidad = l.Cantidad }, p, permiteCero: false);
                    decimal cantidad = g.Sum(l => l.Cantidad), hay = StockRepo.Hay(cn, tx, p.Id, c.BodegaId);
                    if (cantidad > hay && !sinStock) throw new ValidacionException($"No hay stock suficiente de \"{p.Nombre}\"{BodegaRepo.Donde(cn, tx, c.BodegaId)}: quedan {hay:0.###} y se quieren regalar {cantidad:0.###}.");
                    StockRepo.Mover(cn, tx, p.Id, c.BodegaId, -cantidad);
                    salen.Add((p.Id, cantidad, p.Costo > 0 ? p.Costo : (long?)null, g.Sum(l => l.ValorVenta)));
                }
                cn.Execute("UPDATE FOLIOS SET ULTIMO = ULTIMO + 1 WHERE TIPO = 'CORTESIA'", transaction: tx);
                c.Folio = cn.ExecuteScalar<int>("SELECT ULTIMO FROM FOLIOS WHERE TIPO = 'CORTESIA'", transaction: tx);
                c.Id = cn.ExecuteScalar<int>("INSERT INTO INVENTARIO_DOCUMENTOS (TIPO, USUARIO_ID, OBSERVACION, EQUIPO_ID, BODEGA_ID) VALUES (@tipo, @usuarioId, @Nota, @equipo, @BodegaId) RETURNING ID",
                    new { tipo = TipoInventario.Cortesia, usuarioId, c.Nota, equipo = AuditoriaRepo.EquipoId(cn, tx), c.BodegaId }, tx);
                cn.Execute("INSERT INTO CORTESIAS (DOCUMENTO_ID, FOLIO, MOTIVO_ID, CLIENTE_ID, AUTORIZA_ID) VALUES (@Id, @Folio, @MotivoId, @ClienteId, @autoriza)",
                    new { c.Id, c.Folio, c.MotivoId, c.ClienteId, autoriza = c.AutorizaId ?? usuarioId }, tx);
                foreach (var s in salen)
                    cn.Execute("INSERT INTO INVENTARIO_DETALLE (DOCUMENTO_ID, PRODUCTO_ID, CANTIDAD, COSTO_UNITARIO, VALOR_VENTA) VALUES (@doc, @producto, @cantidad, @costo, @valor)",
                        new { doc = c.Id, s.producto, cantidad = -s.cantidad, s.costo, s.valor }, tx);
            });
        }

        public static Cortesia Obtener(int id)
        {
            using (var cn = Db.Abrir())
            {
                var c = cn.QueryFirstOrDefault<Cortesia>("SELECT h.ID, c.FOLIO, h.FECHA, h.BODEGA_ID, c.MOTIVO_ID, m.NOMBRE AS MOTIVO_NOMBRE, c.CLIENTE_ID, k.NOMBRE AS CLIENTE_NOMBRE, k.RUT AS CLIENTE_RUT, " +
                    "c.AUTORIZA_ID, a.NOMBRE AS AUTORIZA_NOMBRE, u.NOMBRE AS USUARIO_NOMBRE, h.OBSERVACION AS NOTA FROM CORTESIAS c JOIN INVENTARIO_DOCUMENTOS h ON h.ID = c.DOCUMENTO_ID " +
                    "JOIN MOTIVOS_CORTESIA m ON m.ID = c.MOTIVO_ID JOIN USUARIOS a ON a.ID = c.AUTORIZA_ID JOIN USUARIOS u ON u.ID = h.USUARIO_ID LEFT JOIN CLIENTES k ON k.ID = c.CLIENTE_ID WHERE h.ID = @id", new { id });
                if (c != null)
                    c.Lineas = cn.Query<LineaCortesia>("SELECT d.PRODUCTO_ID, p.NOMBRE AS DESCRIPCION, (p.TIPO_VENTA = 'PESO') AS ES_PESO, -d.CANTIDAD AS CANTIDAD, d.VALOR_VENTA " +
                        "FROM INVENTARIO_DETALLE d JOIN PRODUCTOS p ON p.ID = d.PRODUCTO_ID WHERE d.DOCUMENTO_ID = @id ORDER BY d.ID", new { id }).ToList();
                return c;
            }
        }
    }
}
