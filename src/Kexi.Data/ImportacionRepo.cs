using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dapper;
using FirebirdSql.Data.FirebirdClient;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>Carga muchos productos desde una planilla: primero se analiza (no guarda nada) y después se importa.</summary>
    public static class ImportacionRepo
    {
        /// <summary>
        /// Productos por transacción. Lotes chicos: si otra caja está vendiendo, espera a lo más un instante;
        /// y si se corta la luz, se vuelve a cargar el mismo archivo y continúa donde quedó.
        /// </summary>
        private const int Lote = 100;

        /// <summary>Compara cada fila con lo que hay en Kexi y deja en Estado y Detalle lo que va a pasar.</summary>
        public static void Analizar(List<FilaImportacion> filas)
        {
            Dictionary<int, Producto> productos;
            Dictionary<string, (int id, bool principal)> codigos;
            HashSet<string> categorias, proveedoresRepetidos;
            using (var cn = Db.Abrir())
            {
                productos = cn.Query<Producto>(
                    "SELECT p.ID, p.NOMBRE, p.TIPO_VENTA, p.COSTO, p.PRECIO_VENTA, p.AFECTO_IVA, p.STOCK_MINIMO, p.ACTIVO, " +
                    "c.NOMBRE AS CATEGORIA_NOMBRE, pr.NOMBRE AS PROVEEDOR_NOMBRE FROM PRODUCTOS p " +
                    "LEFT JOIN CATEGORIAS c ON c.ID = p.CATEGORIA_ID LEFT JOIN PROVEEDORES pr ON pr.ID = p.PROVEEDOR_ID").ToDictionary(p => p.Id);
                codigos = cn.Query<(string codigo, int id, bool principal)>("SELECT CODIGO_BARRAS, PRODUCTO_ID, ES_PRINCIPAL FROM PRODUCTO_CODIGOS")
                    .ToDictionary(c => c.codigo, c => (c.id, c.principal), StringComparer.Ordinal);
                categorias = new HashSet<string>(cn.Query<string>("SELECT NOMBRE FROM CATEGORIAS").Select(Clave));
                proveedoresRepetidos = new HashSet<string>(cn.Query<string>("SELECT NOMBRE FROM PROVEEDORES").GroupBy(Clave).Where(g => g.Count() > 1).Select(g => g.Key));
            }
            var porNombre = productos.Values.ToLookup(p => Clave(p.Nombre));
            var usados = new Dictionary<int, int>(); // producto → fila que ya lo toma

            foreach (var f in filas)
            {
                if (f.Estado == EstadoImportacion.Error) continue;
                f.ProductoId = null;
                f.Detalle = "";
                Producto p = null;
                var avisos = new List<string>();
                if (f.CodigoBarras.Length > 0)
                {
                    if (codigos.TryGetValue(f.CodigoBarras, out var c))
                    {
                        p = productos[c.id];
                        if (!c.principal) { f.Falla($"Ese código es de una caja o pack de \"{p.Nombre}\". Cámbielo desde la ficha del producto."); continue; }
                    }
                    else if (f.Nombre != null && porNombre[Clave(f.Nombre)].Any()) avisos.Add("ojo: ya hay otro producto con ese nombre");
                }
                else if (f.Nombre != null)
                {
                    var iguales = porNombre[Clave(f.Nombre)].ToList();
                    if (iguales.Count > 1) { f.Falla("Hay varios productos con ese nombre: agregue el código de barras."); continue; }
                    p = iguales.FirstOrDefault();
                }
                if (f.Proveedor != null && proveedoresRepetidos.Contains(Clave(f.Proveedor))) { f.Falla($"Hay dos proveedores llamados \"{f.Proveedor}\". Deje esa celda vacía."); continue; }

                bool peso = (f.TipoVenta ?? p?.TipoVenta) == TiposVenta.Peso;
                if (!peso && f.StockMinimo is decimal m && m != Math.Floor(m)) { f.Falla("Se vende por unidad: el stock mínimo debe ser un número entero."); continue; }

                if (p == null)
                {
                    if (f.Nombre == null) { f.Falla("Falta el nombre."); continue; }
                    if (f.PrecioVenta == null) { f.Falla("Falta el precio de venta."); continue; }
                    if (!peso && f.Stock is decimal s && s != Math.Floor(s)) { f.Falla("Se vende por unidad: el stock debe ser un número entero. Si es a granel, ponga Kg en \"Se vende\"."); continue; }
                    f.Estado = EstadoImportacion.Nuevo;
                    if (f.Categoria != null && !categorias.Contains(Clave(f.Categoria))) avisos.Add($"crea la categoría \"{f.Categoria}\"");
                    if (f.PrecioVenta == 0) avisos.Add("ojo: precio $0");
                }
                else
                {
                    if (usados.TryGetValue(p.Id, out var otra)) { f.Falla($"Es el mismo producto de la fila {otra}."); continue; }
                    usados[p.Id] = f.Fila;
                    f.ProductoId = p.Id;
                    var cambios = Cambios(f, p);
                    f.Estado = cambios.Count > 0 ? EstadoImportacion.Actualiza : EstadoImportacion.SinCambios;
                    avisos.InsertRange(0, cambios);
                    if (!p.Activo) avisos.Add("está desactivado");
                }
                f.Detalle = string.Join(" · ", avisos);
            }
        }

        private static List<string> Cambios(FilaImportacion f, Producto p)
        {
            var r = new List<string>();
            if (f.Nombre != null && f.Nombre != p.Nombre) r.Add($"nombre: {p.Nombre} → {f.Nombre}");
            if (f.PrecioVenta is long precio && precio != p.PrecioVenta) r.Add($"precio: {Clp.Formatear(p.PrecioVenta)} → {Clp.Formatear(precio)}");
            if (f.Costo is long costo && costo != p.Costo) r.Add($"costo: {Clp.Formatear(p.Costo)} → {Clp.Formatear(costo)}");
            if (f.Categoria != null && Clave(f.Categoria) != Clave(p.CategoriaNombre)) r.Add($"categoría: {p.CategoriaNombre ?? "(ninguna)"} → {f.Categoria}");
            if (f.Proveedor != null && Clave(f.Proveedor) != Clave(p.ProveedorNombre)) r.Add($"proveedor: {p.ProveedorNombre ?? "(ninguno)"} → {f.Proveedor}");
            if (f.TipoVenta != null && f.TipoVenta != p.TipoVenta) r.Add(f.TipoVenta == TiposVenta.Peso ? "pasa a venderse por kg" : "pasa a venderse por unidad");
            if (f.AfectoIva is bool iva && iva != p.AfectoIva) r.Add(iva ? "pasa a afecto a IVA" : "pasa a exento de IVA");
            if (f.StockMinimo is decimal min && min != p.StockMinimo) r.Add($"stock mínimo: {p.StockMinimo:0.###} → {min:0.###}");
            return r;
        }

        /// <summary>
        /// Guarda las filas nuevas y las que cambian. <paramref name="avance"/> recibe cuántas van listas:
        /// si algo falla a mitad de camino, esas ya quedaron guardadas.
        /// </summary>
        public static void Importar(List<FilaImportacion> filas, int usuarioId, string archivo, Action<int> avance)
        {
            // Siempre en el mismo orden que las ventas, para no bloquearse entre sí
            var pendientes = filas.Where(f => f.Estado == EstadoImportacion.Actualiza).OrderBy(f => f.ProductoId)
                .Concat(filas.Where(f => f.Estado == EstadoImportacion.Nuevo)).ToList();
            var observacion = "Importado de " + archivo;
            if (observacion.Length > 300) observacion = observacion.Substring(0, 300);

            Db.EnTransaccion((cn, tx) =>
            {
                AuditoriaRepo.Exigir(cn, tx, usuarioId, Permisos.Precio, "Su usuario no tiene permiso para poner ni cambiar precios.");
                AuditoriaRepo.Registrar(cn, tx, "IMPORTACION", null, $"{archivo}: {pendientes.Count(f => f.Estado == EstadoImportacion.Nuevo):N0} nuevos y {pendientes.Count(f => f.Estado == EstadoImportacion.Actualiza):N0} por actualizar", null, usuarioId);
            });
            CrearCategoriasYProveedores(pendientes);
            Dictionary<string, int> categorias, proveedores;
            using (var cn = Db.Abrir())
            {
                categorias = Ids(cn, "CATEGORIAS");
                proveedores = Ids(cn, "PROVEEDORES");
            }

            for (int i = 0; i < pendientes.Count; i += Lote)
            {
                var lote = pendientes.Skip(i).Take(Lote).ToList();
                try { Db.EnTransaccion((cn, tx) => GuardarLote(cn, tx, lote, usuarioId, observacion, categorias, proveedores)); }
                catch (FbException ex) when (Db.EsRepetido(ex))
                {
                    throw new ValidacionException("Otro equipo creó uno de estos productos mientras tanto. Revise la lista actualizada e importe de nuevo.");
                }
                avance?.Invoke(i + lote.Count);
            }
        }

        private static void GuardarLote(FbConnection cn, FbTransaction tx, List<FilaImportacion> lote, int usuarioId, string observacion,
            Dictionary<string, int> categorias, Dictionary<string, int> proveedores)
        {
            int documento = 0, bodega = BodegaRepo.IdDeEsteEquipo(cn, tx);
            foreach (var f in lote)
            {
                int? categoria = f.Categoria == null ? (int?)null : categorias[Clave(f.Categoria)];
                int? proveedor = f.Proveedor == null ? (int?)null : proveedores[Clave(f.Proveedor)];
                if (f.ProductoId is int id)
                {
                    var antes = cn.QueryFirstOrDefault<Producto>(string.Format(ProductoRepo.Select, "") + "WHERE p.ID = @id", new { id }, tx);
                    // Una celda vacía (null) conserva lo que ya tenía el producto
                    int n = cn.Execute(
                        "UPDATE PRODUCTOS SET NOMBRE = COALESCE(CAST(@Nombre AS VARCHAR(150)), NOMBRE), CATEGORIA_ID = COALESCE(CAST(@categoria AS INTEGER), CATEGORIA_ID), " +
                        "PROVEEDOR_ID = COALESCE(CAST(@proveedor AS INTEGER), PROVEEDOR_ID), TIPO_VENTA = COALESCE(CAST(@TipoVenta AS VARCHAR(10)), TIPO_VENTA), " +
                        "COSTO = COALESCE(CAST(@Costo AS BIGINT), COSTO), PRECIO_VENTA = COALESCE(CAST(@PrecioVenta AS BIGINT), PRECIO_VENTA), " +
                        "AFECTO_IVA = COALESCE(CAST(@AfectoIva AS BOOLEAN), AFECTO_IVA), STOCK_MINIMO = COALESCE(CAST(@StockMinimo AS NUMERIC(15,3)), STOCK_MINIMO), " +
                        "ACTUALIZADO_EN = CURRENT_TIMESTAMP WHERE ID = @id",
                        new { f.Nombre, categoria, proveedor, f.TipoVenta, f.Costo, f.PrecioVenta, f.AfectoIva, f.StockMinimo, id }, tx);
                    if (n == 0) throw new ValidacionException($"El producto de la fila {f.Fila} ya no existe.");
                    var cambios = ProductoRepo.Comparar(antes, cn.QueryFirst<Producto>(string.Format(ProductoRepo.Select, "") + "WHERE p.ID = @id", new { id }, tx));
                    if (cambios.Count > 0) AuditoriaRepo.Registrar(cn, tx, "PRODUCTO_EDITA", id, antes.Nombre, cambios, usuarioId);
                    continue;
                }

                var stock = f.Stock ?? 0;
                int nuevo = cn.ExecuteScalar<int>(
                    "INSERT INTO PRODUCTOS (NOMBRE, CATEGORIA_ID, PROVEEDOR_ID, TIPO_VENTA, COSTO, PRECIO_VENTA, AFECTO_IVA, STOCK_MINIMO) " +
                    "VALUES (@Nombre, @categoria, @proveedor, @tipo, @costo, @PrecioVenta, @iva, @minimo) RETURNING ID",
                    new { f.Nombre, categoria, proveedor, tipo = f.TipoVenta ?? TiposVenta.Unidad, costo = f.Costo ?? 0, f.PrecioVenta, iva = f.AfectoIva ?? true, minimo = f.StockMinimo ?? 0 }, tx);
                ProductoRepo.InsertarPrincipal(cn, tx, nuevo, f.CodigoBarras.Length > 0 ? f.CodigoBarras : ProductoRepo.GenerarCodigoLibre(cn, tx, nuevo, Enumerable.Empty<string>()));

                if (stock <= 0) continue;
                // El stock queda explicado en el kardex, como cualquier otro movimiento
                if (documento == 0)
                    documento = cn.ExecuteScalar<int>("INSERT INTO INVENTARIO_DOCUMENTOS (TIPO, USUARIO_ID, OBSERVACION, EQUIPO_ID, BODEGA_ID) VALUES (@tipo, @usuarioId, @observacion, @equipo, @bodega) RETURNING ID",
                        new { tipo = TipoInventario.Inicial, usuarioId, observacion, equipo = AuditoriaRepo.EquipoId(cn, tx), bodega }, tx);
                cn.Execute("INSERT INTO INVENTARIO_DETALLE (DOCUMENTO_ID, PRODUCTO_ID, CANTIDAD, COSTO_UNITARIO) VALUES (@documento, @nuevo, @stock, @costo)",
                    new { documento, nuevo, stock, costo = f.Costo > 0 ? f.Costo : null }, tx);
                StockRepo.Mover(cn, tx, nuevo, bodega, stock);
            }
        }

        private static void CrearCategoriasYProveedores(List<FilaImportacion> filas)
        {
            Db.EnTransaccion((cn, tx) =>
            {
                foreach (var (tabla, nombres) in new[] { ("CATEGORIAS", filas.Select(f => f.Categoria)), ("PROVEEDORES", filas.Select(f => f.Proveedor)) })
                {
                    var hay = new HashSet<string>(cn.Query<string>($"SELECT NOMBRE FROM {tabla}", transaction: tx).Select(Clave));
                    foreach (var nombre in nombres.Where(n => n != null))
                        if (hay.Add(Clave(nombre)))
                            cn.Execute($"INSERT INTO {tabla} (NOMBRE) VALUES (@nombre)", new { nombre }, tx);
                }
            });
        }

        private static Dictionary<string, int> Ids(FbConnection cn, string tabla) =>
            cn.Query<(int id, string nombre)>($"SELECT ID, NOMBRE FROM {tabla} ORDER BY ID").GroupBy(x => Clave(x.nombre)).ToDictionary(g => g.Key, g => g.First().id);

        /// <summary>Para comparar nombres sin importar mayúsculas ni espacios sobrantes.</summary>
        private static string Clave(string s) => (s ?? "").Trim().ToUpper(CultureInfo.InvariantCulture);

        /// <summary>Todos los productos activos, con los mismos títulos que entiende la importación.</summary>
        public static Reporte Exportar()
        {
            var r = LectorProductos.NuevaPlanilla($"Exportado el {DateTime.Now:dd-MM-yyyy HH:mm}. Puede cambiar datos y volver a importarlo; el stock de los productos que ya existen no se modifica así.");
            using (var cn = Db.Abrir())
                foreach (var p in cn.Query<Producto>(string.Format(ProductoRepo.Select, "") + "WHERE p.ACTIVO ORDER BY p.NOMBRE COLLATE UNICODE_CI_AI", buffered: false))
                    r.Filas.Add(new object[] { p.CodigoBarras, p.Nombre, p.CategoriaNombre, p.ProveedorNombre, p.EsPeso ? "Kg" : "Unidad", p.Costo, p.PrecioVenta, p.AfectoIva ? "Sí" : "No", p.StockMinimo, p.Stock });
            return r;
        }
    }
}
