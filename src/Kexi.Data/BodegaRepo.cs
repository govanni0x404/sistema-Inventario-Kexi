using System.Collections.Generic;
using System.Data;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>Cantidad de cada producto en cada bodega. Se mueve solo en la misma transacción que el documento que lo explica.</summary>
    internal static class StockRepo
    {
        public static decimal Hay(IDbConnection cn, IDbTransaction tx, int productoId, int bodegaId) =>
            cn.QueryFirstOrDefault<decimal?>("SELECT CANTIDAD FROM STOCKS WHERE PRODUCTO_ID = @productoId AND BODEGA_ID = @bodegaId", new { productoId, bodegaId }, tx) ?? 0;

        /// <summary>Suma (o resta) stock. Antes hay que tener bloqueada la fila del producto.</summary>
        public static void Mover(IDbConnection cn, IDbTransaction tx, int productoId, int bodegaId, decimal cantidad)
        {
            if (cantidad == 0) return;
            if (cn.Execute("UPDATE STOCKS SET CANTIDAD = CANTIDAD + @cantidad WHERE PRODUCTO_ID = @productoId AND BODEGA_ID = @bodegaId", new { cantidad, productoId, bodegaId }, tx) == 0)
                cn.Execute("INSERT INTO STOCKS (PRODUCTO_ID, BODEGA_ID, CANTIDAD) VALUES (@productoId, @bodegaId, @cantidad)", new { productoId, bodegaId, cantidad }, tx);
        }

        /// <summary>Bloquea el producto hasta terminar: nadie más puede mover su stock. null si no existe.</summary>
        public static Producto Bloquear(IDbConnection cn, IDbTransaction tx, int productoId) =>
            cn.QueryFirstOrDefault<Producto>("SELECT ID, NOMBRE, TIPO_VENTA, COSTO, PRECIO_VENTA, AFECTO_IVA, ACTIVO FROM PRODUCTOS WHERE ID = @productoId FOR UPDATE WITH LOCK", new { productoId }, tx);
    }

    public static class BodegaRepo
    {
        private const string Select = "SELECT b.ID, b.NOMBRE, b.ES_PRINCIPAL, b.ACTIVO, " +
            "(SELECT CAST(LIST(e.NOMBRE, ', ') AS VARCHAR(500)) FROM EQUIPOS e WHERE e.BODEGA_ID = b.ID) AS EQUIPOS FROM BODEGAS b ";

        public static List<Bodega> Listar(bool incluirInactivas = false)
        {
            using (var cn = Db.Abrir())
                return cn.Query<Bodega>(Select + (incluirInactivas ? "" : "WHERE b.ACTIVO ") + "ORDER BY b.ES_PRINCIPAL DESC, b.NOMBRE").ToList();
        }

        /// <summary>Bodega de la que vende este equipo.</summary>
        public static Bodega DeEsteEquipo()
        {
            using (var cn = Db.Abrir())
                return cn.QueryFirst<Bodega>(Select + "WHERE b.ID = " + IdDeEquipo, new { equipo = Equipo });
        }

        private const string IdDeEquipo = "COALESCE((SELECT e.BODEGA_ID FROM EQUIPOS e WHERE e.NOMBRE = @equipo), (SELECT p.ID FROM BODEGAS p WHERE p.ES_PRINCIPAL))";
        private static string Equipo
        {
            get
            {
                var n = (ConfigEquipo.Actual?.NombreEquipo ?? "").Trim();
                return n.Length > 60 ? n.Substring(0, 60) : n;
            }
        }

        internal static int IdDeEsteEquipo(IDbConnection cn, IDbTransaction tx) =>
            cn.ExecuteScalar<int>($"SELECT {IdDeEquipo} FROM RDB$DATABASE", new { equipo = Equipo }, tx);

        /// <summary>Bodega de la que vende esta caja: la suya, o la del equipo si no tiene una propia.</summary>
        public static int DeCaja(int sesionId)
        {
            using (var cn = Db.Abrir()) return IdDeCaja(cn, null, sesionId);
        }

        internal static int IdDeCaja(IDbConnection cn, IDbTransaction tx, int sesionId) =>
            cn.ExecuteScalar<int>("SELECT COALESCE(k.BODEGA_ID, e.BODEGA_ID, (SELECT p.ID FROM BODEGAS p WHERE p.ES_PRINCIPAL)) FROM SESIONES_CAJA s JOIN CAJAS k ON k.ID = s.CAJA_ID JOIN EQUIPOS e ON e.ID = s.EQUIPO_ID WHERE s.ID = @sesionId", new { sesionId }, tx);

        /// <summary>Para los mensajes: " en Local 2", o vacío si el negocio tiene una sola bodega.</summary>
        internal static string Donde(IDbConnection cn, IDbTransaction tx, int bodegaId) =>
            cn.ExecuteScalar<int>("SELECT COUNT(*) FROM BODEGAS WHERE ACTIVO", transaction: tx) < 2 ? ""
                : " en " + cn.ExecuteScalar<string>("SELECT NOMBRE FROM BODEGAS WHERE ID = @bodegaId", new { bodegaId }, tx);

        internal static void ExigirActiva(IDbConnection cn, IDbTransaction tx, int bodegaId)
        {
            if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM BODEGAS WHERE ID = @bodegaId AND ACTIVO", new { bodegaId }, tx) == 0)
                throw new ValidacionException("La bodega ya no está disponible. Elija otra.");
        }

        /// <summary>Equipos que han usado Kexi y la bodega de cada uno.</summary>
        public static List<(int id, string nombre, int? bodegaId)> Equipos()
        {
            using (var cn = Db.Abrir())
                return cn.Query<(int, string, int?)>("SELECT ID, NOMBRE, BODEGA_ID FROM EQUIPOS ORDER BY NOMBRE").ToList();
        }

        /// <param name="equipos">Equipos que venden de esta bodega; los que se quitan vuelven a la principal. null = no cambiar.</param>
        public static void Guardar(Bodega b, ICollection<int> equipos)
        {
            b.Nombre = (b.Nombre ?? "").Trim();
            if (b.Nombre.Length == 0) throw new ValidacionException("Ingrese el nombre de la bodega.");
            if (b.Nombre.Length > 60) throw new ValidacionException("El nombre no puede superar 60 caracteres.");
            int id = b.Id;
            Db.EnTransaccion((cn, tx) =>
            {
                b.Id = id;
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM BODEGAS WHERE UPPER(NOMBRE) = UPPER(@Nombre) AND ID <> @Id", new { b.Nombre, b.Id }, tx) > 0)
                    throw new ValidacionException($"Ya existe la bodega \"{b.Nombre}\".");
                var antes = id == 0 ? null : cn.QueryFirstOrDefault<Bodega>(Select + "WHERE b.ID = @id", new { id }, tx);
                if (antes?.EsPrincipal == true && !b.EsPrincipal) throw new ValidacionException("Para cambiar la principal, marque como principal otra bodega.");
                if (b.EsPrincipal) cn.Execute("UPDATE BODEGAS SET ES_PRINCIPAL = FALSE WHERE ES_PRINCIPAL AND ID <> @id", new { id }, tx);
                if (id == 0) b.Id = cn.ExecuteScalar<int>("INSERT INTO BODEGAS (NOMBRE, ES_PRINCIPAL) VALUES (@Nombre, @EsPrincipal) RETURNING ID", new { b.Nombre, b.EsPrincipal }, tx);
                else cn.Execute("UPDATE BODEGAS SET NOMBRE = @Nombre, ES_PRINCIPAL = @EsPrincipal WHERE ID = @Id", new { b.Nombre, b.EsPrincipal, b.Id }, tx);
                if (equipos != null)
                {
                    cn.Execute("UPDATE EQUIPOS SET BODEGA_ID = NULL WHERE BODEGA_ID = @Id", new { b.Id }, tx);
                    foreach (var e in equipos) cn.Execute("UPDATE EQUIPOS SET BODEGA_ID = @Id WHERE ID = @e", new { b.Id, e }, tx);
                }
                var ahora = cn.QueryFirst<Bodega>(Select + "WHERE b.ID = @Id", new { b.Id }, tx);
                var cambios = new Cambios { { "Nombre", antes?.Nombre, ahora.Nombre }, { "Principal", antes?.EsPrincipal == true ? "Sí" : "No", ahora.EsPrincipal ? "Sí" : "No" }, { "Equipos", antes?.Equipos, ahora.Equipos } };
                if (cambios.Count > 0) AuditoriaRepo.Registrar(cn, tx, "BODEGA", b.Id, b.Nombre, cambios);
            });
        }

        public static void CambiarActivo(int id, bool activo)
        {
            Db.EnTransaccion((cn, tx) =>
            {
                var b = cn.QueryFirst<Bodega>("SELECT ID, NOMBRE, ES_PRINCIPAL, ACTIVO FROM BODEGAS WHERE ID = @id FOR UPDATE WITH LOCK", new { id }, tx);
                if (b.Activo == activo) return;
                if (!activo)
                {
                    if (b.EsPrincipal) throw new ValidacionException("La bodega principal no se puede desactivar.");
                    if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM EQUIPOS WHERE BODEGA_ID = @id", new { id }, tx) > 0)
                        throw new ValidacionException("Hay equipos que venden de esta bodega. Primero cámbielos a otra (Editar).");
                    var caja = cn.QueryFirstOrDefault<string>("SELECT FIRST 1 NOMBRE FROM CAJAS WHERE BODEGA_ID = @id AND ACTIVO", new { id }, tx);
                    if (caja != null) throw new ValidacionException($"La caja \"{caja}\" vende de esta bodega. Primero cámbiela en Herramientas > Control de caja.");
                    if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM STOCKS WHERE BODEGA_ID = @id AND CANTIDAD <> 0", new { id }, tx) > 0)
                        throw new ValidacionException("La bodega todavía tiene stock. Primero trasládelo a otra bodega.");
                }
                cn.Execute("UPDATE BODEGAS SET ACTIVO = @activo WHERE ID = @id", new { activo, id }, tx);
                AuditoriaRepo.Registrar(cn, tx, "BODEGA", id, b.Nombre, new Cambios { { "Estado", b.Activo ? "Activa" : "Inactiva", activo ? "Activa" : "Inactiva" } });
            });
        }

        /// <summary>Mueve productos de una bodega a otra: sale de una y entra en la otra, o no pasa nada.</summary>
        public static int Trasladar(int origenId, int destinoId, List<LineaInventario> lineas, string observacion, int usuarioId)
        {
            observacion = string.IsNullOrWhiteSpace(observacion) ? null : observacion.Trim();
            if (observacion?.Length > 300) throw new ValidacionException("La observación no puede superar 300 caracteres.");
            if (origenId == destinoId) throw new ValidacionException("Elija dos bodegas distintas.");
            if (lineas.Count == 0) throw new ValidacionException("Agregue al menos un producto.");
            if (lineas.GroupBy(l => l.ProductoId).Any(g => g.Count() > 1)) throw new ValidacionException("Hay un producto repetido en la lista.");
            int traslado = 0;
            Db.EnTransaccion((cn, tx) =>
            {
                ExigirActiva(cn, tx, origenId);
                ExigirActiva(cn, tx, destinoId);
                // Primero se bloquean (en el mismo orden que las ventas, para no trabarse entre sí) y después se anota la fecha
                var productos = lineas.OrderBy(x => x.ProductoId).Select(l => (l, p: StockRepo.Bloquear(cn, tx, l.ProductoId))).ToList();
                traslado = cn.ExecuteScalar<int>("INSERT INTO TRASLADOS (ORIGEN_ID, DESTINO_ID, USUARIO_ID, EQUIPO_ID, OBSERVACION) VALUES (@origenId, @destinoId, @usuarioId, @equipo, @observacion) RETURNING ID",
                    new { origenId, destinoId, usuarioId, equipo = AuditoriaRepo.EquipoId(cn, tx), observacion }, tx);
                foreach (var (l, p) in productos)
                {
                    if (p == null) throw new ValidacionException("Uno de los productos ya no existe.");
                    InventarioRepo.ValidarCantidad(l, p, permiteCero: false);
                    var hay = StockRepo.Hay(cn, tx, p.Id, origenId);
                    if (l.Cantidad > hay) throw new ValidacionException($"No hay stock suficiente de \"{p.Nombre}\"{Donde(cn, tx, origenId)}: quedan {hay:0.###} y quiere trasladar {l.Cantidad:0.###}.");
                    cn.Execute("INSERT INTO TRASLADO_DETALLE (TRASLADO_ID, PRODUCTO_ID, CANTIDAD) VALUES (@traslado, @ProductoId, @Cantidad)", new { traslado, l.ProductoId, l.Cantidad }, tx);
                    StockRepo.Mover(cn, tx, p.Id, origenId, -l.Cantidad);
                    StockRepo.Mover(cn, tx, p.Id, destinoId, l.Cantidad);
                }
            });
            return traslado;
        }
    }
}
