using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    public static class NotaCreditoRepo
    {
        /// <summary>
        /// Guarda la devolución, repone el stock (si corresponde) y registra el dinero devuelto: todo o nada.
        /// De cada línea solo se usan VentaDetalleId y Cantidad; los montos se calculan aquí.
        /// </summary>
        public static void Registrar(NotaCredito n, int autorizaId)
        {
            n.Motivo = (n.Motivo ?? "").Trim();
            if (n.Motivo.Length == 0) throw new ValidacionException("Escriba el motivo de la devolución.");
            if (n.Motivo.Length > 300) throw new ValidacionException("El motivo no puede superar 300 caracteres.");
            if (n.Lineas.Count == 0) throw new ValidacionException("Indique qué productos se devuelven.");
            if (n.Lineas.GroupBy(l => l.VentaDetalleId).Any(g => g.Count() > 1)) throw new ValidacionException("Hay un producto repetido en la devolución.");

            Db.EnTransaccion((cn, tx) =>
            {
                AuditoriaRepo.Exigir(cn, tx, autorizaId, Permisos.Devolucion, "Ese usuario no puede autorizar devoluciones.");
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM MEDIOS_PAGO WHERE CODIGO = @m", new { m = n.MedioPago ?? "" }, tx) == 0)
                    throw new ValidacionException("Elija cómo se devuelve el dinero.");
                if (n.MedioPago != MediosPago.ACredito) MedioPagoRepo.ExigirActivas(cn, tx, new[] { n.MedioPago });
                bool efectivo = n.MedioPago == MediosPago.Efectivo;
                if (efectivo && n.SesionCajaId == null) throw new ValidacionException("Para devolver efectivo, primero abra la caja (F11).");
                if (n.SesionCajaId != null) CajaRepo.BloquearAbierta(cn, tx, n.SesionCajaId.Value);

                // Bloquea la venta: dos equipos no pueden devolver lo mismo a la vez
                if (cn.QueryFirstOrDefault<int?>("SELECT ID FROM VENTAS WHERE ID = @id FOR UPDATE WITH LOCK", new { id = n.VentaId }, tx) == null)
                    throw new ValidacionException("La venta no existe.");
                var venta = VentaRepo.Obtener(cn, tx, n.VentaId);
                var pagado = CalculoDevolucion.PagadoPorLinea(venta);
                var stock = new SortedDictionary<int, decimal>();
                foreach (var l in n.Lineas)
                {
                    var d = venta.Lineas.FirstOrDefault(x => x.Id == l.VentaDetalleId);
                    if (d == null) throw new ValidacionException("Uno de los productos no es de esta venta.");
                    if (l.Cantidad <= 0 || l.Cantidad != Math.Round(l.Cantidad, 3) || (!d.EsPeso && l.Cantidad != Math.Floor(l.Cantidad)))
                        throw new ValidacionException($"La cantidad a devolver de \"{d.Descripcion}\" no es válida.");
                    if (l.Cantidad > d.Disponible)
                        throw new ValidacionException($"De \"{d.Descripcion}\" solo se pueden devolver {d.Disponible:0.###}.");
                    l.Monto = CalculoDevolucion.Monto(pagado[d.Id], d.Cantidad, d.Devuelta, l.Cantidad);
                    stock.TryGetValue(d.ProductoId, out var antes);
                    stock[d.ProductoId] = antes + l.Cantidad * d.Factor;
                }

                n.MontoDevuelto = NotaCredito.MontoAEntregar(n.Total, n.MedioPago);
                bool fueACredito = venta.Pagos.Any(p => p.MedioPago == MediosPago.ACredito);
                if (n.MedioPago == MediosPago.ACredito && !fueACredito) throw new ValidacionException("Esa venta no fue a crédito: devuelva el dinero de otra forma.");
                if (fueACredito)
                {
                    // Si todavía debe, lo devuelto rebaja la deuda; no se le entrega dinero que no ha pagado
                    var cuenta = CreditoRepo.Bloquear(cn, tx, venta.ClienteId.Value);
                    if (n.MedioPago == MediosPago.ACredito && n.MontoDevuelto > cuenta.Deuda)
                        throw new ValidacionException($"El cliente debe {Clp.Formatear(cuenta.Deuda)}, menos que lo que devuelve: elija otra forma de devolver el dinero.");
                    if (n.MedioPago != MediosPago.ACredito && cuenta.Deuda >= n.Total)
                        throw new ValidacionException($"El cliente todavía debe {Clp.Formatear(cuenta.Deuda)}: elija \"A crédito\" para descontarlo de su deuda.");
                }
                if (efectivo)
                {
                    var hay = CajaRepo.Resumen(cn, tx, n.SesionCajaId.Value).EfectivoEsperado;
                    if (n.MontoDevuelto > hay)
                        throw new ValidacionException($"En la caja solo hay {Clp.Formatear(hay)} en efectivo y hay que devolver {Clp.Formatear(n.MontoDevuelto)}.");
                }

                // La mercadería vuelve a la bodega de la caja que la recibe
                int bodega = n.SesionCajaId.HasValue ? BodegaRepo.IdDeCaja(cn, tx, n.SesionCajaId.Value) : BodegaRepo.IdDeEsteEquipo(cn, tx);
                if (n.DevuelveStock)
                    foreach (var s in stock)
                    {
                        StockRepo.Bloquear(cn, tx, s.Key);
                        StockRepo.Mover(cn, tx, s.Key, bodega, s.Value);
                    }

                cn.Execute("UPDATE FOLIOS SET ULTIMO = ULTIMO + 1 WHERE TIPO = 'NOTA_CREDITO'", transaction: tx);
                n.Folio = cn.ExecuteScalar<int>("SELECT ULTIMO FROM FOLIOS WHERE TIPO = 'NOTA_CREDITO'", transaction: tx);
                n.Id = cn.ExecuteScalar<int>(
                    "INSERT INTO NOTAS_CREDITO (FOLIO, VENTA_ID, USUARIO_ID, SESION_CAJA_ID, MEDIO_PAGO, MOTIVO, DEVUELVE_STOCK, MONTO_DEVUELTO, EQUIPO_ID, BODEGA_ID) " +
                    "VALUES (@Folio, @VentaId, @autorizaId, @SesionCajaId, @MedioPago, @Motivo, @DevuelveStock, @MontoDevuelto, @equipo, @bodega) RETURNING ID",
                    new { n.Folio, n.VentaId, autorizaId, n.SesionCajaId, n.MedioPago, n.Motivo, n.DevuelveStock, n.MontoDevuelto, equipo = AuditoriaRepo.EquipoId(cn, tx), bodega }, tx);
                foreach (var l in n.Lineas)
                    cn.Execute("INSERT INTO NOTA_CREDITO_DETALLE (NOTA_CREDITO_ID, VENTA_DETALLE_ID, CANTIDAD) VALUES (@nota, @VentaDetalleId, @Cantidad)",
                        new { nota = n.Id, l.VentaDetalleId, l.Cantidad }, tx);
            });
        }

        public static NotaCredito Obtener(int id)
        {
            using (var cn = Db.Abrir())
            {
                var n = cn.QueryFirstOrDefault<NotaCredito>(
                    "SELECT n.ID, n.FOLIO, n.FECHA, n.VENTA_ID, v.FOLIO AS VENTA_FOLIO, v.IVA_PORCENTAJE, u.NOMBRE AS USUARIO_NOMBRE, n.SESION_CAJA_ID, " +
                    "n.MOTIVO, n.DEVUELVE_STOCK, n.MEDIO_PAGO, m.NOMBRE AS MEDIO_NOMBRE, n.MONTO_DEVUELTO, c.NOMBRE AS CLIENTE_NOMBRE, c.RUT AS CLIENTE_RUT " +
                    "FROM NOTAS_CREDITO n JOIN VENTAS v ON v.ID = n.VENTA_ID JOIN USUARIOS u ON u.ID = n.USUARIO_ID " +
                    "LEFT JOIN MEDIOS_PAGO m ON m.CODIGO = n.MEDIO_PAGO LEFT JOIN CLIENTES c ON c.ID = v.CLIENTE_ID WHERE n.ID = @id", new { id });
                if (n == null) return null;
                var venta = VentaRepo.Obtener(cn, null, n.VentaId);
                var pagado = CalculoDevolucion.PagadoPorLinea(venta);
                foreach (var x in cn.Query<(int linea, decimal cantidad, decimal previa)>(
                    "SELECT d.VENTA_DETALLE_ID, d.CANTIDAD, COALESCE((SELECT SUM(a.CANTIDAD) FROM NOTA_CREDITO_DETALLE a " +
                    "WHERE a.VENTA_DETALLE_ID = d.VENTA_DETALLE_ID AND a.NOTA_CREDITO_ID < d.NOTA_CREDITO_ID), 0) " +
                    "FROM NOTA_CREDITO_DETALLE d WHERE d.NOTA_CREDITO_ID = @id ORDER BY d.VENTA_DETALLE_ID", new { id }))
                {
                    var l = venta.Lineas.First(v => v.Id == x.linea);
                    n.Lineas.Add(new LineaNota
                    {
                        VentaDetalleId = l.Id, Descripcion = l.Descripcion, Cantidad = x.cantidad, EsPeso = l.EsPeso, AfectoIva = l.AfectoIva,
                        Monto = CalculoDevolucion.Monto(pagado[l.Id], l.Cantidad, x.previa, x.cantidad)
                    });
                }
                return n;
            }
        }

        /// <param name="usuarioId">Solo las de ventas o cajas de ese cajero; null = todas.</param>
        public static List<VentaResumen> Listar(DateTime desde, DateTime hasta, int? usuarioId, int? folio, int max = 1000)
        {
            var filtro = folio.HasValue ? "n.FOLIO = @folio "
                : "n.FECHA >= @desde AND n.FECHA < @hasta " + (usuarioId.HasValue ? "AND (s.USUARIO_ID = @usuarioId OR sc.USUARIO_ID = @usuarioId) " : "");
            using (var cn = Db.Abrir())
                return cn.Query<VentaResumen>(
                    $"SELECT FIRST {Math.Max(1, max)} n.ID, n.FOLIO, n.FECHA, u.NOMBRE AS CAJERO_NOMBRE, q.NOMBRE AS CAJA_NOMBRE, c.NOMBRE AS CLIENTE_NOMBRE, " +
                    "n.MONTO_DEVUELTO AS TOTAL, m.NOMBRE AS MEDIOS, v.FOLIO AS VENTA_FOLIO " +
                    "FROM NOTAS_CREDITO n JOIN VENTAS v ON v.ID = n.VENTA_ID JOIN SESIONES_CAJA s ON s.ID = v.SESION_CAJA_ID JOIN USUARIOS u ON u.ID = n.USUARIO_ID " +
                    "LEFT JOIN SESIONES_CAJA sc ON sc.ID = n.SESION_CAJA_ID LEFT JOIN CAJAS q ON q.ID = sc.CAJA_ID " +
                    "LEFT JOIN MEDIOS_PAGO m ON m.CODIGO = n.MEDIO_PAGO LEFT JOIN CLIENTES c ON c.ID = v.CLIENTE_ID " +
                    "WHERE " + filtro + "ORDER BY n.FECHA DESC, n.ID DESC",
                    new { desde = desde.Date, hasta = hasta.Date.AddDays(1), usuarioId, folio }).ToList();
        }
    }
}
