using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    public static class VentaRepo
    {
        /// <summary>
        /// Guarda la venta completa (líneas, pagos, folio) y descuenta el stock: todo o nada.
        /// Deja en <paramref name="v"/> el Id y el folio asignados.
        /// </summary>
        public static void Registrar(Venta v, int usuarioId)
        {
            ValidarLineas(v.Lineas, v.Descuento);
            Db.EnTransaccion((cn, tx) =>
            {
                if (CajaRepo.BloquearAbierta(cn, tx, v.SesionCajaId) != usuarioId)
                    throw new ValidacionException("La caja la abrió otro usuario. Debe cerrarse antes de vender con el suyo.");

                if (v.PreventaId.HasValue) PreventaRepo.Bloquear(cn, tx, v.PreventaId.Value, v.PreventaVersion); // que no se cobre dos veces
                if (!ExigirDescuento(cn, tx, v.ClienteId, v.ListaId, v.Descuento > 0 || v.Lineas.Any(l => l.Descuento > 0), v.DescuentoAutorizaId, usuarioId, v.SesionCajaId, v.PreventaId)) v.DescuentoAutorizaId = null;
                bool permitirSinStock = Config(cn, tx, "PERMITIR_VENTA_SIN_STOCK", "NO") == "SI";
                v.IvaPorcentaje = decimal.Parse(Config(cn, tx, "IVA_PORCENTAJE", "19"), CultureInfo.InvariantCulture);
                ValidarPagos(v);
                MedioPagoRepo.ExigirActivas(cn, tx, v.Pagos.Select(p => p.MedioPago));
                CreditoRepo.ExigirCupo(cn, tx, v, usuarioId);

                int bodega = BodegaRepo.IdDeCaja(cn, tx, v.SesionCajaId);
                // Siempre en el mismo orden, para que dos cajas no se bloqueen entre sí
                var costos = new Dictionary<int, long>();
                foreach (var g in v.Lineas.GroupBy(l => l.ProductoId).OrderBy(g => g.Key))
                {
                    var p = StockRepo.Bloquear(cn, tx, g.Key);
                    if (p == null || !p.Activo) throw new ValidacionException($"\"{g.First().Descripcion}\" ya no está disponible para la venta.");
                    foreach (var l in g)
                    {
                        if (!p.EsPeso && l.Cantidad != Math.Floor(l.Cantidad))
                            throw new ValidacionException($"\"{p.Nombre}\" se vende por unidad: la cantidad debe ser un número entero.");
                        l.AfectoIva = p.AfectoIva;
                    }
                    p.Stock = StockRepo.Hay(cn, tx, p.Id, bodega);
                    var unidades = g.Sum(l => l.UnidadesStock);
                    if (unidades != Math.Round(unidades, 3)) throw new ValidacionException($"\"{p.Nombre}\": use como máximo 3 decimales.");
                    if (unidades > p.Stock && !permitirSinStock)
                        throw new ValidacionException($"No hay stock suficiente de \"{p.Nombre}\"{BodegaRepo.Donde(cn, tx, bodega)}: quedan {p.Stock:0.###} y se quieren vender {unidades:0.###}.");
                    costos[p.Id] = p.Costo;
                    StockRepo.Mover(cn, tx, p.Id, bodega, -unidades);
                }

                // El folio se toma al final: así las otras cajas esperan lo mínimo y no quedan números saltados
                cn.Execute("UPDATE FOLIOS SET ULTIMO = ULTIMO + 1 WHERE TIPO = 'COMPROBANTE'", transaction: tx);
                v.Folio = cn.ExecuteScalar<int>("SELECT ULTIMO FROM FOLIOS WHERE TIPO = 'COMPROBANTE'", transaction: tx);
                v.Id = cn.ExecuteScalar<int>(
                    "INSERT INTO VENTAS (FOLIO, SESION_CAJA_ID, BODEGA_ID, PREVENTA_ID, CLIENTE_ID, LISTA_ID, DESCUENTO, DESCUENTO_AUTORIZA_ID, IVA_PORCENTAJE, CREDITO_VENCE, CREDITO_AUTORIZA_ID) VALUES (@Folio, @SesionCajaId, @bodega, @PreventaId, @ClienteId, @ListaId, @Descuento, @DescuentoAutorizaId, @IvaPorcentaje, @CreditoVence, @CreditoAutorizaId) RETURNING ID",
                    new { v.Folio, v.SesionCajaId, bodega, v.PreventaId, v.ClienteId, v.ListaId, v.Descuento, v.DescuentoAutorizaId, v.IvaPorcentaje, v.CreditoVence, v.CreditoAutorizaId }, tx);
                foreach (var l in v.Lineas)
                    cn.Execute("INSERT INTO VENTA_DETALLE (VENTA_ID, PRODUCTO_ID, DESCRIPCION, CANTIDAD, FACTOR, PRECIO_UNITARIO, DESCUENTO, COSTO_UNITARIO, AFECTO_IVA) " +
                               "VALUES (@venta, @ProductoId, @Descripcion, @Cantidad, @Factor, @PrecioUnitario, @Descuento, @costo, @AfectoIva)",
                        new { venta = v.Id, l.ProductoId, l.Descripcion, l.Cantidad, l.Factor, l.PrecioUnitario, l.Descuento, costo = costos[l.ProductoId], l.AfectoIva }, tx);
                foreach (var p in v.Pagos)
                    cn.Execute("INSERT INTO VENTA_PAGOS (VENTA_ID, MEDIO_PAGO, MONTO, RECIBIDO) VALUES (@venta, @MedioPago, @Monto, @Recibido)",
                        new { venta = v.Id, p.MedioPago, p.Monto, p.Recibido }, tx);
            });
        }

        /// <summary>Revisa que quien vende (o quien lo autorizó) pueda hacer descuentos. Devuelve si la venta los necesita.</summary>
        internal static bool ExigirDescuento(System.Data.IDbConnection cn, System.Data.IDbTransaction tx, int? clienteId, int? listaId, bool hayDescuento, int? autorizaId, int usuarioId, int? sesionCajaId, int? preventaId)
        {
            // La lista del cliente y la de la caja se aplican solas; elegir otra a mano es como hacer un descuento
            bool listaAMano = listaId.HasValue && cn.QueryFirstOrDefault<int?>("SELECT LISTA_ID FROM CLIENTES WHERE ID = @clienteId", new { clienteId }, tx) != listaId
                && cn.QueryFirstOrDefault<int?>("SELECT k.LISTA_ID FROM SESIONES_CAJA s JOIN CAJAS k ON k.ID = s.CAJA_ID WHERE s.ID = @sesionCajaId", new { sesionCajaId }, tx) != listaId
                // ...y la que una preventa ya traía sin necesitar permiso (por ejemplo, la de otra caja)
                && cn.ExecuteScalar<int>("SELECT COUNT(*) FROM PREVENTAS WHERE ID = @preventaId AND LISTA_ID = @listaId AND DESCUENTO_AUTORIZA_ID IS NULL", new { preventaId, listaId }, tx) == 0;
            if (!hayDescuento && !listaAMano) return false;
            AuditoriaRepo.Exigir(cn, tx, autorizaId ?? usuarioId, Permisos.Descuento, hayDescuento ? "Su usuario no tiene permiso para hacer descuentos." : "Su usuario no tiene permiso para elegir la lista de precios.");
            return true;
        }

        public static Venta Obtener(int id)
        {
            using (var cn = Db.Abrir()) return Obtener(cn, null, id);
        }

        internal static Venta Obtener(System.Data.IDbConnection cn, System.Data.IDbTransaction tx, int id)
        {
            var v = cn.QueryFirstOrDefault<Venta>(
                "SELECT v.ID, v.FOLIO, v.FECHA, v.SESION_CAJA_ID, v.DESCUENTO, v.IVA_PORCENTAJE, v.CREDITO_VENCE, u.NOMBRE AS CAJERO_NOMBRE, q.NOMBRE AS CAJA_NOMBRE, " +
                "v.CLIENTE_ID, c.NOMBRE AS CLIENTE_NOMBRE, c.RUT AS CLIENTE_RUT, v.PREVENTA_ID, " +
                "(SELECT pu.NOMBRE FROM PREVENTAS pv JOIN USUARIOS pu ON pu.ID = pv.USUARIO_ID WHERE pv.ID = v.PREVENTA_ID AND pv.USUARIO_ID <> s.USUARIO_ID) AS VENDEDOR_NOMBRE " +
                "FROM VENTAS v JOIN SESIONES_CAJA s ON s.ID = v.SESION_CAJA_ID JOIN USUARIOS u ON u.ID = s.USUARIO_ID JOIN CAJAS q ON q.ID = s.CAJA_ID " +
                "LEFT JOIN CLIENTES c ON c.ID = v.CLIENTE_ID WHERE v.ID = @id", new { id }, tx);
            if (v == null) return null;
            v.Lineas = cn.Query<LineaVenta>(
                "SELECT d.ID, d.PRODUCTO_ID, d.DESCRIPCION, d.CANTIDAD, d.FACTOR, d.PRECIO_UNITARIO, d.DESCUENTO, d.AFECTO_IVA, " +
                "(p.TIPO_VENTA = 'PESO') AS ES_PESO, " +
                "COALESCE((SELECT SUM(nd.CANTIDAD) FROM NOTA_CREDITO_DETALLE nd WHERE nd.VENTA_DETALLE_ID = d.ID), 0) AS DEVUELTA FROM VENTA_DETALLE d JOIN PRODUCTOS p ON p.ID = d.PRODUCTO_ID " +
                "WHERE d.VENTA_ID = @id ORDER BY d.ID", new { id }, tx).ToList();
            v.Pagos = cn.Query<PagoVenta>(
                "SELECT p.MEDIO_PAGO, m.NOMBRE AS MEDIO_NOMBRE, p.MONTO, p.RECIBIDO FROM VENTA_PAGOS p JOIN MEDIOS_PAGO m ON m.CODIGO = p.MEDIO_PAGO " +
                "WHERE p.VENTA_ID = @id ORDER BY p.ID", new { id }, tx).ToList();
            return v;
        }

        /// <summary>Ventas entre dos días (ambos incluidos), de la más nueva a la más antigua.</summary>
        /// <param name="usuarioId">Solo las de ese cajero; null = todas.</param>
        /// <param name="folio">Si se indica, busca ese comprobante sin importar la fecha ni el cajero.</param>
        public static List<VentaResumen> Listar(DateTime desde, DateTime hasta, int? usuarioId, int? folio = null, int max = 1000)
        {
            var filtro = folio.HasValue ? "v.FOLIO = @folio "
                : "v.FECHA >= @desde AND v.FECHA < @hasta " + (usuarioId.HasValue ? "AND s.USUARIO_ID = @usuarioId " : "");
            using (var cn = Db.Abrir())
                return cn.Query<VentaResumen>(
                    $"SELECT FIRST {Math.Max(1, max)} v.ID, v.FOLIO, v.FECHA, u.NOMBRE AS CAJERO_NOMBRE, q.NOMBRE AS CAJA_NOMBRE, " +
                    "(SELECT SUM(d.TOTAL_LINEA) FROM VENTA_DETALLE d WHERE d.VENTA_ID = v.ID) - v.DESCUENTO AS TOTAL, " +
                    "(SELECT CAST(LIST(m.NOMBRE, ' + ') AS VARCHAR(200)) FROM VENTA_PAGOS p JOIN MEDIOS_PAGO m ON m.CODIGO = p.MEDIO_PAGO WHERE p.VENTA_ID = v.ID) AS MEDIOS, c.NOMBRE AS CLIENTE_NOMBRE, " +
                    "(SELECT SUM(d.CANTIDAD) FROM VENTA_DETALLE d WHERE d.VENTA_ID = v.ID) AS CANTIDAD_VENDIDA, " +
                    "COALESCE((SELECT SUM(nd.CANTIDAD) FROM NOTA_CREDITO_DETALLE nd JOIN NOTAS_CREDITO n ON n.ID = nd.NOTA_CREDITO_ID WHERE n.VENTA_ID = v.ID), 0) AS CANTIDAD_DEVUELTA, " +
                    "COALESCE((SELECT SUM(n.MONTO_DEVUELTO) FROM NOTAS_CREDITO n WHERE n.VENTA_ID = v.ID), 0) AS MONTO_DEVUELTO " +
                    "FROM VENTAS v JOIN SESIONES_CAJA s ON s.ID = v.SESION_CAJA_ID JOIN USUARIOS u ON u.ID = s.USUARIO_ID JOIN CAJAS q ON q.ID = s.CAJA_ID " +
                    "LEFT JOIN CLIENTES c ON c.ID = v.CLIENTE_ID WHERE " + filtro +
                    "ORDER BY v.FECHA DESC, v.ID DESC",
                    new { desde = desde.Date, hasta = hasta.Date.AddDays(1), usuarioId, folio }).ToList();
        }

        internal static void ValidarLineas(List<LineaVenta> lineas, long descuento)
        {
            if (lineas.Count == 0) throw new ValidacionException("Agregue al menos un producto.");
            foreach (var l in lineas)
            {
                if (l.Cantidad <= 0) throw new ValidacionException($"Ingrese la cantidad de \"{l.Descripcion}\".");
                if (l.Cantidad > InventarioRepo.CantidadMaxima) throw new ValidacionException($"La cantidad de \"{l.Descripcion}\" es demasiado grande.");
                if (l.Cantidad != Math.Round(l.Cantidad, 3)) throw new ValidacionException($"\"{l.Descripcion}\": use como máximo 3 decimales (gramos).");
                if (l.PrecioUnitario <= 0) throw new ValidacionException($"\"{l.Descripcion}\" no tiene precio de venta.");
                if (l.Descuento < 0 || l.Descuento > l.Bruto) throw new ValidacionException($"El descuento de \"{l.Descripcion}\" no es válido.");
            }
            if (descuento < 0) throw new ValidacionException("El descuento no puede ser negativo.");
            if (lineas.Sum(l => l.Total) - descuento <= 0) throw new ValidacionException("El total de la venta debe ser mayor que $0.");
        }

        private static void ValidarPagos(Venta v)
        {
            if (v.Pagos.Any(p => p.Monto <= 0) || v.Pagos.GroupBy(p => p.MedioPago).Any(g => g.Count() > 1))
                throw new ValidacionException("Los pagos no son válidos.");
            long total = v.Totales.Total;
            long otros = v.Pagos.Where(p => p.MedioPago != MediosPago.Efectivo).Sum(p => p.Monto);
            var efectivo = v.Pagos.FirstOrDefault(p => p.MedioPago == MediosPago.Efectivo);
            if (otros > total) throw new ValidacionException("Los pagos con tarjeta, transferencia o a crédito superan el total.");
            if ((efectivo?.Monto ?? 0) != Clp.RedondearEfectivo(total - otros)) throw new ValidacionException("Los pagos no cuadran con el total de la venta.");
            if (efectivo != null && (efectivo.Recibido ?? 0) < efectivo.Monto) throw new ValidacionException("El efectivo recibido no alcanza.");
        }

        private static string Config(System.Data.IDbConnection cn, System.Data.IDbTransaction tx, string clave, string porDefecto) =>
            cn.QueryFirstOrDefault<string>("SELECT VALOR FROM CONFIGURACION WHERE CLAVE = @clave", new { clave }, tx) ?? porDefecto;
    }
}
