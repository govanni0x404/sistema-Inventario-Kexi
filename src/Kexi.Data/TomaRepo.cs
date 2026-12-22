using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>
    /// Toma de inventario. Se puede vender mientras se cuenta: la diferencia de cada producto se saca contra el
    /// stock que había en el momento de contarlo, no contra el que hay al aplicar.
    /// </summary>
    public static class TomaRepo
    {
        private const string Select =
            "SELECT t.ID, t.FECHA, t.BODEGA_ID, b.NOMBRE AS BODEGA_NOMBRE, t.CATEGORIA_ID, c.NOMBRE AS CATEGORIA_NOMBRE, u.NOMBRE AS USUARIO_NOMBRE, t.OBSERVACION, " +
            "t.CERRADA_EN, x.NOMBRE AS CERRADA_POR, t.ANULADA, t.DOCUMENTO_ID, (SELECT COUNT(DISTINCT k.PRODUCTO_ID) FROM TOMA_CONTEOS k WHERE k.TOMA_ID = t.ID) AS CONTADOS " +
            "FROM TOMAS_INVENTARIO t JOIN BODEGAS b ON b.ID = t.BODEGA_ID JOIN USUARIOS u ON u.ID = t.USUARIO_ID " +
            "LEFT JOIN CATEGORIAS c ON c.ID = t.CATEGORIA_ID LEFT JOIN USUARIOS x ON x.ID = t.CERRADA_POR_ID ";
        private const string SinPermiso = "Su usuario no tiene permiso para corregir el stock.";

        /// <summary>Primero las abiertas y después las cerradas, de la más nueva a la más antigua.</summary>
        public static List<Toma> Listar(int max = 200)
        {
            using (var cn = Db.Abrir())
                return cn.Query<Toma>(Select.Insert("SELECT ".Length, $"FIRST {max} ") + "ORDER BY IIF(t.CERRADA_EN IS NULL, 0, 1), t.ID DESC").ToList();
        }

        public static Toma Obtener(int id)
        {
            using (var cn = Db.Abrir()) return cn.QueryFirstOrDefault<Toma>(Select + "WHERE t.ID = @id", new { id });
        }

        public static int Crear(int bodegaId, int? categoriaId, string observacion, int usuarioId)
        {
            observacion = string.IsNullOrWhiteSpace(observacion) ? null : observacion.Trim();
            if (observacion?.Length > 200) throw new ValidacionException("La observación no puede superar 200 caracteres.");
            int id = 0;
            Db.EnTransaccion((cn, tx) =>
            {
                AuditoriaRepo.Exigir(cn, tx, usuarioId, Permisos.Ajuste, SinPermiso);
                // Bloquea la bodega: dos personas no pueden empezar la misma toma a la vez
                cn.Query("SELECT ID FROM BODEGAS WHERE ID = @bodegaId FOR UPDATE WITH LOCK", new { bodegaId }, tx);
                BodegaRepo.ExigirActiva(cn, tx, bodegaId);
                var otra = cn.QueryFirstOrDefault<int?>("SELECT FIRST 1 ID FROM TOMAS_INVENTARIO WHERE CERRADA_EN IS NULL AND BODEGA_ID = @bodegaId " +
                    (categoriaId.HasValue ? "AND (CATEGORIA_ID IS NULL OR CATEGORIA_ID = @categoriaId)" : ""), new { bodegaId, categoriaId }, tx);
                if (otra.HasValue) throw new ValidacionException($"Ya hay una toma abierta con esos productos (N° {otra}). Continúe esa, o anúlela.");
                id = cn.ExecuteScalar<int>("INSERT INTO TOMAS_INVENTARIO (BODEGA_ID, CATEGORIA_ID, USUARIO_ID, EQUIPO_ID, OBSERVACION) VALUES (@bodegaId, @categoriaId, @usuarioId, @equipo, @observacion) RETURNING ID",
                    new { bodegaId, categoriaId, usuarioId, equipo = AuditoriaRepo.EquipoId(cn, tx), observacion }, tx);
                AuditoriaRepo.Registrar(cn, tx, "TOMA_NUEVA", id, $"N° {id}", null, usuarioId);
            });
            return id;
        }

        /// <summary>Suma lo contado en un lugar. Contar 0 también vale: quiere decir "revisé y no hay".</summary>
        public static void Contar(int tomaId, int productoId, decimal cantidad, int usuarioId)
        {
            Db.EnTransaccion((cn, tx) =>
            {
                var toma = BloquearAbierta(cn, tx, tomaId);
                // Con el producto bloqueado, una venta queda entera antes o entera después de este conteo
                var p = StockRepo.Bloquear(cn, tx, productoId);
                if (p == null) throw new ValidacionException("El producto ya no existe.");
                InventarioRepo.ValidarCantidad(new LineaInventario { ProductoId = productoId, Cantidad = cantidad }, p, permiteCero: true);
                if (toma.CategoriaId.HasValue && cn.ExecuteScalar<int?>("SELECT CATEGORIA_ID FROM PRODUCTOS WHERE ID = @productoId", new { productoId }, tx) != toma.CategoriaId)
                    throw new ValidacionException($"\"{p.Nombre}\" no es de la categoría de esta toma.");
                var antes = cn.ExecuteScalar<decimal?>("SELECT SUM(CANTIDAD) FROM TOMA_CONTEOS WHERE TOMA_ID = @tomaId AND PRODUCTO_ID = @productoId", new { tomaId, productoId }, tx) ?? 0;
                if (antes + cantidad > InventarioRepo.CantidadMaxima) throw new ValidacionException($"La cantidad de \"{p.Nombre}\" es demasiado grande.");
                cn.Execute("INSERT INTO TOMA_CONTEOS (TOMA_ID, PRODUCTO_ID, CANTIDAD, USUARIO_ID, EQUIPO_ID) VALUES (@tomaId, @productoId, @cantidad, @usuarioId, @equipo)",
                    new { tomaId, productoId, cantidad, usuarioId, equipo = AuditoriaRepo.EquipoId(cn, tx) }, tx);
            });
        }

        /// <summary>Borra lo contado de un producto para contarlo de nuevo.</summary>
        public static void QuitarConteo(int tomaId, int productoId)
        {
            Db.EnTransaccion((cn, tx) =>
            {
                BloquearAbierta(cn, tx, tomaId);
                cn.Execute("DELETE FROM TOMA_CONTEOS WHERE TOMA_ID = @tomaId AND PRODUCTO_ID = @productoId", new { tomaId, productoId }, tx);
            });
        }

        /// <summary>Cambia cuando alguien cuenta, quita un conteo o cierra la toma: evita leer todo de nuevo si no pasó nada.</summary>
        public static string Huella(int tomaId)
        {
            using (var cn = Db.Abrir())
                return cn.ExecuteScalar<string>("SELECT (SELECT COUNT(*) || '-' || COALESCE(MAX(ID), 0) FROM TOMA_CONTEOS WHERE TOMA_ID = t.ID) || IIF(t.CERRADA_EN IS NULL, '', '-cerrada') " +
                    "FROM TOMAS_INVENTARIO t WHERE t.ID = @tomaId", new { tomaId });
        }

        /// <param name="productoId">Solo ese producto; null = todos los de la toma, contados y sin contar.</param>
        public static List<LineaToma> Lineas(int tomaId, int? productoId = null)
        {
            using (var cn = Db.Abrir())
            using (var tx = cn.BeginTransaction(IsolationLevel.Snapshot)) // una sola foto: así las ventas de ese instante no descuadran
                return Lineas(cn, tx, cn.QueryFirst<Toma>(Select + "WHERE t.ID = @tomaId", new { tomaId }, tx), productoId);
        }

        private static List<LineaToma> Lineas(IDbConnection cn, IDbTransaction tx, Toma toma, int? productoId = null)
        {
            var prm = new { toma = toma.Id, bodega = toma.BodegaId, toma.CategoriaId, productoId, toma.DocumentoId };
            string Solo(string campo) => productoId.HasValue ? $"AND {campo} = @productoId " : "";
            var conteos = cn.Query<(int producto, decimal cantidad, DateTime fecha, string quien)>(
                "SELECT k.PRODUCTO_ID, k.CANTIDAD, k.FECHA, u.NOMBRE FROM TOMA_CONTEOS k JOIN USUARIOS u ON u.ID = k.USUARIO_ID WHERE k.TOMA_ID = @toma " +
                Solo("k.PRODUCTO_ID") + "ORDER BY k.ID", prm, tx).ToLookup(k => k.producto);

            // De una toma ya aplicada, la diferencia es la que quedó en su documento
            var aplicado = toma.DocumentoId.HasValue
                ? cn.Query<(int producto, decimal cantidad, long? costo)>("SELECT PRODUCTO_ID, CANTIDAD, COSTO_UNITARIO FROM INVENTARIO_DETALLE WHERE DOCUMENTO_ID = @DocumentoId " + Solo("PRODUCTO_ID"), prm, tx).ToDictionary(x => x.producto)
                : new Dictionary<int, (int producto, decimal cantidad, long? costo)>();

            var lineas = cn.Query<LineaToma>(
                "SELECT p.ID AS PRODUCTO_ID, cp.CODIGO_BARRAS, p.NOMBRE, (p.TIPO_VENTA = 'PESO') AS ES_PESO, p.COSTO, COALESCE(s.CANTIDAD, 0) AS STOCK " +
                "FROM PRODUCTOS p LEFT JOIN STOCKS s ON s.PRODUCTO_ID = p.ID AND s.BODEGA_ID = @bodega LEFT JOIN PRODUCTO_CODIGOS cp ON cp.PRODUCTO_ID = p.ID AND cp.ES_PRINCIPAL " +
                "WHERE (((p.ACTIVO OR s.CANTIDAD <> 0) " + (toma.CategoriaId.HasValue ? "AND p.CATEGORIA_ID = @CategoriaId" : "") + ") " +
                "OR EXISTS (SELECT 1 FROM TOMA_CONTEOS k WHERE k.TOMA_ID = @toma AND k.PRODUCTO_ID = p.ID)" +
                (toma.DocumentoId.HasValue ? " OR EXISTS (SELECT 1 FROM INVENTARIO_DETALLE d WHERE d.DOCUMENTO_ID = @DocumentoId AND d.PRODUCTO_ID = p.ID)" : "") + ") " +
                Solo("p.ID") + "ORDER BY p.NOMBRE COLLATE UNICODE_CI_AI, p.ID", prm, tx).ToList();

            foreach (var l in lineas)
            {
                var suyos = conteos[l.ProductoId].ToList();
                if (suyos.Count == 0) continue;
                l.Contado = suyos.Sum(k => k.cantidad);
                l.Ultimo = suyos.Max(k => k.fecha);
                l.Quien = string.Join(", ", suyos.Select(k => k.quien).Distinct());
            }

            if (toma.Cerrada)
            {
                foreach (var l in lineas)
                {
                    if (aplicado.TryGetValue(l.ProductoId, out var a)) { l.Diferencia = a.cantidad; l.Costo = a.costo ?? l.Costo; }
                    else if (l.Contado.HasValue && !toma.Anulada) l.Diferencia = 0;
                    l.Sistema = l.Contado.HasValue && l.Diferencia.HasValue ? l.Contado - l.Diferencia : l.Diferencia.HasValue ? -l.Diferencia : null;
                }
                return toma.Anulada ? lineas.Where(l => l.Contado.HasValue).ToList() : lineas.Where(l => l.Contado.HasValue || l.Diferencia.HasValue).ToList();
            }

            if (conteos.Count == 0) return lineas;
            var desde = conteos.Min(g => g.Max(k => k.fecha));
            var rango = new { bodega = toma.BodegaId, desde, productoId };
            var despues = cn.Query<(int producto, DateTime fecha, decimal cantidad)>("SELECT PRODUCTO_ID, FECHA, CANTIDAD FROM V_KARDEX WHERE BODEGA_ID = @bodega AND FECHA > @desde " + Solo("PRODUCTO_ID"), rango, tx).ToLookup(m => m.producto);
            var corregidos = cn.Query<(int producto, DateTime fecha)>("SELECT d.PRODUCTO_ID, h.FECHA FROM INVENTARIO_DOCUMENTOS h JOIN TIPOS_INVENTARIO t ON t.CODIGO = h.TIPO JOIN INVENTARIO_DETALLE d ON d.DOCUMENTO_ID = h.ID " +
                "WHERE t.SIGNO = 0 AND h.BODEGA_ID = @bodega AND h.FECHA > @desde " + Solo("d.PRODUCTO_ID"), rango, tx).ToLookup(m => m.producto);
            foreach (var l in lineas.Where(x => x.Contado.HasValue))
            {
                l.Sistema = l.Stock - despues[l.ProductoId].Where(m => m.fecha > l.Ultimo).Sum(m => m.cantidad);
                l.YaCorregido = corregidos[l.ProductoId].Any(m => m.fecha > l.Ultimo);
                l.Diferencia = l.YaCorregido ? 0 : l.Contado - l.Sistema; // un conteo (F9) posterior manda sobre este
            }
            return lineas;
        }

        /// <summary>Corrige el stock con las diferencias y cierra la toma: todo o nada. Devuelve cuántos productos cambiaron.</summary>
        /// <param name="ceroSinContar">Deja en 0 los productos de la toma que nadie contó.</param>
        public static int Aplicar(int tomaId, bool ceroSinContar, int usuarioId)
        {
            int cambiados = 0;
            Db.EnTransaccion((cn, tx) =>
            {
                AuditoriaRepo.Exigir(cn, tx, usuarioId, Permisos.Ajuste, SinPermiso);
                BloquearAbierta(cn, tx, tomaId);
                var toma = cn.QueryFirst<Toma>(Select + "WHERE t.ID = @tomaId", new { tomaId }, tx);
                if (toma.Contados == 0) throw new ValidacionException("Todavía no se ha contado ningún producto.");

                var sinContar = "s.BODEGA_ID = @bodega AND s.CANTIDAD <> 0 AND NOT EXISTS (SELECT 1 FROM TOMA_CONTEOS k WHERE k.TOMA_ID = @tomaId AND k.PRODUCTO_ID = s.PRODUCTO_ID)" + DeCategoria(toma.CategoriaId);
                var prm = new { tomaId, bodega = toma.BodegaId, categoria = toma.CategoriaId };
                cn.Query<int>("SELECT p.ID FROM PRODUCTOS p WHERE EXISTS (SELECT 1 FROM TOMA_CONTEOS c WHERE c.TOMA_ID = @tomaId AND c.PRODUCTO_ID = p.ID)" +
                    (ceroSinContar ? $" OR EXISTS (SELECT 1 FROM STOCKS s WHERE s.PRODUCTO_ID = p.ID AND {sinContar})" : "") + " ORDER BY p.ID FOR UPDATE WITH LOCK", prm, tx).ToList();

                var ajustes = Lineas(cn, tx, toma).Where(l => l.Contado.HasValue && l.Diferencia != 0).OrderBy(l => l.ProductoId).ToList();
                int doc = NuevoDocumento(cn, tx, TipoInventario.Toma, toma.BodegaId, $"Toma N° {tomaId}" + (toma.Observacion == null ? "" : ": " + toma.Observacion), usuarioId);
                // Con una lista, el comando se prepara una sola vez: con miles de productos se nota
                cn.Execute("INSERT INTO INVENTARIO_DETALLE (DOCUMENTO_ID, PRODUCTO_ID, CANTIDAD, COSTO_UNITARIO) VALUES (@doc, @ProductoId, @Diferencia, @costo)",
                    ajustes.Select(l => new { doc, l.ProductoId, l.Diferencia, costo = l.Costo > 0 ? l.Costo : (long?)null }), tx);
                cambiados = ajustes.Count + (ceroSinContar ? AnotarEnCero(cn, tx, doc, sinContar, prm.bodega, prm.categoria, tomaId) : 0);
                MoverStock(cn, tx, doc, toma.BodegaId);
                if (cambiados == 0) cn.Execute("DELETE FROM INVENTARIO_DOCUMENTOS WHERE ID = @doc", new { doc }, tx); // todo calzó: no hay nada que corregir
                cn.Execute("UPDATE TOMAS_INVENTARIO SET CERRADA_EN = CURRENT_TIMESTAMP, CERRADA_POR_ID = @usuarioId, DOCUMENTO_ID = @doc WHERE ID = @tomaId",
                    new { usuarioId, doc = cambiados == 0 ? (int?)null : doc, tomaId }, tx);
            });
            return cambiados;
        }

        /// <summary>Cierra la toma sin tocar el stock. Lo contado se conserva para consultarlo.</summary>
        public static void Anular(int tomaId, int usuarioId)
        {
            Db.EnTransaccion((cn, tx) =>
            {
                AuditoriaRepo.Exigir(cn, tx, usuarioId, Permisos.Ajuste, SinPermiso);
                BloquearAbierta(cn, tx, tomaId);
                cn.Execute("UPDATE TOMAS_INVENTARIO SET CERRADA_EN = CURRENT_TIMESTAMP, CERRADA_POR_ID = @usuarioId, ANULADA = TRUE WHERE ID = @tomaId", new { usuarioId, tomaId }, tx);
                AuditoriaRepo.Registrar(cn, tx, "TOMA_ANULADA", tomaId, $"N° {tomaId}", null, usuarioId);
            });
        }

        // ---------------------------------------------------------------- Poner en 0

        /// <summary>Productos con stock distinto de 0 que quedarían en 0.</summary>
        public static int ContarConStock(int? bodegaId, int? categoriaId)
        {
            using (var cn = Db.Abrir())
                return cn.ExecuteScalar<int>("SELECT COUNT(DISTINCT s.PRODUCTO_ID) FROM STOCKS s WHERE s.CANTIDAD <> 0" + (bodegaId.HasValue ? " AND s.BODEGA_ID = @bodegaId" : "") + DeCategoria(categoriaId),
                    new { bodegaId, categoria = categoriaId });
        }

        /// <summary>Deja en 0 el stock de una bodega (null = todas) o de una categoría. Solo administradores. Queda en el historial de cada producto.</summary>
        public static int PonerEnCero(int? bodegaId, int? categoriaId, int usuarioId)
        {
            int cambiados = 0;
            Db.EnTransaccion((cn, tx) =>
            {
                cambiados = 0;
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM USUARIOS WHERE ID = @usuarioId AND ROL = 'ADMIN' AND ACTIVO", new { usuarioId }, tx) == 0)
                    throw new ValidacionException("Solo un administrador puede poner el inventario en 0.");
                var abierta = cn.QueryFirstOrDefault<int?>("SELECT FIRST 1 ID FROM TOMAS_INVENTARIO WHERE CERRADA_EN IS NULL" + (bodegaId.HasValue ? " AND BODEGA_ID = @bodegaId" : ""), new { bodegaId }, tx);
                if (abierta.HasValue) throw new ValidacionException($"Hay una toma de inventario abierta (N° {abierta}). Aplíquela o anúlela primero.");
                foreach (var bodega in cn.Query<int>("SELECT ID FROM BODEGAS" + (bodegaId.HasValue ? " WHERE ID = @bodegaId" : "") + " ORDER BY ID", new { bodegaId }, tx).ToList())
                {
                    var cuales = "s.BODEGA_ID = @bodega AND s.CANTIDAD <> 0" + DeCategoria(categoriaId);
                    if (cn.Query<int>($"SELECT p.ID FROM PRODUCTOS p WHERE EXISTS (SELECT 1 FROM STOCKS s WHERE s.PRODUCTO_ID = p.ID AND {cuales}) ORDER BY p.ID FOR UPDATE WITH LOCK",
                            new { bodega, categoria = categoriaId }, tx).ToList().Count == 0) continue;
                    int doc = NuevoDocumento(cn, tx, TipoInventario.Cero, bodega, null, usuarioId);
                    cambiados += AnotarEnCero(cn, tx, doc, cuales, bodega, categoriaId, null);
                    MoverStock(cn, tx, doc, bodega);
                }
                if (cambiados == 0) throw new ValidacionException("Esos productos ya tienen stock 0.");
            });
            return cambiados;
        }

        private static string DeCategoria(int? categoriaId) =>
            categoriaId.HasValue ? " AND EXISTS (SELECT 1 FROM PRODUCTOS q WHERE q.ID = s.PRODUCTO_ID AND q.CATEGORIA_ID = @categoria)" : "";

        /// <summary>Anota en el documento la salida de todo lo que queda de esos productos. Devuelve cuántos son.</summary>
        private static int AnotarEnCero(IDbConnection cn, IDbTransaction tx, int doc, string cuales, int bodega, int? categoria, int? tomaId)
        {
            return cn.Execute("INSERT INTO INVENTARIO_DETALLE (DOCUMENTO_ID, PRODUCTO_ID, CANTIDAD, COSTO_UNITARIO) " +
                "SELECT CAST(@doc AS INTEGER), s.PRODUCTO_ID, -s.CANTIDAD, NULLIF(p.COSTO, 0) FROM STOCKS s JOIN PRODUCTOS p ON p.ID = s.PRODUCTO_ID WHERE " + cuales, new { doc, bodega, categoria, tomaId }, tx);
        }

        /// <summary>De una sola vez, aunque sean miles de productos: el stock se mueve exactamente lo que quedó anotado en el documento.</summary>
        private static void MoverStock(IDbConnection cn, IDbTransaction tx, int doc, int bodega) =>
            cn.Execute("MERGE INTO STOCKS s USING (SELECT PRODUCTO_ID, CANTIDAD FROM INVENTARIO_DETALLE WHERE DOCUMENTO_ID = @doc) x ON s.PRODUCTO_ID = x.PRODUCTO_ID AND s.BODEGA_ID = @bodega " +
                "WHEN MATCHED THEN UPDATE SET CANTIDAD = s.CANTIDAD + x.CANTIDAD " +
                "WHEN NOT MATCHED THEN INSERT (PRODUCTO_ID, BODEGA_ID, CANTIDAD) VALUES (x.PRODUCTO_ID, @bodega, x.CANTIDAD)", new { doc, bodega }, tx);

        private static int NuevoDocumento(IDbConnection cn, IDbTransaction tx, string tipo, int bodega, string observacion, int usuarioId) =>
            cn.ExecuteScalar<int>("INSERT INTO INVENTARIO_DOCUMENTOS (TIPO, USUARIO_ID, OBSERVACION, EQUIPO_ID, BODEGA_ID) VALUES (@tipo, @usuarioId, @observacion, @equipo, @bodega) RETURNING ID",
                new { tipo, usuarioId, observacion, equipo = AuditoriaRepo.EquipoId(cn, tx), bodega }, tx);

        private static Toma BloquearAbierta(IDbConnection cn, IDbTransaction tx, int id)
        {
            var t = cn.QueryFirstOrDefault<Toma>("SELECT ID, BODEGA_ID, CATEGORIA_ID, CERRADA_EN FROM TOMAS_INVENTARIO WHERE ID = @id FOR UPDATE WITH LOCK", new { id }, tx);
            if (t == null || t.Cerrada) throw new ValidacionException("Esta toma ya está cerrada.");
            return t;
        }
    }
}
