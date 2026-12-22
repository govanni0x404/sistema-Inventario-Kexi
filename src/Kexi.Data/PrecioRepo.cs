using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>Listas de precios, ofertas con fecha y cambios de precio por grupo.</summary>
    public static class PrecioRepo
    {
        private const string SinPermiso = "Su usuario no tiene permiso para poner ni cambiar precios.";

        private static void Exigir(IDbConnection cn, IDbTransaction tx)
        {
            if (Sesion.Usuario != null) AuditoriaRepo.Exigir(cn, tx, Sesion.Usuario.Id, Permisos.Precio, SinPermiso);
        }

        /// <summary>Completa PrecioLista y PrecioOferta de cada producto, según la lista (null = normal) y las ofertas de hoy.</summary>
        public static void Cargar(ICollection<Producto> productos, int? listaId)
        {
            if (productos.Count == 0) return;
            using (var cn = Db.Abrir())
                foreach (var grupo in productos.Select((p, i) => (p, i)).GroupBy(x => x.i / 500, x => x.p)) // Firebird acepta hasta 1.500 valores en un IN
                {
                    var ids = string.Join(",", grupo.Select(p => p.Id));
                    var ofertas = cn.Query<(int id, long precio)>("SELECT d.PRODUCTO_ID, MIN(d.PRECIO) FROM OFERTA_DETALLE d JOIN OFERTAS o ON o.ID = d.OFERTA_ID " +
                        $"WHERE d.PRODUCTO_ID IN ({ids}) AND o.ACTIVO AND CURRENT_DATE BETWEEN o.DESDE AND o.HASTA GROUP BY d.PRODUCTO_ID").ToDictionary(x => x.id, x => (long?)x.precio);
                    var fijos = !listaId.HasValue ? new Dictionary<int, long?>()
                        : cn.Query<(int id, long precio)>($"SELECT PRODUCTO_ID, PRECIO FROM LISTA_PRECIO_DETALLE WHERE LISTA_ID = @listaId AND PRODUCTO_ID IN ({ids})", new { listaId }).ToDictionary(x => x.id, x => (long?)x.precio);
                    foreach (var p in grupo)
                    {
                        p.PrecioOferta = ofertas.TryGetValue(p.Id, out var o) ? o : null;
                        p.PrecioLista = fijos.TryGetValue(p.Id, out var f) ? f : null;
                    }
                }
        }

        // ---------------------------------------------------------------- Listas

        private const string SelectLista = "SELECT l.ID, l.NOMBRE, l.PORCENTAJE, l.ACTIVO, (SELECT COUNT(*) FROM LISTA_PRECIO_DETALLE d WHERE d.LISTA_ID = l.ID) AS FIJOS FROM LISTAS_PRECIOS l ";

        public static List<ListaPrecios> Listas(bool incluirInactivas = false)
        {
            using (var cn = Db.Abrir()) return cn.Query<ListaPrecios>(SelectLista + (incluirInactivas ? "" : "WHERE l.ACTIVO ") + "ORDER BY l.NOMBRE").ToList();
        }

        public static void GuardarLista(ListaPrecios l, List<PrecioProducto> fijos)
        {
            l.Nombre = (l.Nombre ?? "").Trim();
            if (l.Nombre.Length == 0) throw new ValidacionException("Ingrese el nombre de la lista.");
            if (l.Nombre.Length > 60) throw new ValidacionException("El nombre no puede superar 60 caracteres.");
            if (l.Nombre.Equals("Normal", StringComparison.OrdinalIgnoreCase)) throw new ValidacionException("\"Normal\" es el precio de la ficha del producto. Use otro nombre.");
            if (l.Porcentaje <= -100 || l.Porcentaje > 1000) throw new ValidacionException("El porcentaje debe estar entre -99 y 1000.");
            int id = l.Id;
            Db.EnTransaccion((cn, tx) =>
            {
                l.Id = id;
                Exigir(cn, tx);
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM LISTAS_PRECIOS WHERE UPPER(NOMBRE) = UPPER(@Nombre) AND ID <> @Id", new { l.Nombre, l.Id }, tx) > 0)
                    throw new ValidacionException($"Ya existe la lista \"{l.Nombre}\".");
                var antes = id == 0 ? null : cn.QueryFirstOrDefault<ListaPrecios>(SelectLista + "WHERE l.ID = @id", new { id }, tx);
                if (id == 0) l.Id = cn.ExecuteScalar<int>("INSERT INTO LISTAS_PRECIOS (NOMBRE, PORCENTAJE) VALUES (@Nombre, @Porcentaje) RETURNING ID", new { l.Nombre, l.Porcentaje }, tx);
                else cn.Execute("UPDATE LISTAS_PRECIOS SET NOMBRE = @Nombre, PORCENTAJE = @Porcentaje WHERE ID = @Id", new { l.Nombre, l.Porcentaje, l.Id }, tx);
                int distintos = GuardarDetalle(cn, tx, "LISTA_PRECIO_DETALLE", "LISTA_ID", l.Id, fijos);
                var cambios = new Cambios { { "Nombre", antes?.Nombre, l.Nombre }, { "Porcentaje", antes == null ? null : antes.Porcentaje.ToString("0.##") + " %", l.Porcentaje.ToString("0.##") + " %" } };
                if (distintos > 0) cambios.Add("Precios propios", null, $"{distintos} distintos (quedan {fijos.Count})");
                if (cambios.Count > 0) AuditoriaRepo.Registrar(cn, tx, "LISTA_PRECIOS", l.Id, l.Nombre, cambios);
            });
        }

        public static void ActivarLista(int id, bool activo)
        {
            if (!activo)
                using (var cn = Db.Abrir())
                {
                    var caja = cn.QueryFirstOrDefault<string>("SELECT FIRST 1 NOMBRE FROM CAJAS WHERE LISTA_ID = @id AND ACTIVO", new { id });
                    if (caja != null) throw new ValidacionException($"La caja \"{caja}\" vende con esta lista. Primero cámbiela en Herramientas > Control de caja.");
                }
            Activar("LISTAS_PRECIOS", "LISTA_PRECIOS", id, activo);
        }

        /// <summary>Deja la lista de destino con los mismos precios que la de origen. Lo que tenía antes se reemplaza.</summary>
        /// <param name="origenId">null = el precio normal: cada producto queda con ese precio escrito en la lista.</param>
        /// <returns>Cuántos productos quedaron con precio propio.</returns>
        public static int CopiarLista(int? origenId, int destinoId)
        {
            if (origenId == destinoId) throw new ValidacionException("Elija dos listas distintas.");
            int n = 0;
            Db.EnTransaccion((cn, tx) =>
            {
                Exigir(cn, tx);
                var destino = cn.QueryFirstOrDefault<ListaPrecios>(SelectLista + "WHERE l.ID = @destinoId FOR UPDATE WITH LOCK", new { destinoId }, tx) ?? throw new ValidacionException("La lista ya no existe.");
                var origen = origenId == null ? new ListaPrecios { Nombre = "Normal" }
                    : cn.QueryFirstOrDefault<ListaPrecios>(SelectLista + "WHERE l.ID = @origenId", new { origenId }, tx) ?? throw new ValidacionException("La lista ya no existe.");
                cn.Execute("DELETE FROM LISTA_PRECIO_DETALLE WHERE LISTA_ID = @destinoId", new { destinoId }, tx);
                // El porcentaje también se copia: es el precio de los productos que no tienen uno propio
                cn.Execute("UPDATE LISTAS_PRECIOS SET PORCENTAJE = @Porcentaje WHERE ID = @destinoId", new { origen.Porcentaje, destinoId }, tx);
                n = origenId == null
                    ? cn.Execute("INSERT INTO LISTA_PRECIO_DETALLE (LISTA_ID, PRODUCTO_ID, PRECIO) SELECT CAST(@destinoId AS INTEGER), ID, PRECIO_VENTA FROM PRODUCTOS WHERE ACTIVO AND PRECIO_VENTA > 0", new { destinoId }, tx)
                    : cn.Execute("INSERT INTO LISTA_PRECIO_DETALLE (LISTA_ID, PRODUCTO_ID, PRECIO) SELECT CAST(@destinoId AS INTEGER), PRODUCTO_ID, PRECIO FROM LISTA_PRECIO_DETALLE WHERE LISTA_ID = @origenId", new { destinoId, origenId }, tx);
                AuditoriaRepo.Registrar(cn, tx, "LISTA_PRECIOS", destinoId, destino.Nombre, new Cambios
                {
                    { "Precios copiados de", null, origen.Nombre }, { "Porcentaje", destino.Porcentaje.ToString("0.##") + " %", origen.Porcentaje.ToString("0.##") + " %" },
                    { "Precios propios", destino.Fijos.ToString(), n.ToString() }
                });
            });
            return n;
        }

        public static List<PrecioProducto> DetalleLista(int listaId) => Detalle("LISTA_PRECIO_DETALLE", "LISTA_ID", listaId);

        // ---------------------------------------------------------------- Ofertas

        private const string SelectOferta = "SELECT o.ID, o.NOMBRE, o.DESDE, o.HASTA, o.ACTIVO, (SELECT COUNT(*) FROM OFERTA_DETALLE d WHERE d.OFERTA_ID = o.ID) AS PRODUCTOS FROM OFERTAS o ";

        public static List<Oferta> Ofertas(bool incluirPasadas = false)
        {
            using (var cn = Db.Abrir()) return cn.Query<Oferta>(SelectOferta + (incluirPasadas ? "" : "WHERE o.ACTIVO AND o.HASTA >= CURRENT_DATE ") + "ORDER BY o.DESDE DESC, o.ID DESC").ToList();
        }

        public static void GuardarOferta(Oferta o, List<PrecioProducto> productos)
        {
            o.Nombre = (o.Nombre ?? "").Trim();
            if (o.Nombre.Length == 0) throw new ValidacionException("Ingrese un nombre para la oferta.");
            if (o.Nombre.Length > 80) throw new ValidacionException("El nombre no puede superar 80 caracteres.");
            if (o.Hasta.Date < o.Desde.Date) throw new ValidacionException("La oferta debe terminar el mismo día que empieza, o después.");
            if (productos.Count == 0) throw new ValidacionException("Agregue al menos un producto a la oferta.");
            int id = o.Id;
            Db.EnTransaccion((cn, tx) =>
            {
                o.Id = id;
                Exigir(cn, tx);
                var antes = id == 0 ? null : cn.QueryFirstOrDefault<Oferta>(SelectOferta + "WHERE o.ID = @id", new { id }, tx);
                var prm = new { o.Id, o.Nombre, Desde = o.Desde.Date, Hasta = o.Hasta.Date };
                if (id == 0) o.Id = cn.ExecuteScalar<int>("INSERT INTO OFERTAS (NOMBRE, DESDE, HASTA) VALUES (@Nombre, @Desde, @Hasta) RETURNING ID", prm, tx);
                else cn.Execute("UPDATE OFERTAS SET NOMBRE = @Nombre, DESDE = @Desde, HASTA = @Hasta WHERE ID = @Id", prm, tx);
                int distintos = GuardarDetalle(cn, tx, "OFERTA_DETALLE", "OFERTA_ID", o.Id, productos);
                var cambios = new Cambios
                {
                    { "Nombre", antes?.Nombre, o.Nombre }, { "Desde", antes?.Desde.ToString("dd-MM-yyyy"), o.Desde.ToString("dd-MM-yyyy") }, { "Hasta", antes?.Hasta.ToString("dd-MM-yyyy"), o.Hasta.ToString("dd-MM-yyyy") }
                };
                if (distintos > 0) cambios.Add("Productos", null, $"{distintos} distintos (quedan {productos.Count})");
                if (cambios.Count > 0) AuditoriaRepo.Registrar(cn, tx, "OFERTA", o.Id, o.Nombre, cambios);
            });
        }

        public static void ActivarOferta(int id, bool activo) => Activar("OFERTAS", "OFERTA", id, activo);

        public static List<PrecioProducto> DetalleOferta(int ofertaId) => Detalle("OFERTA_DETALLE", "OFERTA_ID", ofertaId);

        // ---------------------------------------------------------------- Comunes a listas y ofertas

        private static List<PrecioProducto> Detalle(string tabla, string columna, int id)
        {
            using (var cn = Db.Abrir())
                return cn.Query<PrecioProducto>($"SELECT d.PRODUCTO_ID, cp.CODIGO_BARRAS, p.NOMBRE, p.PRECIO_VENTA AS NORMAL, d.PRECIO FROM {tabla} d JOIN PRODUCTOS p ON p.ID = d.PRODUCTO_ID " +
                    $"LEFT JOIN PRODUCTO_CODIGOS cp ON cp.PRODUCTO_ID = p.ID AND cp.ES_PRINCIPAL WHERE d.{columna} = @id ORDER BY p.NOMBRE COLLATE UNICODE_CI_AI", new { id }).ToList();
        }

        /// <summary>Guarda solo lo que cambió. Devuelve cuántos productos se agregaron, cambiaron o quitaron.</summary>
        private static int GuardarDetalle(IDbConnection cn, IDbTransaction tx, string tabla, string columna, int id, List<PrecioProducto> nuevos)
        {
            var malo = nuevos.FirstOrDefault(p => p.Precio <= 0 || p.Precio > 999_999_999);
            if (malo != null) throw new ValidacionException($"Ingrese el precio de \"{malo.Nombre}\".");
            if (nuevos.GroupBy(p => p.ProductoId).Any(g => g.Count() > 1)) throw new ValidacionException("Hay un producto repetido en la lista.");
            var antes = cn.Query<(int producto, long precio)>($"SELECT PRODUCTO_ID, PRECIO FROM {tabla} WHERE {columna} = @id", new { id }, tx).ToDictionary(x => x.producto, x => x.precio);
            var quitar = antes.Keys.Except(nuevos.Select(p => p.ProductoId)).Select(producto => new { id, producto }).ToList();
            var poner = nuevos.Where(p => !antes.TryGetValue(p.ProductoId, out var a) || a != p.Precio).Select(p => new { id, producto = p.ProductoId, precio = p.Precio }).ToList();
            if (quitar.Count > 0) cn.Execute($"DELETE FROM {tabla} WHERE {columna} = @id AND PRODUCTO_ID = @producto", quitar, tx);
            if (poner.Count > 0) cn.Execute($"UPDATE OR INSERT INTO {tabla} ({columna}, PRODUCTO_ID, PRECIO) VALUES (@id, @producto, @precio) MATCHING ({columna}, PRODUCTO_ID)", poner, tx);
            return quitar.Count + poner.Count;
        }

        private static void Activar(string tabla, string accion, int id, bool activo)
        {
            Db.EnTransaccion((cn, tx) =>
            {
                Exigir(cn, tx);
                if (cn.Execute($"UPDATE {tabla} SET ACTIVO = @activo WHERE ID = @id AND ACTIVO <> @activo", new { activo, id }, tx) == 0) return;
                var nombre = cn.ExecuteScalar<string>($"SELECT NOMBRE FROM {tabla} WHERE ID = @id", new { id }, tx);
                AuditoriaRepo.Registrar(cn, tx, accion, id, nombre, new Cambios { { "Estado", activo ? "Inactiva" : "Activa", activo ? "Activa" : "Inactiva" } });
            });
        }

        // ---------------------------------------------------------------- Cambio por grupo

        /// <summary>Cómo quedarían los precios normales con ese porcentaje. No guarda nada.</summary>
        public static List<CambioPrecio> Simular(int? categoriaId, int? proveedorId, decimal porcentaje)
        {
            using (var cn = Db.Abrir())
            {
                var r = cn.Query<CambioPrecio>("SELECT p.ID AS PRODUCTO_ID, p.NOMBRE, p.COSTO, p.PRECIO_VENTA AS ANTES FROM PRODUCTOS p WHERE p.ACTIVO AND p.PRECIO_VENTA > 0 " +
                    (categoriaId.HasValue ? "AND p.CATEGORIA_ID = @categoriaId " : "") + (proveedorId.HasValue ? "AND p.PROVEEDOR_ID = @proveedorId " : "") +
                    "ORDER BY p.NOMBRE COLLATE UNICODE_CI_AI", new { categoriaId, proveedorId }).ToList();
                foreach (var c in r) c.Despues = Precios.Aplicar(c.Antes, porcentaje);
                return r;
            }
        }

        /// <summary>Guarda los precios simulados y sube igual los precios de sus packs. Todo o nada; cada producto queda en su historial.</summary>
        public static int CambiarPrecios(List<CambioPrecio> cambios, decimal porcentaje)
        {
            var lista = cambios.Where(c => c.Antes != c.Despues).OrderBy(c => c.ProductoId).ToList();
            if (porcentaje == 0 || lista.Count == 0) throw new ValidacionException("No hay precios que cambiar.");
            if (lista.Any(c => c.Despues <= 0 || c.Despues > 999_999_999)) throw new ValidacionException("Hay precios que quedarían fuera de rango. Revise el porcentaje.");
            Db.EnTransaccion((cn, tx) =>
            {
                Exigir(cn, tx);
                int equipo = AuditoriaRepo.EquipoId(cn, tx);
                var usuario = Sesion.Usuario == null ? "NULL" : Sesion.Usuario.Id.ToString();
                // Por bloques: Firebird hace todo de una vez y miles de productos tardan pocos segundos
                foreach (var bloque in lista.Select((c, i) => (c, i)).GroupBy(x => x.i / 80, x => x.c))
                {
                    var ids = string.Join(",", bloque.Select(c => c.ProductoId));
                    var actuales = cn.Query<(int id, long precio)>($"SELECT ID, PRECIO_VENTA FROM PRODUCTOS WHERE ID IN ({ids}) ORDER BY ID FOR UPDATE WITH LOCK", transaction: tx).ToDictionary(x => x.id, x => x.precio);
                    var packs = cn.Query<ProductoCodigo>($"SELECT ID, PRODUCTO_ID, CODIGO_BARRAS, FACTOR, PRECIO_PACK FROM PRODUCTO_CODIGOS WHERE PRODUCTO_ID IN ({ids}) AND NOT ES_PRINCIPAL ORDER BY FACTOR, ID", transaction: tx).ToLookup(c => c.ProductoId);
                    var sql = new StringBuilder();
                    int tablas = 0; // Firebird acepta hasta 256 usos de tablas por bloque
                    void Ejecutar()
                    {
                        if (sql.Length == 0) return;
                        using (var cmd = cn.CreateCommand()) // sin Dapper: aquí ":A" no es un parámetro
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = "EXECUTE BLOCK AS DECLARE A INTEGER; BEGIN\n" + sql + "END";
                            cmd.ExecuteNonQuery();
                        }
                        sql.Clear();
                        tablas = 0;
                    }
                    foreach (var c in bloque)
                    {
                        if (!actuales.TryGetValue(c.ProductoId, out var precio) || precio != c.Antes)
                            throw new ValidacionException($"Alguien cambió el precio de \"{c.Nombre}\" mientras tanto. Revise la lista de nuevo.");
                        var suyos = packs[c.ProductoId].ToList();
                        int usa = 5 + suyos.Count;
                        if (tablas + usa > 200) Ejecutar();
                        tablas += usa;
                        sql.Append($"UPDATE PRODUCTOS SET PRECIO_VENTA = {c.Despues}, ACTUALIZADO_EN = CURRENT_TIMESTAMP WHERE ID = {c.ProductoId};\n");
                        sql.Append($"INSERT INTO AUDITORIA (ACCION, USUARIO_ID, EQUIPO_ID, ENTIDAD_ID, DESCRIPCION) VALUES ('PRECIO_CATEGORIA', {usuario}, {equipo}, {c.ProductoId}, (SELECT NOMBRE FROM PRODUCTOS WHERE ID = {c.ProductoId})) RETURNING ID INTO :A;\n");
                        sql.Append($"INSERT INTO AUDITORIA_CAMBIOS (AUDITORIA_ID, CAMPO, ANTES, DESPUES) VALUES (:A, 'Precio', '{Clp.Formatear(c.Antes)}', '{Clp.Formatear(c.Despues)}');\n");
                        if (!suyos.Any(p => p.PrecioPack > 0)) continue;
                        var textoAntes = ProductoRepo.TextoPacks(suyos);
                        foreach (var p in suyos.Where(p => p.PrecioPack > 0))
                        {
                            p.PrecioPack = Precios.Aplicar(p.PrecioPack.Value, porcentaje);
                            sql.Append($"UPDATE PRODUCTO_CODIGOS SET PRECIO_PACK = {p.PrecioPack} WHERE ID = {p.Id};\n");
                        }
                        foreach (var (campo, antes, despues) in new Cambios { { "Packs", textoAntes, ProductoRepo.TextoPacks(suyos) } })
                            sql.Append($"INSERT INTO AUDITORIA_CAMBIOS (AUDITORIA_ID, CAMPO, ANTES, DESPUES) VALUES (:A, '{campo}', '{antes.Replace("'", "''")}', '{despues.Replace("'", "''")}');\n");
                    }
                    Ejecutar();
                }
            });
            return lista.Count;
        }

        /// <summary>Cambios del precio normal de un producto, del más nuevo al más antiguo.</summary>
        public static List<HistorialPrecio> Historial(int productoId)
        {
            using (var cn = Db.Abrir())
                return cn.Query<HistorialPrecio>("SELECT FIRST 200 a.FECHA, u.NOMBRE AS QUIEN, c.ANTES, c.DESPUES FROM AUDITORIA a JOIN AUDITORIA_CAMBIOS c ON c.AUDITORIA_ID = a.ID AND c.CAMPO = 'Precio' " +
                    "LEFT JOIN USUARIOS u ON u.ID = a.USUARIO_ID WHERE a.ENTIDAD_ID = @productoId AND a.ACCION IN ('PRODUCTO_NUEVO', 'PRODUCTO_EDITA', 'PRECIO_CATEGORIA') ORDER BY a.FECHA DESC, a.ID DESC", new { productoId }).ToList();
        }
    }
}
