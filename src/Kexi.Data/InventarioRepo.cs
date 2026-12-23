using System;
using System.Collections.Generic;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    public static class InventarioRepo
    {
        public const decimal CantidadMaxima = 999999m;

        public static List<TipoInventario> Tipos(int signo)
        {
            using (var cn = Db.Abrir())
                return cn.Query<TipoInventario>(
                    "SELECT CODIGO, NOMBRE, SIGNO FROM TIPOS_INVENTARIO WHERE SIGNO = @signo AND CODIGO <> @cortesia ORDER BY ORDEN", new { signo, cortesia = TipoInventario.Cortesia }).ToList();
        }

        /// <summary>
        /// Registra el documento y actualiza el stock en una sola transacción: o se guarda todo, o nada.
        /// </summary>
        public static void Registrar(DocumentoInventario doc, int usuarioId)
        {
            doc.NumeroDocumento = Limpiar(doc.NumeroDocumento, 30, "El número de documento");
            doc.Observacion = Limpiar(doc.Observacion, 300, "La observación");
            if (doc.Lineas == null || doc.Lineas.Count == 0) throw new ValidacionException("Agregue al menos un producto.");
            if (doc.Lineas.GroupBy(l => l.ProductoId).Any(g => g.Count() > 1))
                throw new ValidacionException("Hay un producto repetido en la lista.");

            Db.EnTransaccion((cn, tx) =>
            {
                var tipo = cn.QueryFirstOrDefault<TipoInventario>(
                    "SELECT CODIGO, NOMBRE, SIGNO FROM TIPOS_INVENTARIO WHERE CODIGO = @t", new { t = doc.Tipo ?? "" }, tx);
                if (tipo == null || tipo.Codigo == TipoInventario.Cortesia) throw new ValidacionException("Seleccione el tipo de movimiento.");
                if (tipo.Signo == 0) AuditoriaRepo.Exigir(cn, tx, usuarioId, Permisos.Ajuste, "Su usuario no tiene permiso para corregir el stock con un conteo.");
                if (doc.PedidoId.HasValue)
                {
                    if (tipo.Codigo != TipoInventario.Compra) throw new ValidacionException("Un pedido se recibe como compra a proveedor.");
                    doc.ProveedorId = PedidoRepo.Bloquear(cn, tx, doc.PedidoId.Value).ProveedorId;
                }
                if (!tipo.UsaProveedor) { doc.ProveedorId = null; doc.NumeroDocumento = null; }

                int bodega = doc.BodegaId ?? BodegaRepo.IdDeEsteEquipo(cn, tx);
                BodegaRepo.ExigirActiva(cn, tx, bodega);
                var cambios = new List<(LineaInventario linea, decimal cantidad, long? costo)>();
                // Siempre en el mismo orden, para que dos equipos no se bloqueen entre sí
                foreach (var l in doc.Lineas.OrderBy(x => x.ProductoId))
                {
                    // Bloquea la fila: nadie más puede mover este stock hasta terminar
                    var p = StockRepo.Bloquear(cn, tx, l.ProductoId);
                    if (p == null) throw new ValidacionException("Uno de los productos ya no existe.");
                    ValidarCantidad(l, p, permiteCero: tipo.Signo == 0);
                    p.Stock = StockRepo.Hay(cn, tx, p.Id, bodega);

                    if (tipo.Codigo == TipoInventario.Inicial &&
                        cn.ExecuteScalar<int>("SELECT COUNT(*) FROM V_KARDEX WHERE PRODUCTO_ID = @id AND BODEGA_ID = @bodega", new { id = p.Id, bodega }, tx) > 0)
                        throw new ValidacionException($"\"{p.Nombre}\" ya tiene movimientos: use una compra o un conteo en vez de stock inicial.");

                    var cantidad = tipo.Signo == 0 ? l.Cantidad - p.Stock : l.Cantidad * tipo.Signo;
                    if (tipo.Signo < 0 && p.Stock + cantidad < 0)
                        throw new ValidacionException($"No hay stock suficiente de \"{p.Nombre}\"{BodegaRepo.Donde(cn, tx, bodega)}: quedan {p.Stock:0.###} y quiere sacar {l.Cantidad:0.###}.");
                    if (cantidad != 0) cambios.Add((l, cantidad, tipo.Signo > 0 ? l.CostoUnitario : p.Costo > 0 ? p.Costo : (long?)null)); // lo que sale vale lo que costaba ese día
                }
                if (cambios.Count == 0)
                    throw new ValidacionException("Lo contado es igual al stock del sistema: no hay nada que ajustar.");

                doc.Id = cn.ExecuteScalar<int>(
                    "INSERT INTO INVENTARIO_DOCUMENTOS (TIPO, USUARIO_ID, PROVEEDOR_ID, NUMERO_DOCUMENTO, OBSERVACION, EQUIPO_ID, BODEGA_ID, PEDIDO_ID) " +
                    "VALUES (@Tipo, @usuarioId, @ProveedorId, @NumeroDocumento, @Observacion, @equipo, @bodega, @PedidoId) RETURNING ID",
                    new { doc.Tipo, usuarioId, doc.ProveedorId, doc.NumeroDocumento, doc.Observacion, equipo = AuditoriaRepo.EquipoId(cn, tx), bodega, doc.PedidoId }, tx);

                foreach (var (l, cantidad, costo) in cambios)
                {
                    cn.Execute("INSERT INTO INVENTARIO_DETALLE (DOCUMENTO_ID, PRODUCTO_ID, CANTIDAD, COSTO_UNITARIO, VENCE) VALUES (@doc, @prod, @cantidad, @costo, @vence)",
                        new { doc = doc.Id, prod = l.ProductoId, cantidad, costo, vence = tipo.Signo > 0 ? l.Vence : null }, tx);
                    StockRepo.Mover(cn, tx, l.ProductoId, bodega, cantidad);
                    if (tipo.Signo > 0 && doc.ActualizarCosto && costo > 0)
                        cn.Execute("UPDATE PRODUCTOS SET COSTO = @costo, ACTUALIZADO_EN = CURRENT_TIMESTAMP WHERE ID = @id",
                            new { costo, id = l.ProductoId }, tx);
                }
            });
        }

        /// <summary>Últimos movimientos de un producto, del más nuevo al más antiguo, con el saldo después de cada uno.</summary>
        /// <param name="entradas">true = solo lo que entró; false = solo lo que salió; null = todo.</param>
        public static List<MovimientoKardex> Kardex(int productoId, int max = 500, int? bodegaId = null, bool? entradas = null)
        {
            using (var cn = Db.Abrir())
                return cn.Query<MovimientoKardex>(
                    $"SELECT FIRST {Math.Max(1, max)} k.*, u.NOMBRE AS USUARIO_NOMBRE, pr.NOMBRE AS PROVEEDOR_NOMBRE, b.NOMBRE AS BODEGA_NOMBRE FROM (" +
                    "SELECT FECHA, ORIGEN, DETALLE_ID, MOVIMIENTO, CANTIDAD, COSTO_UNITARIO, DOCUMENTO, PROVEEDOR_ID, USUARIO_ID, OBSERVACION, BODEGA_ID, " +
                    "SUM(CANTIDAD) OVER (ORDER BY FECHA, ORIGEN, DETALLE_ID) AS SALDO FROM V_KARDEX WHERE PRODUCTO_ID = @productoId" + (bodegaId.HasValue ? " AND BODEGA_ID = @bodegaId" : "") + ") k JOIN BODEGAS b ON b.ID = k.BODEGA_ID " +
                    "LEFT JOIN USUARIOS u ON u.ID = k.USUARIO_ID LEFT JOIN PROVEEDORES pr ON pr.ID = k.PROVEEDOR_ID " + (entradas == null ? "" : entradas.Value ? "WHERE k.CANTIDAD > 0 " : "WHERE k.CANTIDAD < 0 ") +
                    "ORDER BY k.FECHA DESC, k.ORIGEN DESC, k.DETALLE_ID DESC", new { productoId, bodegaId }).ToList();
        }

        internal static void ValidarCantidad(LineaInventario l, Producto p, bool permiteCero)
        {
            if (l.Cantidad < 0 || (l.Cantidad == 0 && !permiteCero))
                throw new ValidacionException($"Ingrese la cantidad de \"{p.Nombre}\".");
            if (l.Cantidad > CantidadMaxima)
                throw new ValidacionException($"La cantidad de \"{p.Nombre}\" es demasiado grande.");
            if (!p.EsPeso && l.Cantidad != Math.Floor(l.Cantidad))
                throw new ValidacionException($"\"{p.Nombre}\" se vende por unidad: la cantidad debe ser un número entero.");
            if (l.Cantidad != Math.Round(l.Cantidad, 3))
                throw new ValidacionException($"\"{p.Nombre}\": use como máximo 3 decimales (gramos).");
            if (l.CostoUnitario < 0) throw new ValidacionException($"El costo de \"{p.Nombre}\" no puede ser negativo.");
        }

        private static string Limpiar(string s, int max, string campo)
        {
            s = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            if (s != null && s.Length > max) throw new ValidacionException($"{campo} no puede superar {max} caracteres.");
            return s;
        }
    }
}
