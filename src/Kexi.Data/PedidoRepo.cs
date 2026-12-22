using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>Compras: qué falta, pedidos a proveedores y productos por vencer.</summary>
    public static class PedidoRepo
    {
        /// <summary>Lo que ya llegó de la línea d.</summary>
        private const string Recibido = "COALESCE((SELECT SUM(i.CANTIDAD) FROM INVENTARIO_DOCUMENTOS h JOIN INVENTARIO_DETALLE i ON i.DOCUMENTO_ID = h.ID WHERE h.PEDIDO_ID = d.PEDIDO_ID AND i.PRODUCTO_ID = d.PRODUCTO_ID), 0)";

        /// <summary>Productos en su stock mínimo o menos, contando todas las bodegas y lo que ya se pidió.</summary>
        public static List<Faltante> Faltantes(int? proveedorId = null)
        {
            using (var cn = Db.Abrir())
            {
                var pedido = cn.Query<(int id, decimal cantidad)>("SELECT d.PRODUCTO_ID, SUM(MAXVALUE(d.CANTIDAD - " + Recibido + ", 0)) FROM PEDIDOS p JOIN PEDIDO_DETALLE d ON d.PEDIDO_ID = p.ID " +
                    "WHERE p.CERRADO_EN IS NULL GROUP BY d.PRODUCTO_ID").ToDictionary(x => x.id, x => x.cantidad);
                var r = cn.Query<Faltante>("SELECT p.ID AS PRODUCTO_ID, cp.CODIGO_BARRAS, p.NOMBRE, (p.TIPO_VENTA = 'PESO') AS ES_PESO, p.PROVEEDOR_ID, pr.NOMBRE AS PROVEEDOR_NOMBRE, " + ProductoRepo.StockTotal + " AS STOCK, p.STOCK_MINIMO, p.COSTO " +
                    "FROM PRODUCTOS p LEFT JOIN PROVEEDORES pr ON pr.ID = p.PROVEEDOR_ID LEFT JOIN PRODUCTO_CODIGOS cp ON cp.PRODUCTO_ID = p.ID AND cp.ES_PRINCIPAL " +
                    "WHERE p.ACTIVO AND p.STOCK_MINIMO > 0 AND " + ProductoRepo.StockTotal + " <= p.STOCK_MINIMO " + (proveedorId.HasValue ? "AND p.PROVEEDOR_ID = @proveedorId " : ""), new { proveedorId }).ToList();
                foreach (var f in r) f.YaPedido = pedido.TryGetValue(f.ProductoId, out var c) ? c : 0;
                return r.OrderBy(f => f.ProveedorId == null).ThenBy(f => f.ProveedorNombre, StringComparer.CurrentCultureIgnoreCase).ThenBy(f => f.ProveedorId).ThenBy(f => f.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
        }

        private const string Select = "SELECT p.ID, p.NUMERO, p.FECHA, p.PROVEEDOR_ID, pr.NOMBRE AS PROVEEDOR_NOMBRE, u.NOMBRE AS USUARIO_NOMBRE, p.NOTA, p.CERRADO_EN, " +
            "(SELECT COUNT(*) FROM PEDIDO_DETALLE d WHERE d.PEDIDO_ID = p.ID) AS PRODUCTOS, " +
            "(SELECT COUNT(*) FROM PEDIDO_DETALLE d WHERE d.PEDIDO_ID = p.ID AND d.CANTIDAD > " + Recibido + ") AS FALTAN, " +
            "EXISTS (SELECT 1 FROM INVENTARIO_DOCUMENTOS h WHERE h.PEDIDO_ID = p.ID) AS ALGO_RECIBIDO, " +
            "(SELECT SUM(d.CANTIDAD * COALESCE(d.COSTO_UNITARIO, 0)) FROM PEDIDO_DETALLE d WHERE d.PEDIDO_ID = p.ID) AS TOTAL_NETO " +
            "FROM PEDIDOS p JOIN PROVEEDORES pr ON pr.ID = p.PROVEEDOR_ID JOIN USUARIOS u ON u.ID = p.USUARIO_ID ";

        /// <summary>Los 500 más nuevos.</summary>
        public static List<Pedido> Listar(bool soloPendientes)
        {
            using (var cn = Db.Abrir())
                return cn.Query<Pedido>(Select.Replace("SELECT p.ID,", "SELECT FIRST 500 p.ID,") + (soloPendientes ? "WHERE p.CERRADO_EN IS NULL AND EXISTS (SELECT 1 FROM PEDIDO_DETALLE d WHERE d.PEDIDO_ID = p.ID AND d.CANTIDAD > " + Recibido + ") " : "") + "ORDER BY p.NUMERO DESC").ToList();
        }

        public static Pedido Obtener(int id)
        {
            using (var cn = Db.Abrir()) return Obtener(cn, null, id);
        }

        private static Pedido Obtener(IDbConnection cn, IDbTransaction tx, int id)
        {
            var p = cn.QueryFirstOrDefault<Pedido>(Select + "WHERE p.ID = @id", new { id }, tx) ?? throw new ValidacionException("El pedido no existe.");
            p.Lineas = cn.Query<LineaPedido>("SELECT d.PRODUCTO_ID, cp.CODIGO_BARRAS, x.NOMBRE, (x.TIPO_VENTA = 'PESO') AS ES_PESO, d.CANTIDAD, d.COSTO_UNITARIO, " + Recibido + " AS RECIBIDO FROM PEDIDO_DETALLE d " +
                "JOIN PRODUCTOS x ON x.ID = d.PRODUCTO_ID LEFT JOIN PRODUCTO_CODIGOS cp ON cp.PRODUCTO_ID = x.ID AND cp.ES_PRINCIPAL WHERE d.PEDIDO_ID = @id ORDER BY d.ID", new { id }, tx).ToList();
            return p;
        }

        /// <summary>Crea el pedido, o lo cambia si todavía no ha llegado nada.</summary>
        public static void Guardar(Pedido p, int usuarioId)
        {
            p.Nota = string.IsNullOrWhiteSpace(p.Nota) ? null : p.Nota.Trim();
            if (p.Nota?.Length > 300) throw new ValidacionException("La nota no puede superar 300 caracteres.");
            if (p.Lineas.Count == 0) throw new ValidacionException("Agregue al menos un producto.");
            if (p.Lineas.GroupBy(l => l.ProductoId).Any(g => g.Count() > 1)) throw new ValidacionException("Hay un producto repetido en el pedido.");
            int id = p.Id;
            Db.EnTransaccion((cn, tx) =>
            {
                p.Id = id;
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM PROVEEDORES WHERE ID = @ProveedorId", new { p.ProveedorId }, tx) == 0) throw new ValidacionException("Elija el proveedor.");
                foreach (var l in p.Lineas)
                {
                    var x = cn.QueryFirstOrDefault<Producto>("SELECT ID, NOMBRE, TIPO_VENTA FROM PRODUCTOS WHERE ID = @ProductoId", new { l.ProductoId }, tx) ?? throw new ValidacionException("Uno de los productos ya no existe.");
                    InventarioRepo.ValidarCantidad(new LineaInventario { ProductoId = l.ProductoId, Cantidad = l.Cantidad, CostoUnitario = l.CostoUnitario }, x, permiteCero: false);
                }
                if (p.Id == 0)
                {
                    cn.Execute("UPDATE FOLIOS SET ULTIMO = ULTIMO + 1 WHERE TIPO = 'PEDIDO'", transaction: tx);
                    p.Numero = cn.ExecuteScalar<int>("SELECT ULTIMO FROM FOLIOS WHERE TIPO = 'PEDIDO'", transaction: tx);
                    p.Id = cn.ExecuteScalar<int>("INSERT INTO PEDIDOS (NUMERO, PROVEEDOR_ID, USUARIO_ID, EQUIPO_ID, NOTA) VALUES (@Numero, @ProveedorId, @usuarioId, @equipo, @Nota) RETURNING ID",
                        new { p.Numero, p.ProveedorId, usuarioId, equipo = AuditoriaRepo.EquipoId(cn, tx), p.Nota }, tx);
                }
                else
                {
                    var antes = Bloquear(cn, tx, p.Id);
                    if (antes.AlgoRecibido) throw new ValidacionException("Ya llegó una parte de este pedido: no se puede cambiar. Haga otro con lo que necesite.");
                    cn.Execute("UPDATE PEDIDOS SET PROVEEDOR_ID = @ProveedorId, NOTA = @Nota WHERE ID = @Id", new { p.ProveedorId, p.Nota, p.Id }, tx);
                    cn.Execute("DELETE FROM PEDIDO_DETALLE WHERE PEDIDO_ID = @Id", new { p.Id }, tx);
                }
                foreach (var l in p.Lineas)
                    cn.Execute("INSERT INTO PEDIDO_DETALLE (PEDIDO_ID, PRODUCTO_ID, CANTIDAD, COSTO_UNITARIO) VALUES (@Id, @ProductoId, @Cantidad, @CostoUnitario)", new { p.Id, l.ProductoId, l.Cantidad, l.CostoUnitario }, tx);
            });
        }

        /// <summary>Que nadie más lo reciba, cambie ni cierre hasta terminar. Falla si ya está cerrado.</summary>
        internal static Pedido Bloquear(IDbConnection cn, IDbTransaction tx, int id)
        {
            cn.ExecuteScalar<int?>("SELECT ID FROM PEDIDOS WHERE ID = @id WITH LOCK", new { id }, tx);
            var p = Obtener(cn, tx, id);
            if (p.CerradoEn != null) throw new ValidacionException($"El pedido N° {p.Numero} ya está cerrado.");
            return p;
        }

        /// <summary>Deja de esperar lo que falta (o anula el pedido, si no llegó nada).</summary>
        public static void Cerrar(int id, int usuarioId)
        {
            Db.EnTransaccion((cn, tx) =>
            {
                if (Bloquear(cn, tx, id).Faltan == 0) throw new ValidacionException("Ese pedido ya llegó completo.");
                cn.Execute("UPDATE PEDIDOS SET CERRADO_EN = CURRENT_TIMESTAMP, CERRADO_POR_ID = @usuarioId WHERE ID = @id", new { id, usuarioId }, tx);
            });
        }

        // ---------------------------------------------------------------- Vencimientos
        /// <summary>Lo que queda en stock y vence en los próximos días (o ya venció), lo más urgente primero.</summary>
        public static List<PorVencer> PorVencer(int dias)
        {
            using (var cn = Db.Abrir())
            {
                var productos = cn.Query<Producto>("SELECT p.ID, cp.CODIGO_BARRAS, p.NOMBRE, p.TIPO_VENTA, p.COSTO, " + ProductoRepo.StockTotal + " AS STOCK FROM PRODUCTOS p LEFT JOIN PRODUCTO_CODIGOS cp ON cp.PRODUCTO_ID = p.ID AND cp.ES_PRINCIPAL " +
                    "WHERE p.CONTROLA_VENCIMIENTO AND p.ACTIVO").Where(p => p.Stock > 0).ToList();
                if (productos.Count == 0) return new List<PorVencer>();
                var entradas = cn.Query<(int id, DateTime vence, decimal cantidad)>("SELECT i.PRODUCTO_ID, i.VENCE, SUM(i.CANTIDAD) FROM INVENTARIO_DETALLE i JOIN PRODUCTOS p ON p.ID = i.PRODUCTO_ID " +
                    "WHERE p.CONTROLA_VENCIMIENTO AND i.VENCE IS NOT NULL AND i.CANTIDAD > 0 GROUP BY i.PRODUCTO_ID, i.VENCE").ToLookup(e => e.id, e => (e.vence, e.cantidad));
                var hasta = DateTime.Today.AddDays(dias);
                return productos.SelectMany(p => Core.PorVencer.Repartir(p.Stock, entradas[p.Id]).Where(v => v.vence <= hasta)
                    .Select(v => new PorVencer { ProductoId = p.Id, CodigoBarras = p.CodigoBarras, Nombre = p.Nombre, EsPeso = p.EsPeso, Costo = p.Costo, Vence = v.vence, Quedan = v.quedan }))
                    .OrderBy(v => v.Vence).ThenBy(v => v.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
        }
    }
}
