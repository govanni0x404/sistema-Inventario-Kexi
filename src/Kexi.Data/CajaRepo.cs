using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    public static class CajaRepo
    {
        public const long MontoMaximo = 999_999_999;

        // ---------------------------------------------------------------- Las cajas
        private const string SelectCaja = "SELECT k.ID, k.NOMBRE, k.EQUIPO_ID, e.NOMBRE AS EQUIPO_NOMBRE, k.BODEGA_ID, b.NOMBRE AS BODEGA_NOMBRE, k.LISTA_ID, l.NOMBRE AS LISTA_NOMBRE, k.ACTIVO, u.NOMBRE AS ABIERTA_POR, " +
            "(SELECT CAST(LIST(y.NOMBRE, ', ') AS VARCHAR(500)) FROM CAJA_USUARIOS x JOIN USUARIOS y ON y.ID = x.USUARIO_ID WHERE x.CAJA_ID = k.ID) AS USUARIOS FROM CAJAS k JOIN EQUIPOS e ON e.ID = k.EQUIPO_ID " +
            "LEFT JOIN BODEGAS b ON b.ID = k.BODEGA_ID LEFT JOIN LISTAS_PRECIOS l ON l.ID = k.LISTA_ID LEFT JOIN SESIONES_CAJA s ON s.CAJA_ID = k.ID AND s.CERRADA_EN IS NULL LEFT JOIN USUARIOS u ON u.ID = s.USUARIO_ID ";

        public static List<Caja> Listar(bool incluirInactivas = false)
        {
            using (var cn = Db.Abrir()) return cn.Query<Caja>(SelectCaja + (incluirInactivas ? "" : "WHERE k.ACTIVO ") + "ORDER BY k.NOMBRE").ToList();
        }

        public static List<int> UsuariosDe(int cajaId)
        {
            using (var cn = Db.Abrir()) return cn.Query<int>("SELECT USUARIO_ID FROM CAJA_USUARIOS WHERE CAJA_ID = @cajaId", new { cajaId }).ToList();
        }

        /// <summary>La primera vez, el equipo queda con una caja que lleva su nombre. Devuelve el Id del equipo.</summary>
        public static int Asegurar(string equipo)
        {
            int id = 0;
            Db.EnTransaccion((cn, tx) => id = Asegurar(cn, tx, equipo));
            return id;
        }

        private static int Asegurar(IDbConnection cn, IDbTransaction tx, string equipo)
        {
            equipo = Recortar(equipo);
            int id = AuditoriaRepo.EquipoId(cn, tx, equipo);
            if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM CAJAS WHERE EQUIPO_ID = @id", new { id }, tx) > 0) return id;
            var nombre = equipo;
            for (int i = 2; cn.ExecuteScalar<int>("SELECT COUNT(*) FROM CAJAS WHERE UPPER(NOMBRE) = UPPER(@nombre)", new { nombre }, tx) > 0; i++)
                nombre = (equipo.Length > 55 ? equipo.Substring(0, 55) : equipo) + " " + i;
            cn.Execute("INSERT INTO CAJAS (NOMBRE, EQUIPO_ID) VALUES (@nombre, @id)", new { nombre, id }, tx);
            return id;
        }

        /// <summary>
        /// Las cajas de ese equipo que usa esa persona: las suyas; si no tiene, las que son de todos.
        /// Un administrador que no tenga ninguna puede usar cualquiera.
        /// </summary>
        public static List<Caja> DeUsuario(string equipo, int usuarioId)
        {
            using (var cn = Db.Abrir()) return DeUsuario(cn, null, Recortar(equipo), usuarioId);
        }

        private static List<Caja> DeUsuario(IDbConnection cn, IDbTransaction tx, string equipo, int usuarioId)
        {
            var todas = cn.Query<Caja>(SelectCaja + "WHERE k.ACTIVO AND e.NOMBRE = @equipo ORDER BY k.NOMBRE", new { equipo }, tx).ToList();
            var asignadas = new HashSet<int>(cn.Query<int>("SELECT CAJA_ID FROM CAJA_USUARIOS WHERE USUARIO_ID = @usuarioId", new { usuarioId }, tx));
            var r = todas.FindAll(c => asignadas.Contains(c.Id));
            if (r.Count == 0) r = todas.FindAll(c => c.Usuarios == null);
            return r.Count == 0 && AuditoriaRepo.EsAdmin(cn, tx, usuarioId) ? todas : r;
        }

        /// <param name="usuarios">Quiénes la usan; vacío = cualquiera que pueda vender. null = no cambiar.</param>
        public static void Guardar(Caja c, ICollection<int> usuarios)
        {
            c.Nombre = (c.Nombre ?? "").Trim();
            if (c.Nombre.Length == 0) throw new ValidacionException("Ingrese el nombre de la caja.");
            if (c.Nombre.Length > 60) throw new ValidacionException("El nombre no puede superar 60 caracteres.");
            int id = c.Id;
            Db.EnTransaccion((cn, tx) =>
            {
                c.Id = id;
                AuditoriaRepo.ExigirAdmin(cn, tx);
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM CAJAS WHERE UPPER(NOMBRE) = UPPER(@Nombre) AND ID <> @Id", new { c.Nombre, c.Id }, tx) > 0) throw new ValidacionException($"Ya existe la caja \"{c.Nombre}\".");
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM EQUIPOS WHERE ID = @EquipoId", new { c.EquipoId }, tx) == 0) throw new ValidacionException("Elija el equipo donde está la caja.");
                Caja antes = null;
                if (id != 0)
                {
                    Bloquear(cn, tx, id);
                    antes = cn.QueryFirst<Caja>(SelectCaja + "WHERE k.ID = @id", new { id }, tx);
                    if (antes.AbiertaPor != null && (antes.EquipoId != c.EquipoId || antes.BodegaId != c.BodegaId))
                        throw new ValidacionException($"La caja está abierta por {antes.AbiertaPor}. Ciérrela antes de cambiar su equipo o su bodega.");
                }
                ExigirDisponibles(cn, tx, c);
                if (id == 0) c.Id = cn.ExecuteScalar<int>("INSERT INTO CAJAS (NOMBRE, EQUIPO_ID, BODEGA_ID, LISTA_ID) VALUES (@Nombre, @EquipoId, @BodegaId, @ListaId) RETURNING ID", new { c.Nombre, c.EquipoId, c.BodegaId, c.ListaId }, tx);
                else cn.Execute("UPDATE CAJAS SET NOMBRE = @Nombre, EQUIPO_ID = @EquipoId, BODEGA_ID = @BodegaId, LISTA_ID = @ListaId WHERE ID = @Id", new { c.Nombre, c.EquipoId, c.BodegaId, c.ListaId, c.Id }, tx);
                if (usuarios != null)
                {
                    cn.Execute("DELETE FROM CAJA_USUARIOS WHERE CAJA_ID = @Id", new { c.Id }, tx);
                    foreach (var u in usuarios.Distinct()) cn.Execute("INSERT INTO CAJA_USUARIOS (CAJA_ID, USUARIO_ID) VALUES (@Id, @u)", new { c.Id, u }, tx);
                }
                var ahora = cn.QueryFirst<Caja>(SelectCaja + "WHERE k.ID = @Id", new { c.Id }, tx);
                var cambios = new Cambios
                {
                    { "Nombre", antes?.Nombre, ahora.Nombre }, { "Equipo", antes?.EquipoNombre, ahora.EquipoNombre }, { "Bodega", antes?.BodegaNombre, ahora.BodegaNombre },
                    { "Lista de precios", antes?.ListaNombre, ahora.ListaNombre }, { "La usan", antes?.Usuarios, ahora.Usuarios }
                };
                if (cambios.Count > 0) AuditoriaRepo.Registrar(cn, tx, "CAJA", c.Id, c.Nombre, cambios);
            });
        }

        public static void CambiarActivo(int id, bool activo)
        {
            Db.EnTransaccion((cn, tx) =>
            {
                AuditoriaRepo.ExigirAdmin(cn, tx);
                Bloquear(cn, tx, id);
                var c = cn.QueryFirst<Caja>(SelectCaja + "WHERE k.ID = @id", new { id }, tx);
                if (c.Activo == activo) return;
                if (activo) ExigirDisponibles(cn, tx, c);
                else if (c.AbiertaPor != null) throw new ValidacionException($"La caja está abierta por {c.AbiertaPor}. Ciérrela antes de desactivarla.");
                cn.Execute("UPDATE CAJAS SET ACTIVO = @activo WHERE ID = @id", new { activo, id }, tx);
                AuditoriaRepo.Registrar(cn, tx, "CAJA", id, c.Nombre, new Cambios { { "Estado", activo ? "Inactiva" : "Activa", activo ? "Activa" : "Inactiva" } });
            });
        }

        private static void ExigirDisponibles(IDbConnection cn, IDbTransaction tx, Caja c)
        {
            if (c.BodegaId.HasValue) BodegaRepo.ExigirActiva(cn, tx, c.BodegaId.Value);
            if (c.ListaId.HasValue && cn.ExecuteScalar<int>("SELECT COUNT(*) FROM LISTAS_PRECIOS WHERE ID = @ListaId AND ACTIVO", new { c.ListaId }, tx) == 0)
                throw new ValidacionException("La lista de precios ya no está disponible. Elija otra.");
        }

        private static void Bloquear(IDbConnection cn, IDbTransaction tx, int id)
        {
            if (cn.QueryFirstOrDefault<int?>("SELECT ID FROM CAJAS WHERE ID = @id FOR UPDATE WITH LOCK", new { id }, tx) == null) throw new ValidacionException("La caja ya no existe.");
        }

        // ---------------------------------------------------------------- Abrir y cerrar
        private const string SelectSesion = "SELECT s.ID, s.USUARIO_ID, u.NOMBRE AS USUARIO_NOMBRE, s.CAJA_ID, q.NOMBRE AS CAJA_NOMBRE, q.LISTA_ID, s.ABIERTA_EN, s.MONTO_INICIAL " +
            "FROM SESIONES_CAJA s JOIN CAJAS q ON q.ID = s.CAJA_ID JOIN USUARIOS u ON u.ID = s.USUARIO_ID ";

        /// <summary>
        /// La caja abierta que corresponde a esa persona en ese equipo: la que abrió ella, o la que le tocaría pero tiene abierta otra persona.
        /// null = no hay, o tiene una libre para abrir.
        /// </summary>
        /// <param name="usuarioId">null = quien entró a Kexi.</param>
        public static SesionCaja Abierta(string equipo, int? usuarioId = null)
        {
            equipo = Recortar(equipo);
            usuarioId = usuarioId ?? Sesion.Usuario?.Id;
            using (var cn = Db.Abrir())
            {
                var abiertas = cn.Query<SesionCaja>(SelectSesion + "JOIN EQUIPOS e ON e.ID = s.EQUIPO_ID WHERE e.NOMBRE = @equipo AND s.CERRADA_EN IS NULL ORDER BY s.ID", new { equipo }).ToList();
                var propia = abiertas.Find(s => s.UsuarioId == usuarioId);
                if (propia != null || abiertas.Count == 0) return propia;
                if (usuarioId == null) return abiertas[0];
                var cajas = DeUsuario(cn, null, equipo, usuarioId.Value);
                return cajas.Any(c => c.AbiertaPor == null) ? null : abiertas.Find(s => cajas.Any(c => c.Id == s.CajaId));
            }
        }

        /// <summary>La apertura de esa caja, esté en el equipo que esté, o null si está cerrada.</summary>
        public static SesionCaja DeCaja(int cajaId)
        {
            using (var cn = Db.Abrir()) return cn.QueryFirstOrDefault<SesionCaja>(SelectSesion + "WHERE s.CAJA_ID = @cajaId AND s.CERRADA_EN IS NULL", new { cajaId });
        }

        /// <param name="cajaId">null = la primera que le corresponda y esté libre.</param>
        public static SesionCaja Abrir(string equipo, int usuarioId, long montoInicial, int? cajaId = null)
        {
            ValidarMonto(montoInicial, permiteCero: true);
            equipo = Recortar(equipo);
            Db.EnTransaccion((cn, tx) =>
            {
                int equipoId = Asegurar(cn, tx, equipo);
                var mias = cajaId.HasValue && AuditoriaRepo.EsAdmin(cn, tx, usuarioId) ? cn.Query<Caja>(SelectCaja + "WHERE k.ACTIVO AND k.EQUIPO_ID = @equipoId", new { equipoId }, tx).ToList() : DeUsuario(cn, tx, equipo, usuarioId);
                if (cajaId.HasValue) mias = mias.FindAll(c => c.Id == cajaId);
                if (mias.Count == 0) throw new ValidacionException(cajaId.HasValue ? "Su usuario no puede abrir esa caja en este equipo." : SinCaja);
                var libre = mias.Find(c => c.AbiertaPor == null) ?? mias[0];
                Bloquear(cn, tx, libre.Id); // dos personas no la abren a la vez
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM SESIONES_CAJA WHERE CAJA_ID = @Id AND CERRADA_EN IS NULL", new { libre.Id }, tx) > 0) throw new ValidacionException($"La caja \"{libre.Nombre}\" ya está abierta.");
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM SESIONES_CAJA WHERE EQUIPO_ID = @equipoId AND USUARIO_ID = @usuarioId AND CERRADA_EN IS NULL", new { equipoId, usuarioId }, tx) > 0)
                    throw new ValidacionException("Su usuario ya tiene otra caja abierta en este equipo. Ciérrela primero.");
                cn.Execute("INSERT INTO SESIONES_CAJA (EQUIPO_ID, CAJA_ID, USUARIO_ID, MONTO_INICIAL) VALUES (@equipoId, @caja, @usuarioId, @montoInicial)",
                    new { equipoId, caja = libre.Id, usuarioId, montoInicial }, tx);
            });
            return Abierta(equipo, usuarioId);
        }

        public const string SinCaja = "Su usuario no tiene una caja en este equipo.\n\nUn administrador puede dársela en Herramientas > Control de caja.";

        public static ResumenCaja Resumen(int sesionId)
        {
            using (var cn = Db.Abrir()) return Resumen(cn, null, sesionId);
        }

        internal static ResumenCaja Resumen(IDbConnection cn, IDbTransaction tx, int sesionId)
        {
            var r = cn.QueryFirst<ResumenCaja>(
                "SELECT s.MONTO_INICIAL, " +
                "(SELECT COUNT(*) FROM VENTAS v WHERE v.SESION_CAJA_ID = s.ID) AS CANTIDAD_VENTAS, " +
                "COALESCE((SELECT SUM(m.MONTO) FROM CAJA_MOVIMIENTOS m WHERE m.SESION_CAJA_ID = s.ID AND m.TIPO = 'INGRESO'), 0) AS INGRESOS, " +
                "COALESCE((SELECT SUM(m.MONTO) FROM CAJA_MOVIMIENTOS m WHERE m.SESION_CAJA_ID = s.ID AND m.TIPO = 'RETIRO'), 0) AS RETIROS, " +
                "COALESCE((SELECT SUM(n.MONTO_DEVUELTO) FROM NOTAS_CREDITO n WHERE n.SESION_CAJA_ID = s.ID AND n.MEDIO_PAGO = 'EFECTIVO'), 0) AS DEVUELTO_EFECTIVO, " +
                "COALESCE((SELECT SUM(n.MONTO_DEVUELTO) FROM NOTAS_CREDITO n WHERE n.SESION_CAJA_ID = s.ID AND n.MEDIO_PAGO NOT IN ('EFECTIVO', 'A_CREDITO')), 0) AS DEVUELTO_OTROS, " +
                "COALESCE((SELECT SUM(a.PAGADO) FROM ABONOS a WHERE a.SESION_CAJA_ID = s.ID AND a.ANULADO_EN IS NULL AND a.MEDIO_PAGO = 'EFECTIVO'), 0) AS ABONOS_EFECTIVO, " +
                "COALESCE((SELECT SUM(a.PAGADO) FROM ABONOS a WHERE a.SESION_CAJA_ID = s.ID AND a.ANULADO_EN IS NULL AND a.MEDIO_PAGO <> 'EFECTIVO'), 0) AS ABONOS_OTROS " +
                "FROM SESIONES_CAJA s WHERE s.ID = @sesionId", new { sesionId }, tx);
            var montos = cn.Query<PagoVenta>("SELECT p.MEDIO_PAGO, SUM(p.MONTO) AS MONTO FROM VENTA_PAGOS p JOIN VENTAS v ON v.ID = p.VENTA_ID " +
                "WHERE v.SESION_CAJA_ID = @sesionId GROUP BY p.MEDIO_PAGO", new { sesionId }, tx).ToDictionary(p => p.MedioPago, p => p.Monto);
            r.Pagos = cn.Query<MedioPago>("SELECT CODIGO, NOMBRE, ACTIVO FROM MEDIOS_PAGO ORDER BY ORDEN, CODIGO", transaction: tx).Where(m => m.Activo || montos.ContainsKey(m.Codigo))
                .Select(m => new PagoVenta { MedioPago = m.Codigo, MedioNombre = m.Nombre, Monto = montos.TryGetValue(m.Codigo, out var x) ? x : 0 }).ToList();
            return r;
        }

        /// <summary>Ingreso o retiro de efectivo que no es una venta (ej: sencillo, pago a un proveedor, depósito).</summary>
        /// <param name="motivo">El detalle; obligatorio si no hay <paramref name="motivoId"/> o si es "otro".</param>
        public static int Movimiento(int sesionId, bool esIngreso, long monto, string motivo, int usuarioId, int? motivoId = null)
        {
            ValidarMonto(monto, permiteCero: false);
            motivo = (motivo ?? "").Trim();
            int id = 0;
            if (motivo.Length == 0 && motivoId == null) throw new ValidacionException("Escriba el motivo.");
            if (motivo.Length > 200) throw new ValidacionException("El motivo no puede superar 200 caracteres.");
            Db.EnTransaccion((cn, tx) =>
            {
                AuditoriaRepo.Exigir(cn, tx, usuarioId, Permisos.MovimientoCaja, "Su usuario no tiene permiso para ingresar ni retirar efectivo.");
                if (motivoId.HasValue)
                {
                    var m = cn.QueryFirstOrDefault<MotivoCaja>("SELECT ID, NOMBRE, PIDE_DETALLE FROM MOTIVOS_CAJA WHERE ID = @motivoId AND TIPO = @tipo", new { motivoId, tipo = Tipo(esIngreso) }, tx) ?? throw new ValidacionException("Elija el motivo.");
                    if (m.PideDetalle && motivo.Length == 0) throw new ValidacionException("Escriba en el detalle de qué se trata.");
                }
                BloquearAbierta(cn, tx, sesionId);
                if (!esIngreso)
                {
                    var hay = Resumen(cn, tx, sesionId).EfectivoEsperado;
                    if (monto > hay) throw new ValidacionException($"En la caja solo hay {Clp.Formatear(hay)} en efectivo.");
                }
                id = cn.ExecuteScalar<int>("INSERT INTO CAJA_MOVIMIENTOS (SESION_CAJA_ID, TIPO, MONTO, MOTIVO, USUARIO_ID, MOTIVO_ID) VALUES (@sesionId, @tipo, @monto, @motivo, @usuarioId, @motivoId) RETURNING ID",
                    new { sesionId, tipo = Tipo(esIngreso), monto, motivo = motivo.Length == 0 ? null : motivo, usuarioId, motivoId }, tx);
            });
            return id;
        }

        private static string Tipo(bool esIngreso) => esIngreso ? "INGRESO" : "RETIRO";

        public static List<MotivoCaja> Motivos(bool esIngreso)
        {
            using (var cn = Db.Abrir())
                return cn.Query<MotivoCaja>("SELECT ID, NOMBRE, PIDE_DETALLE FROM MOTIVOS_CAJA WHERE TIPO = @tipo ORDER BY ORDEN", new { tipo = Tipo(esIngreso) }).ToList();
        }

        internal const string TextoMotivo = "COALESCE(k.NOMBRE || COALESCE(': ' || m.MOTIVO, ''), m.MOTIVO)";
        private const string SelectMovimiento = "SELECT m.ID, m.FECHA, (m.TIPO = 'INGRESO') AS ES_INGRESO, m.MONTO, " + TextoMotivo + " AS MOTIVO, u.NOMBRE AS USUARIO_NOMBRE, q.NOMBRE AS CAJA_NOMBRE FROM CAJA_MOVIMIENTOS m " +
            "JOIN SESIONES_CAJA s ON s.ID = m.SESION_CAJA_ID JOIN CAJAS q ON q.ID = s.CAJA_ID JOIN USUARIOS u ON u.ID = m.USUARIO_ID LEFT JOIN MOTIVOS_CAJA k ON k.ID = m.MOTIVO_ID ";

        public static MovimientoCaja ObtenerMovimiento(int id)
        {
            using (var cn = Db.Abrir()) return cn.QueryFirst<MovimientoCaja>(SelectMovimiento + "WHERE m.ID = @id", new { id });
        }

        // ---------------------------------------------------------------- Historial
        public const int MaximoHistorial = 300;
        private const string SelectCierre = "s.ID, q.NOMBRE AS CAJA_NOMBRE, u.NOMBRE AS USUARIO_NOMBRE, s.ABIERTA_EN, s.CERRADA_EN, c.NOMBRE AS CERRADA_POR, s.EFECTIVO_DECLARADO AS CONTADO, s.OBSERVACION " +
            "FROM SESIONES_CAJA s JOIN CAJAS q ON q.ID = s.CAJA_ID JOIN USUARIOS u ON u.ID = s.USUARIO_ID LEFT JOIN USUARIOS c ON c.ID = s.CERRADA_POR_ID ";

        /// <param name="usuarioId">Solo las que abrió esa persona; null = todas.</param>
        public static List<CierreCaja> Historial(DateTime desde, int? usuarioId)
        {
            using (var cn = Db.Abrir())
            {
                var r = cn.Query<CierreCaja>($"SELECT FIRST {MaximoHistorial} " + SelectCierre + "WHERE s.ABIERTA_EN >= @desde " + (usuarioId.HasValue ? "AND s.USUARIO_ID = @usuarioId " : "") + "ORDER BY s.ABIERTA_EN DESC, s.ID DESC",
                    new { desde = desde.Date, usuarioId }).ToList();
                foreach (var c in r) c.Resumen = Resumen(cn, null, c.Id);
                return r;
            }
        }

        public static CierreCaja Obtener(int id)
        {
            using (var cn = Db.Abrir())
            {
                var c = cn.QueryFirst<CierreCaja>("SELECT " + SelectCierre + "WHERE s.ID = @id", new { id });
                c.Resumen = Resumen(cn, null, id);
                c.Movimientos = cn.Query<MovimientoCaja>(SelectMovimiento + "WHERE m.SESION_CAJA_ID = @id ORDER BY m.ID", new { id }).ToList();
                c.Conteo = cn.Query<(int, int)>("SELECT DENOMINACION, CANTIDAD FROM CAJA_CONTEO WHERE SESION_CAJA_ID = @id ORDER BY DENOMINACION DESC", new { id }).ToList();
                return c;
            }
        }

        /// <param name="conteo">Cuántos billetes o monedas de cada valor, si se contó así; debe sumar lo contado.</param>
        public static void Cerrar(int sesionId, long efectivoContado, string observacion, Usuario quien, List<(int valor, int cantidad)> conteo = null)
        {
            ValidarMonto(efectivoContado, permiteCero: true);
            observacion = string.IsNullOrWhiteSpace(observacion) ? null : observacion.Trim();
            if (observacion?.Length > 300) throw new ValidacionException("La observación no puede superar 300 caracteres.");
            conteo = conteo?.Where(c => c.cantidad != 0).ToList() ?? new List<(int valor, int cantidad)>();
            if (conteo.Count > 0 && (conteo.Any(c => c.cantidad < 0 || !CierreCaja.Denominaciones.Contains(c.valor)) || conteo.Sum(c => (long)c.valor * c.cantidad) != efectivoContado))
                throw new ValidacionException("Los billetes y monedas no suman el efectivo contado.");
            Db.EnTransaccion((cn, tx) =>
            {
                if (BloquearAbierta(cn, tx, sesionId) != quien.Id && !quien.EsAdmin)
                    throw new ValidacionException("Solo quien abrió la caja o un administrador puede cerrarla.");
                cn.Execute("UPDATE SESIONES_CAJA SET CERRADA_EN = CURRENT_TIMESTAMP, EFECTIVO_DECLARADO = @efectivoContado, " +
                           "OBSERVACION = @observacion, CERRADA_POR_ID = @u WHERE ID = @sesionId",
                    new { efectivoContado, observacion, u = quien.Id, sesionId }, tx);
                foreach (var c in conteo) cn.Execute("INSERT INTO CAJA_CONTEO (SESION_CAJA_ID, DENOMINACION, CANTIDAD) VALUES (@sesionId, @valor, @cantidad)", new { sesionId, c.valor, c.cantidad }, tx);
            });
        }

        /// <summary>Bloquea la caja mientras dura la transacción y devuelve el usuario que la abrió. Falla si ya se cerró.</summary>
        internal static int BloquearAbierta(IDbConnection cn, IDbTransaction tx, int sesionId)
        {
            var s = cn.QueryFirstOrDefault<SesionCaja>(
                "SELECT ID, USUARIO_ID FROM SESIONES_CAJA WHERE ID = @sesionId AND CERRADA_EN IS NULL FOR UPDATE WITH LOCK", new { sesionId }, tx);
            if (s == null) throw new ValidacionException("La caja está cerrada. Ábrala para continuar.");
            return s.UsuarioId;
        }

        private static void ValidarMonto(long monto, bool permiteCero)
        {
            if (monto < 0 || (monto == 0 && !permiteCero)) throw new ValidacionException("Ingrese un monto mayor que $0.");
            if (monto > MontoMaximo) throw new ValidacionException("El monto es demasiado grande.");
        }

        private static string Recortar(string equipo)
        {
            equipo = (equipo ?? "").Trim();
            return equipo.Length > 60 ? equipo.Substring(0, 60) : equipo;
        }
    }
}
