using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    public static class ProductoRepo
    {
        internal const string StockTotal = "COALESCE((SELECT SUM(k.CANTIDAD) FROM STOCKS k WHERE k.PRODUCTO_ID = p.ID), 0)";

        /// <summary>La consulta de productos con el stock de una sola bodega (null = todas).</summary>
        private static string SelectDe(int? bodegaId, string primeros = "") => string.Format(bodegaId == null ? Select
            : Select.Replace("k.PRODUCTO_ID = p.ID)", $"k.PRODUCTO_ID = p.ID AND k.BODEGA_ID = {bodegaId})"), primeros);

        internal const string Select =
            "SELECT {0} p.ID, cp.CODIGO_BARRAS, p.NOMBRE, p.CATEGORIA_ID, p.PROVEEDOR_ID, p.TIPO_VENTA, p.COSTO, p.PRECIO_VENTA, " +
            "p.AFECTO_IVA, " + StockTotal + " AS STOCK, p.STOCK_MINIMO, p.BOTON_VENTA, p.CONTROLA_VENCIMIENTO, p.ACTIVO, c.NOMBRE AS CATEGORIA_NOMBRE, pr.NOMBRE AS PROVEEDOR_NOMBRE " +
            "FROM PRODUCTOS p LEFT JOIN CATEGORIAS c ON c.ID = p.CATEGORIA_ID LEFT JOIN PROVEEDORES pr ON pr.ID = p.PROVEEDOR_ID " +
            "LEFT JOIN PRODUCTO_CODIGOS cp ON cp.PRODUCTO_ID = p.ID AND cp.ES_PRINCIPAL ";

        /// <summary>
        /// Busca por código de barras exacto (principal o de pack), o por palabras del nombre
        /// (ej: "leche ent" encuentra "Leche Entera 1L"), sin importar tildes ni mayúsculas. Devuelve como máximo <paramref name="max"/> filas.
        /// </summary>
        public static List<Producto> Buscar(string texto, bool incluirInactivos = false, int? categoriaId = null, int max = 300, bool soloStockBajo = false, int? bodegaId = null)
        {
            // Primero se eligen y ordenan solo los ID; categoría, proveedor y código se buscan nada más que para las filas que se
            // muestran. Con 10.000 productos tarda cerca de un tercio menos que ordenar todo junto.
            var sql = new StringBuilder($"SELECT FIRST {Math.Max(1, max)} p.ID FROM PRODUCTOS p WHERE 1=1 ");
            var prm = new DynamicParameters();
            if (!incluirInactivos) sql.Append("AND p.ACTIVO ");
            if (soloStockBajo) sql.Append("AND p.STOCK_MINIMO > 0 AND " + StockTotal + " <= p.STOCK_MINIMO ");
            if (categoriaId.HasValue) { sql.Append("AND p.CATEGORIA_ID = @cat "); prm.Add("cat", categoriaId.Value); }

            var t = (texto ?? "").Trim();
            if (t.Length > 0)
            {
                // Firebird rechaza parámetros más largos que la columna: se recorta para no fallar
                if (t.Length > 150) t = t.Substring(0, 150);
                var palabras = t.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Take(5).ToArray();
                var condNombre = string.Join(" AND ", palabras.Select((w, i) => $"p.NOMBRE COLLATE UNICODE_CI_AI CONTAINING @w{i}"));
                for (int i = 0; i < palabras.Length; i++) prm.Add($"w{i}", palabras[i]);
                sql.Append("AND (");
                if (t.Length <= 30)
                {
                    prm.Add("tb", t);
                    sql.Append("EXISTS (SELECT 1 FROM PRODUCTO_CODIGOS pc WHERE pc.PRODUCTO_ID = p.ID AND pc.CODIGO_BARRAS = @tb) OR ");
                }
                sql.Append($"({condNombre})) ");
            }
            const string orden = "ORDER BY p.NOMBRE COLLATE UNICODE_CI_AI, p.ID";
            sql.Append(orden);
            var completa = SelectDe(bodegaId).Replace("FROM PRODUCTOS p ", $"FROM ({sql}) s JOIN PRODUCTOS p ON p.ID = s.ID ") + orden;

            using (var cn = Db.Abrir())
                return cn.Query<Producto>(completa, prm).ToList();
        }

        /// <summary>Productos que se muestran como botón en el punto de venta.</summary>
        public static List<Producto> Botones(int max = 40)
        {
            using (var cn = Db.Abrir())
                return cn.Query<Producto>(string.Format(Select, $"FIRST {Math.Max(1, max)}") +
                    "WHERE p.BOTON_VENTA AND p.ACTIVO ORDER BY p.NOMBRE COLLATE UNICODE_CI_AI, p.ID").ToList();
        }

        public static int ContarStockBajo()
        {
            using (var cn = Db.Abrir())
                return cn.ExecuteScalar<int>("SELECT COUNT(*) FROM PRODUCTOS p WHERE p.ACTIVO AND p.STOCK_MINIMO > 0 AND " + StockTotal + " <= p.STOCK_MINIMO");
        }

        /// <summary>
        /// Producto activo que tiene exactamente ese código de barras (o null).
        /// <paramref name="factor"/>: unidades que representa el código (1 = unidad, 6 = pack de 6).
        /// </summary>
        public static Producto BuscarPorCodigo(string codigo, out decimal factor, int? bodegaId = null)
        {
            var p = BuscarPorCodigo(codigo, out ProductoCodigo c, bodegaId);
            factor = c?.Factor ?? 1;
            return p;
        }

        /// <summary>Igual, pero entrega el código completo (con el precio y la descripción del pack).</summary>
        public static Producto BuscarPorCodigo(string codigo, out ProductoCodigo c, int? bodegaId = null)
        {
            c = null;
            codigo = (codigo ?? "").Trim();
            if (codigo.Length == 0 || codigo.Length > 30) return null;
            using (var cn = Db.Abrir())
            {
                c = cn.QueryFirstOrDefault<ProductoCodigo>(
                    "SELECT PRODUCTO_ID, CODIGO_BARRAS, FACTOR, PRECIO_PACK, DESCRIPCION FROM PRODUCTO_CODIGOS WHERE CODIGO_BARRAS = @codigo", new { codigo });
                if (c == null) return null;
                var id = c.ProductoId;
                return cn.QueryFirstOrDefault<Producto>(SelectDe(bodegaId) + "WHERE p.ID = @id AND p.ACTIVO", new { id });
            }
        }

        public static Producto Obtener(int id, int? bodegaId = null)
        {
            using (var cn = Db.Abrir()) return Completo(cn, null, id, bodegaId);
        }

        private static Producto Completo(IDbConnection cn, IDbTransaction tx, int id, int? bodegaId = null)
        {
            var p = cn.QueryFirstOrDefault<Producto>(SelectDe(bodegaId) + "WHERE p.ID = @id", new { id }, tx);
            if (p != null)
                p.Codigos = cn.Query<ProductoCodigo>(
                    "SELECT ID, PRODUCTO_ID, CODIGO_BARRAS, FACTOR, PRECIO_PACK, DESCRIPCION FROM PRODUCTO_CODIGOS " +
                    "WHERE PRODUCTO_ID = @id AND NOT ES_PRINCIPAL ORDER BY FACTOR, ID", new { id }, tx).ToList();
            return p;
        }

        internal static Cambios Comparar(Producto a, Producto b)
        {
            string SiNo(bool x) => x ? "Sí" : "No";
            return new Cambios
            {
                { "Nombre", a.Nombre, b.Nombre }, { "Código de barras", a.CodigoBarras, b.CodigoBarras },
                { "Precio", Clp.Formatear(a.PrecioVenta), Clp.Formatear(b.PrecioVenta) }, { "Costo", Clp.Formatear(a.Costo), Clp.Formatear(b.Costo) },
                { "Categoría", a.CategoriaNombre, b.CategoriaNombre }, { "Proveedor", a.ProveedorNombre, b.ProveedorNombre },
                { "Se vende", a.EsPeso ? "Por kilo" : "Por unidad", b.EsPeso ? "Por kilo" : "Por unidad" }, { "Afecto a IVA", SiNo(a.AfectoIva), SiNo(b.AfectoIva) },
                { "Stock mínimo", a.StockMinimo.ToString("0.###"), b.StockMinimo.ToString("0.###") }, { "Botón de venta", SiNo(a.BotonVenta), SiNo(b.BotonVenta) },
                { "Tiene vencimiento", SiNo(a.ControlaVencimiento), SiNo(b.ControlaVencimiento) },
                { "Packs", TextoPacks(a), TextoPacks(b) }
            };
        }

        private static string TextoPacks(Producto p) => TextoPacks(p.Codigos ?? new List<ProductoCodigo>());

        internal static string TextoPacks(IEnumerable<ProductoCodigo> codigos) => string.Join(", ", codigos.OrderBy(c => c.CodigoBarras, StringComparer.Ordinal)
            .Select(c => $"{c.CodigoBarras} x{c.Factor:0.###}" + (c.PrecioPack.HasValue ? " a " + Clp.Formatear(c.PrecioPack.Value) : "")));

        public static void Guardar(Producto p)
        {
            Validar(p);
            int id = p.Id;
            var codigoBarras = p.CodigoBarras;
            bool guardado = false;
            try
            {
                Db.EnTransaccion((cn, tx) =>
                {
                    // Si hubo que repetir, partir de los datos originales
                    p.Id = id;
                    p.CodigoBarras = codigoBarras;
                    foreach (var codigo in p.Codigos.Select(c => c.CodigoBarras).Concat(new[] { p.CodigoBarras }).Where(c => c.Length > 0))
                    {
                        var otro = cn.QueryFirstOrDefault<string>(
                            "SELECT FIRST 1 pr.NOMBRE FROM PRODUCTO_CODIGOS pc JOIN PRODUCTOS pr ON pr.ID = pc.PRODUCTO_ID " +
                            "WHERE pc.CODIGO_BARRAS = @cb AND pc.PRODUCTO_ID <> @id", new { cb = codigo, id = p.Id }, tx);
                        if (otro != null)
                            throw new ValidacionException($"El código de barras {codigo} ya pertenece a \"{otro}\".");
                    }

                    var antes = p.Id == 0 ? null : Completo(cn, tx, p.Id);
                    if (p.Id != 0 && antes == null) throw new ValidacionException("El producto ya no existe.");
                    if ((antes == null ? p.PrecioVenta > 0 : antes.PrecioVenta != p.PrecioVenta || TextoPacks(antes) != TextoPacks(p)) && Sesion.Usuario != null)
                        AuditoriaRepo.Exigir(cn, tx, Sesion.Usuario.Id, Permisos.Precio, "Su usuario no tiene permiso para poner ni cambiar precios.");

                    if (p.Id == 0)
                    {
                        p.Id = cn.ExecuteScalar<int>(
                            "INSERT INTO PRODUCTOS (NOMBRE, CATEGORIA_ID, PROVEEDOR_ID, TIPO_VENTA, COSTO, PRECIO_VENTA, AFECTO_IVA, STOCK_MINIMO, BOTON_VENTA, CONTROLA_VENCIMIENTO, ACTIVO) " +
                            "VALUES (@Nombre, @CategoriaId, @ProveedorId, @TipoVenta, @Costo, @PrecioVenta, @AfectoIva, @StockMinimo, @BotonVenta, @ControlaVencimiento, @Activo) RETURNING ID",
                            p, tx);
                    }
                    else
                    {
                        cn.Execute(
                            "UPDATE PRODUCTOS SET NOMBRE = @Nombre, CATEGORIA_ID = @CategoriaId, PROVEEDOR_ID = @ProveedorId, " +
                            "TIPO_VENTA = @TipoVenta, COSTO = @Costo, PRECIO_VENTA = @PrecioVenta, AFECTO_IVA = @AfectoIva, " +
                            "STOCK_MINIMO = @StockMinimo, BOTON_VENTA = @BotonVenta, CONTROLA_VENCIMIENTO = @ControlaVencimiento, ACTIVO = @Activo, ACTUALIZADO_EN = CURRENT_TIMESTAMP WHERE ID = @Id", p, tx);
                        cn.Execute("DELETE FROM PRODUCTO_CODIGOS WHERE PRODUCTO_ID = @Id", p, tx);
                    }

                    // El código automático se arma con el ID, por eso se genera después de insertar
                    if (p.CodigoBarras.Length == 0)
                        p.CodigoBarras = GenerarCodigoLibre(cn, tx, p.Id, p.Codigos.Select(c => c.CodigoBarras));
                    InsertarPrincipal(cn, tx, p.Id, p.CodigoBarras);

                    foreach (var c in p.Codigos)
                    {
                        c.ProductoId = p.Id;
                        c.Id = cn.ExecuteScalar<int>(
                            "INSERT INTO PRODUCTO_CODIGOS (PRODUCTO_ID, CODIGO_BARRAS, FACTOR, PRECIO_PACK, DESCRIPCION) " +
                            "VALUES (@ProductoId, @CodigoBarras, @Factor, @PrecioPack, @Descripcion) RETURNING ID", c, tx);
                    }
                    var cambios = antes == null ? null : Comparar(antes, Completo(cn, tx, p.Id));
                    if (antes == null) AuditoriaRepo.Registrar(cn, tx, "PRODUCTO_NUEVO", p.Id, p.Nombre, new Cambios { { "Precio", null, Clp.Formatear(p.PrecioVenta) } });
                    else if (cambios.Count > 0) AuditoriaRepo.Registrar(cn, tx, "PRODUCTO_EDITA", p.Id, p.Nombre, cambios);
                });
                guardado = true;
            }
            finally
            {
                if (!guardado) { p.Id = id; p.CodigoBarras = codigoBarras; }
            }
        }

        /// <summary>Genera un código principal a los productos que no lo tienen (creados con versiones anteriores).</summary>
        internal static int CompletarCodigosPrincipales(IDbConnection cn)
        {
            using (var tx = cn.BeginTransaction())
            {
                var ids = cn.Query<int>(
                    "SELECT p.ID FROM PRODUCTOS p WHERE NOT EXISTS " +
                    "(SELECT 1 FROM PRODUCTO_CODIGOS pc WHERE pc.PRODUCTO_ID = p.ID AND pc.ES_PRINCIPAL)", transaction: tx).ToList();
                foreach (var id in ids)
                    InsertarPrincipal(cn, tx, id, GenerarCodigoLibre(cn, tx, id, Enumerable.Empty<string>()));
                tx.Commit();
                return ids.Count;
            }
        }

        internal static void InsertarPrincipal(IDbConnection cn, IDbTransaction tx, int productoId, string codigo)
        {
            cn.Execute("INSERT INTO PRODUCTO_CODIGOS (PRODUCTO_ID, CODIGO_BARRAS, FACTOR, ES_PRINCIPAL) VALUES (@productoId, @codigo, 1, TRUE)",
                new { productoId, codigo }, tx);
        }

        /// <summary>EAN-13 interno según el ID. Si alguien ya ingresó ese número a mano, prueba con el prefijo siguiente.</summary>
        internal static string GenerarCodigoLibre(IDbConnection cn, IDbTransaction tx, int productoId, IEnumerable<string> usados)
        {
            var enUso = new HashSet<string>(usados);
            for (int prefijo = 20; prefijo <= 29; prefijo++)
            {
                var codigo = Ean13.Generar(productoId, prefijo);
                if (!enUso.Contains(codigo) &&
                    cn.ExecuteScalar<int>("SELECT COUNT(*) FROM PRODUCTO_CODIGOS WHERE CODIGO_BARRAS = @codigo", new { codigo }, tx) == 0)
                    return codigo;
            }
            throw new ValidacionException("No se pudo generar un código de barras automático. Ingrese uno a mano.");
        }

        public static void CambiarActivo(int id, bool activo)
        {
            Db.EnTransaccion((cn, tx) =>
            {
                if (cn.Execute("UPDATE PRODUCTOS SET ACTIVO = @a, ACTUALIZADO_EN = CURRENT_TIMESTAMP WHERE ID = @id AND ACTIVO <> @a", new { a = activo, id }, tx) == 0) return;
                var nombre = cn.QueryFirstOrDefault<string>("SELECT NOMBRE FROM PRODUCTOS WHERE ID = @id", new { id }, tx);
                AuditoriaRepo.Registrar(cn, tx, activo ? "PRODUCTO_ACTIVA" : "PRODUCTO_DESACTIVA", id, nombre);
            });
        }

        private static void Validar(Producto p)
        {
            p.Nombre = (p.Nombre ?? "").Trim();
            p.CodigoBarras = (p.CodigoBarras ?? "").Trim();
            if (p.Nombre.Length == 0) throw new ValidacionException("Ingrese el nombre del producto.");
            if (p.Nombre.Length > 150) throw new ValidacionException("El nombre no puede superar 150 caracteres.");
            if (p.CodigoBarras.Length > 30) throw new ValidacionException("El código de barras no puede superar 30 caracteres.");
            if (p.TipoVenta != TiposVenta.Unidad && p.TipoVenta != TiposVenta.Peso) throw new ValidacionException("Tipo de venta no válido.");
            if (p.PrecioVenta < 0 || p.Costo < 0) throw new ValidacionException("El precio y el costo no pueden ser negativos.");
            if (p.StockMinimo < 0) throw new ValidacionException("El stock mínimo no puede ser negativo.");

            p.Codigos = p.Codigos ?? new List<ProductoCodigo>();
            foreach (var c in p.Codigos)
            {
                c.CodigoBarras = (c.CodigoBarras ?? "").Trim();
                c.Descripcion = string.IsNullOrWhiteSpace(c.Descripcion) ? null : c.Descripcion.Trim();
                if (c.CodigoBarras.Length == 0) throw new ValidacionException("Hay un código de barras vacío.");
                if (c.CodigoBarras.Length > 30) throw new ValidacionException($"El código de barras {c.CodigoBarras} es demasiado largo.");
                if (c.Factor <= 0) throw new ValidacionException($"La cantidad del código {c.CodigoBarras} debe ser mayor que 0.");
                if (c.PrecioPack.HasValue && c.PrecioPack < 0) throw new ValidacionException("El precio del pack no puede ser negativo.");
            }
            var repetido = p.Codigos.Select(c => c.CodigoBarras).Concat(new[] { p.CodigoBarras })
                .GroupBy(c => c).FirstOrDefault(g => g.Count() > 1);
            if (repetido != null) throw new ValidacionException($"El código de barras {repetido.Key} está repetido.");
        }
    }
}
