using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>
    /// Reportes. No guardan nada: se calculan desde las ventas y las notas de crédito, con las mismas
    /// reglas de los comprobantes. Cada devolución cuenta en el día en que se hizo, no en el de la venta.
    /// </summary>
    public static class ReporteRepo
    {
        private class Linea
        {
            public int VentaId { get; set; }
            public DateTime Fecha { get; set; }
            public long DescuentoVenta { get; set; }
            public decimal IvaPorcentaje { get; set; }
            public int Id { get; set; }
            public int ProductoId { get; set; }
            public decimal Cantidad { get; set; }
            public decimal Factor { get; set; }
            public long PrecioUnitario { get; set; }
            public long Descuento { get; set; }
            public long CostoUnitario { get; set; }
            public bool AfectoIva { get; set; }
        }

        private class LineaDevuelta
        {
            public int NotaId { get; set; }
            public DateTime Fecha { get; set; }
            public bool DevuelveStock { get; set; }
            public int LineaId { get; set; }
            public decimal Cantidad { get; set; }
            public decimal Previa { get; set; }
        }

        private class ProductoReporte
        {
            public int Id { get; set; }
            public string Nombre { get; set; }
            public string CodigoBarras { get; set; }
            public string Categoria { get; set; }
            public bool EsPeso { get; set; }
            public decimal Stock { get; set; }
            public long Costo { get; set; }
            public long PrecioVenta { get; set; }
            public string Unidad => EsPeso ? "kg" : "un.";
        }

        private const string SelectLineas =
            "SELECT v.ID AS VENTA_ID, v.FECHA, v.DESCUENTO AS DESCUENTO_VENTA, v.IVA_PORCENTAJE, d.ID, d.PRODUCTO_ID, d.CANTIDAD, d.FACTOR, " +
            "d.PRECIO_UNITARIO, d.DESCUENTO, d.COSTO_UNITARIO, d.AFECTO_IVA FROM VENTAS v JOIN VENTA_DETALLE d ON d.VENTA_ID = v.ID ";

        private const string SelectProductos =
            "SELECT p.ID, p.NOMBRE, cp.CODIGO_BARRAS, c.NOMBRE AS CATEGORIA, (p.TIPO_VENTA = 'PESO') AS ES_PESO, " + ProductoRepo.StockTotal + " AS STOCK, p.COSTO, p.PRECIO_VENTA " +
            "FROM PRODUCTOS p LEFT JOIN CATEGORIAS c ON c.ID = p.CATEGORIA_ID " +
            "LEFT JOIN PRODUCTO_CODIGOS cp ON cp.PRODUCTO_ID = p.ID AND cp.ES_PRINCIPAL ";

        /// <summary>Todo lo vendido y devuelto entre dos días (ambos incluidos).</summary>
        public static List<MovimientoVenta> Movimientos(DateTime desde, DateTime hasta)
        {
            using (var cn = Db.Abrir())
            using (var tx = cn.BeginTransaction(IsolationLevel.Snapshot)) // una sola foto: aunque se venda mientras tanto, todo cuadra
                return Movimientos(cn, tx, desde, hasta);
        }

        private static List<MovimientoVenta> Movimientos(IDbConnection cn, IDbTransaction tx, DateTime desde, DateTime hasta)
        {
            var rango = new { desde = desde.Date, hasta = hasta.Date.AddDays(1) };
            var r = new List<MovimientoVenta>();

            foreach (var venta in cn.Query<Linea>(SelectLineas + "WHERE v.FECHA >= @desde AND v.FECHA < @hasta", rango, tx).GroupBy(l => l.VentaId))
            {
                var pagado = Pagado(venta);
                var movs = venta.OrderBy(l => l.Id).Select(l => new MovimientoVenta
                {
                    Fecha = l.Fecha, DocumentoId = l.VentaId, VentaId = l.VentaId, ProductoId = l.ProductoId, AfectoIva = l.AfectoIva,
                    Unidades = l.Cantidad * l.Factor, Total = pagado[l.Id],
                    Costo = Redondear(l.Cantidad * l.Factor * l.CostoUnitario), SinCosto = l.CostoUnitario == 0
                }).ToList();
                MovimientoVenta.RepartirIva(movs, venta.First().IvaPorcentaje);
                r.AddRange(movs);
            }

            // Para saber cuánto se devolvió hay que mirar la venta original completa, aunque sea de otro mes
            var origen = new Dictionary<int, (Linea linea, long pagado)>();
            foreach (var venta in cn.Query<Linea>(SelectLineas +
                "JOIN (SELECT DISTINCT n.VENTA_ID FROM NOTAS_CREDITO n WHERE n.FECHA >= @desde AND n.FECHA < @hasta) x ON x.VENTA_ID = v.ID", rango, tx).GroupBy(l => l.VentaId))
            {
                var pagado = Pagado(venta);
                foreach (var l in venta) origen[l.Id] = (l, pagado[l.Id]);
            }
            foreach (var nota in cn.Query<LineaDevuelta>(
                "SELECT n.ID AS NOTA_ID, n.FECHA, n.DEVUELVE_STOCK, d.VENTA_DETALLE_ID AS LINEA_ID, d.CANTIDAD, " +
                "COALESCE((SELECT SUM(a.CANTIDAD) FROM NOTA_CREDITO_DETALLE a WHERE a.VENTA_DETALLE_ID = d.VENTA_DETALLE_ID AND a.NOTA_CREDITO_ID < n.ID), 0) AS PREVIA " +
                "FROM NOTAS_CREDITO n JOIN NOTA_CREDITO_DETALLE d ON d.NOTA_CREDITO_ID = n.ID " +
                "WHERE n.FECHA >= @desde AND n.FECHA < @hasta", rango, tx).GroupBy(l => l.NotaId))
            {
                var movs = nota.OrderBy(d => d.LineaId).Select(d =>
                {
                    var (l, pagado) = origen[d.LineaId];
                    return new MovimientoVenta
                    {
                        Fecha = d.Fecha, EsNota = true, DocumentoId = d.NotaId, VentaId = l.VentaId, ProductoId = l.ProductoId, AfectoIva = l.AfectoIva,
                        Unidades = -d.Cantidad * l.Factor, Total = -CalculoDevolucion.Monto(pagado, l.Cantidad, d.Previa, d.Cantidad),
                        Costo = d.DevuelveStock ? -Redondear(d.Cantidad * l.Factor * l.CostoUnitario) : 0, SinCosto = l.CostoUnitario == 0
                    };
                }).ToList();
                MovimientoVenta.RepartirIva(movs, origen[nota.First().LineaId].linea.IvaPorcentaje);
                r.AddRange(movs);
            }
            return r;
        }

        /// <summary>Ventas de cada día para el inicio, con las mismas cifras que el reporte "Ventas por día". Incluye los días sin ventas.</summary>
        public static List<TotalDia> TotalesPorDia(DateTime desde, DateTime hasta)
        {
            var porDia = Movimientos(desde, hasta).ToLookup(m => m.Fecha.Date);
            var r = new List<TotalDia>();
            for (var d = desde.Date; d <= hasta.Date; d = d.AddDays(1))
                r.Add(new TotalDia
                {
                    Dia = d, Ventas = porDia[d].Where(m => !m.EsNota).Select(m => m.DocumentoId).Distinct().Count(),
                    Devuelto = -porDia[d].Where(m => m.EsNota).Sum(m => m.Total), Total = porDia[d].Sum(m => m.Total)
                });
            return r;
        }

        public static Reporte VentasPorDia(DateTime desde, DateTime hasta)
        {
            var r = Nuevo("Ventas por día", desde, hasta);
            r.Columnas.AddRange(new[]
            {
                new ColumnaReporte("Día", TipoColumna.Fecha, 11), new ColumnaReporte("Ventas", TipoColumna.Entero, 8),
                new ColumnaReporte("Vendido", TipoColumna.Pesos, 12), new ColumnaReporte("Devuelto", TipoColumna.Pesos, 12),
                new ColumnaReporte("Total", TipoColumna.Pesos, 12), new ColumnaReporte("Neto", TipoColumna.Pesos, 12),
                new ColumnaReporte("IVA", TipoColumna.Pesos, 12), new ColumnaReporte("Exento", TipoColumna.Pesos, 12),
                new ColumnaReporte("Ganancia", TipoColumna.Pesos, 12)
            });
            var movs = Movimientos(desde, hasta);
            object[] Fila(object dia, ICollection<MovimientoVenta> g) => new[]
            {
                dia, g.Where(m => !m.EsNota).Select(m => m.DocumentoId).Distinct().Count(),
                g.Where(m => !m.EsNota).Sum(m => m.Total), g.Where(m => m.EsNota).Sum(m => m.Total), g.Sum(m => m.Total),
                g.Where(m => m.AfectoIva).Sum(m => m.SinIva), g.Sum(m => m.Iva), g.Where(m => !m.AfectoIva).Sum(m => m.Total),
                g.Sum(m => m.Ganancia)
            };
            foreach (var g in movs.GroupBy(m => m.Fecha.Date).OrderBy(g => g.Key)) r.Filas.Add(Fila(g.Key, g.ToList()));
            r.Totales = Fila("Total", movs);
            r.Notas.Add("Las devoluciones se restan el día en que se hicieron. No incluye el redondeo del efectivo a $10.");
            NotaGanancia(r, movs);
            return r;
        }

        private class DatosVenta
        {
            public int Id { get; set; }
            public string Cajero { get; set; }
            public string Vendedor { get; set; }
            public string Bodega { get; set; }
            public string Caja { get; set; }
            public string Lista { get; set; }
            public string Cliente { get; set; }
        }

        private static readonly string[] DiasSemana = { "Domingo", "Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado" };

        /// <summary>Las mismas cifras de "Ventas por día", juntadas de otra forma. Lo devuelto se resta a quien hizo la venta.</summary>
        public static Reporte VentasPor(AgruparVentas por, DateTime desde, DateTime hasta)
        {
            var (titulo, columna) = por == AgruparVentas.Cajero ? ("Ventas por cajero", "Cajero") : por == AgruparVentas.Vendedor ? ("Ventas por vendedor", "Vendedor") : por == AgruparVentas.Hora ? ("Ventas por hora", "Hora")
                : por == AgruparVentas.DiaSemana ? ("Ventas por día de la semana", "Día") : por == AgruparVentas.Bodega ? ("Ventas por bodega", "Bodega") : por == AgruparVentas.Lista ? ("Ventas por lista de precios", "Lista de precios")
                : por == AgruparVentas.Cliente ? ("Ventas por cliente", "Cliente") : por == AgruparVentas.Categoria ? ("Ventas por categoría", "Categoría") : por == AgruparVentas.Caja ? ("Ventas por caja", "Caja") : ("Ventas por proveedor", "Proveedor");
            var r = Nuevo(titulo, desde, hasta);
            r.Columnas.AddRange(new[]
            {
                new ColumnaReporte(columna, TipoColumna.Texto, 30), new ColumnaReporte("Ventas", TipoColumna.Entero, 8), new ColumnaReporte("Vendido", TipoColumna.Pesos, 12), new ColumnaReporte("Devuelto", TipoColumna.Pesos, 12),
                new ColumnaReporte("Total", TipoColumna.Pesos, 12), new ColumnaReporte("Parte", TipoColumna.Porcentaje, 8), new ColumnaReporte("Promedio por venta", TipoColumna.Pesos, 13),
                new ColumnaReporte("Sin IVA", TipoColumna.Pesos, 12), new ColumnaReporte("Ganancia", TipoColumna.Pesos, 12)
            });
            List<MovimientoVenta> movs;
            var ventas = new Dictionary<int, DatosVenta>();
            var productos = new Dictionary<int, string>();
            using (var cn = Db.Abrir())
            using (var tx = cn.BeginTransaction(IsolationLevel.Snapshot))
            {
                movs = Movimientos(cn, tx, desde, hasta);
                if (por == AgruparVentas.Categoria || por == AgruparVentas.Proveedor)
                    productos = cn.Query<(int id, string nombre)>(por == AgruparVentas.Categoria ? "SELECT p.ID, c.NOMBRE FROM PRODUCTOS p LEFT JOIN CATEGORIAS c ON c.ID = p.CATEGORIA_ID"
                        : "SELECT p.ID, c.NOMBRE FROM PRODUCTOS p LEFT JOIN PROVEEDORES c ON c.ID = p.PROVEEDOR_ID", transaction: tx).ToDictionary(p => p.id, p => p.nombre);
                else if (por != AgruparVentas.Hora && por != AgruparVentas.DiaSemana)
                {
                    const string datos = "SELECT v.ID, u.NOMBRE AS CAJERO, COALESCE(pu.NOMBRE, u.NOMBRE) AS VENDEDOR, b.NOMBRE AS BODEGA, q.NOMBRE AS CAJA, l.NOMBRE AS LISTA, c.NOMBRE || COALESCE(' (' || c.RUT || ')', '') AS CLIENTE FROM VENTAS v " +
                        "JOIN SESIONES_CAJA s ON s.ID = v.SESION_CAJA_ID JOIN USUARIOS u ON u.ID = s.USUARIO_ID JOIN CAJAS q ON q.ID = s.CAJA_ID JOIN BODEGAS b ON b.ID = v.BODEGA_ID LEFT JOIN PREVENTAS p ON p.ID = v.PREVENTA_ID LEFT JOIN USUARIOS pu ON pu.ID = p.USUARIO_ID " +
                        "LEFT JOIN LISTAS_PRECIOS l ON l.ID = v.LISTA_ID LEFT JOIN CLIENTES c ON c.ID = v.CLIENTE_ID ";
                    var rango = new { desde = desde.Date, hasta = hasta.Date.AddDays(1) };
                    foreach (var v in cn.Query<DatosVenta>(datos + "WHERE v.FECHA >= @desde AND v.FECHA < @hasta", rango, tx)
                        .Concat(cn.Query<DatosVenta>(datos + "JOIN (SELECT DISTINCT n.VENTA_ID FROM NOTAS_CREDITO n WHERE n.FECHA >= @desde AND n.FECHA < @hasta) x ON x.VENTA_ID = v.ID", rango, tx))) ventas[v.Id] = v;
                }
            }
            string Grupo(MovimientoVenta m)
            {
                switch (por)
                {
                    case AgruparVentas.Hora: return $"{m.Fecha:HH}:00 a {m.Fecha:HH}:59";
                    case AgruparVentas.DiaSemana: return DiasSemana[(int)m.Fecha.DayOfWeek];
                    case AgruparVentas.Categoria: return productos[m.ProductoId] ?? "(Sin categoría)";
                    case AgruparVentas.Proveedor: return productos[m.ProductoId] ?? "(Sin proveedor)";
                    case AgruparVentas.Cajero: return ventas[m.VentaId].Cajero;
                    case AgruparVentas.Vendedor: return ventas[m.VentaId].Vendedor;
                    case AgruparVentas.Caja: return ventas[m.VentaId].Caja;
                    case AgruparVentas.Bodega: return ventas[m.VentaId].Bodega;
                    case AgruparVentas.Lista: return ventas[m.VentaId].Lista ?? "Precio normal";
                    default: return ventas[m.VentaId].Cliente ?? "(Sin cliente)";
                }
            }
            long todo = movs.Sum(m => m.Total);
            object[] Fila(string nombre, ICollection<MovimientoVenta> g)
            {
                int n = g.Where(m => !m.EsNota).Select(m => m.DocumentoId).Distinct().Count();
                long vendido = g.Where(m => !m.EsNota).Sum(m => m.Total), total = g.Sum(m => m.Total);
                return new object[] { nombre, n, vendido, g.Where(m => m.EsNota).Sum(m => m.Total), total, todo <= 0 ? null : (object)Math.Round((decimal)total / todo, 4), n == 0 ? null : (object)Redondear((decimal)vendido / n), g.Sum(m => m.SinIva), g.Sum(m => m.Ganancia) };
            }
            var grupos = movs.GroupBy(Grupo);
            grupos = por == AgruparVentas.Hora ? grupos.OrderBy(g => g.Key, StringComparer.Ordinal) : por == AgruparVentas.DiaSemana ? grupos.OrderBy(g => (Array.IndexOf(DiasSemana, g.Key) + 6) % 7)
                : grupos.OrderByDescending(g => g.Sum(m => m.Total)).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase);
            foreach (var g in grupos) r.Filas.Add(Fila(g.Key, g.ToList()));
            r.Totales = Fila("Total", movs);
            r.Notas.Add(por == AgruparVentas.Hora || por == AgruparVentas.DiaSemana ? "Las devoluciones se restan en el momento en que se hicieron." : por == AgruparVentas.Categoria || por == AgruparVentas.Proveedor
                ? "Una venta con productos de varios grupos se cuenta en cada uno: por eso las cantidades de ventas pueden sumar más que el total." : "Las devoluciones se restan el día en que se hicieron, a quien corresponde la venta original.");
            if (por == AgruparVentas.Vendedor) r.Notas.Add("Vendedor: quien armó la preventa; si no hubo, quien cobró.");
            NotaGanancia(r, movs);
            return r;
        }

        /// <summary>Cómo pagaron, y cuánto dinero entró contando los abonos.</summary>
        public static Reporte MediosDePago(DateTime desde, DateTime hasta)
        {
            var r = Nuevo("Medios de pago", desde, hasta);
            r.Columnas.AddRange(new[]
            {
                new ColumnaReporte("Medio de pago", TipoColumna.Texto, 24), new ColumnaReporte("Pagos", TipoColumna.Entero, 8), new ColumnaReporte("Ventas", TipoColumna.Pesos, 13), new ColumnaReporte("Devuelto", TipoColumna.Pesos, 13),
                new ColumnaReporte("Total de ventas", TipoColumna.Pesos, 14), new ColumnaReporte("Abonos de clientes", TipoColumna.Pesos, 14), new ColumnaReporte("Dinero que entró", TipoColumna.Pesos, 15)
            });
            var rango = new { desde = desde.Date, hasta = hasta.Date.AddDays(1) };
            using (var cn = Db.Abrir())
            using (var tx = cn.BeginTransaction(IsolationLevel.Snapshot))
            {
                var medios = cn.Query<(string codigo, string nombre)>("SELECT CODIGO, NOMBRE FROM MEDIOS_PAGO", transaction: tx).ToList();
                Dictionary<string, (int n, long monto)> Sumar(string sql) => cn.Query<(string medio, int n, long monto)>(sql, rango, tx).ToDictionary(x => x.medio, x => (x.n, x.monto));
                var ventas = Sumar("SELECT p.MEDIO_PAGO, CAST(COUNT(*) AS INTEGER), SUM(p.MONTO) FROM VENTAS v JOIN VENTA_PAGOS p ON p.VENTA_ID = v.ID WHERE v.FECHA >= @desde AND v.FECHA < @hasta GROUP BY p.MEDIO_PAGO");
                var notas = Sumar("SELECT COALESCE(MEDIO_PAGO, 'EFECTIVO'), CAST(COUNT(*) AS INTEGER), COALESCE(SUM(MONTO_DEVUELTO), 0) FROM NOTAS_CREDITO WHERE FECHA >= @desde AND FECHA < @hasta GROUP BY 1");
                var abonos = Sumar("SELECT MEDIO_PAGO, CAST(COUNT(*) AS INTEGER), SUM(PAGADO) FROM ABONOS WHERE FECHA >= @desde AND FECHA < @hasta AND ANULADO_EN IS NULL GROUP BY MEDIO_PAGO");
                (int n, long monto) De(Dictionary<string, (int, long)> d, string m) => d.TryGetValue(m, out var x) ? x : (0, 0);
                foreach (var m in medios.Where(m => ventas.ContainsKey(m.codigo) || notas.ContainsKey(m.codigo) || abonos.ContainsKey(m.codigo)).OrderByDescending(m => De(ventas, m.codigo).monto))
                {
                    long v = De(ventas, m.codigo).monto, d = De(notas, m.codigo).monto, a = De(abonos, m.codigo).monto;
                    r.Filas.Add(new object[] { m.nombre, De(ventas, m.codigo).n, v, -d, v - d, a, m.codigo == MediosPago.ACredito ? 0L : v - d + a });
                }
            }
            r.Totales = new object[] { "Total" }.Concat(new object[] { r.Filas.Sum(f => (int)f[1]) }).Concat(Enumerable.Range(2, 5).Select(i => (object)r.Filas.Sum(f => (long)f[i]))).ToArray();
            r.Notas.Add("Una venta pagada de dos formas cuenta en las dos. El efectivo ya está redondeado a $10, por eso puede no ser idéntico a \"Resumen de ventas\".");
            r.Notas.Add("Lo vendido a crédito no es dinero que entró: entra cuando el cliente abona. No incluye los ingresos ni retiros de la caja.");
            return r;
        }

        /// <summary>Quién debe en este momento.</summary>
        public static Reporte Creditos()
        {
            var r = new Reporte { Titulo = "Crédito de clientes", Periodo = "Al " + DateTime.Now.ToString("dd-MM-yyyy HH:mm") };
            r.Columnas.AddRange(new[]
            {
                new ColumnaReporte("Cliente", TipoColumna.Texto, 32), new ColumnaReporte("RUT", TipoColumna.Texto, 13), new ColumnaReporte("Teléfono", TipoColumna.Texto, 14), new ColumnaReporte("Debe", TipoColumna.Pesos, 12),
                new ColumnaReporte("Atrasado", TipoColumna.Pesos, 12), new ColumnaReporte("Límite", TipoColumna.Pesos, 12), new ColumnaReporte("Puede comprar", TipoColumna.Pesos, 13), new ColumnaReporte("Último abono", TipoColumna.FechaHora, 16)
            });
            var clientes = CreditoRepo.Listar(todos: true);
            foreach (var c in clientes) r.Filas.Add(new object[] { c.Nombre, c.Rut, c.Telefono, c.Deuda, c.Vencido, (object)c.Limite, c.Limite == null ? null : (object)c.Disponible, (object)c.UltimoAbono });
            r.Totales = new object[] { "Total", null, null, clientes.Sum(c => c.Deuda), clientes.Sum(c => c.Vencido), null, null, null };
            r.Notas.Add("Clientes con crédito o que deben algo. Atrasado: lo que ya pasó su fecha de pago, después de descontar los abonos.");
            return r;
        }

        public static Reporte ProductosMasVendidos(DateTime desde, DateTime hasta)
        {
            var r = Nuevo("Productos más vendidos", desde, hasta);
            r.Columnas.AddRange(new[]
            {
                new ColumnaReporte("Producto", TipoColumna.Texto, 38), new ColumnaReporte("Código", TipoColumna.Texto, 15),
                new ColumnaReporte("Categoría", TipoColumna.Texto, 16), new ColumnaReporte("Cantidad", TipoColumna.Cantidad, 10),
                new ColumnaReporte("Unidad", TipoColumna.Texto, 7), new ColumnaReporte("Total", TipoColumna.Pesos, 12),
                new ColumnaReporte("Sin IVA", TipoColumna.Pesos, 12), new ColumnaReporte("Costo", TipoColumna.Pesos, 12),
                new ColumnaReporte("Ganancia", TipoColumna.Pesos, 12), new ColumnaReporte("Margen", TipoColumna.Porcentaje, 8)
            });
            List<MovimientoVenta> movs;
            Dictionary<int, ProductoReporte> productos;
            using (var cn = Db.Abrir())
            using (var tx = cn.BeginTransaction(IsolationLevel.Snapshot))
            {
                movs = Movimientos(cn, tx, desde, hasta);
                productos = cn.Query<ProductoReporte>(SelectProductos, transaction: tx).ToDictionary(p => p.Id);
            }
            foreach (var g in movs.GroupBy(m => m.ProductoId).OrderByDescending(g => g.Sum(m => m.Total)).ThenBy(g => productos[g.Key].Nombre))
            {
                var p = productos[g.Key];
                r.Filas.Add(new object[] { p.Nombre, p.CodigoBarras, p.Categoria, g.Sum(m => m.Unidades), p.Unidad }.Concat(Dinero(g.ToList())).ToArray());
            }
            r.Totales = new object[] { "Total", null, null, null, null }.Concat(Dinero(movs)).ToArray();
            r.Notas.Add("Ya están restadas las devoluciones. Los packs se cuentan en unidades.");
            NotaGanancia(r, movs);
            return r;
        }

        /// <summary>Total, sin IVA, costo, ganancia y margen. Sin costo conocido, los tres últimos quedan vacíos.</summary>
        private static object[] Dinero(ICollection<MovimientoVenta> g)
        {
            var conCosto = g.Where(m => !m.SinCosto).ToList();
            long ganancia = conCosto.Sum(m => m.Ganancia), baseMargen = conCosto.Sum(m => m.SinIva);
            return new object[]
            {
                g.Sum(m => m.Total), g.Sum(m => m.SinIva), conCosto.Count == 0 ? null : (object)conCosto.Sum(m => m.Costo),
                conCosto.Count == 0 ? null : (object)ganancia, baseMargen <= 0 ? null : (object)Math.Round((decimal)ganancia / baseMargen, 4)
            };
        }

        /// <summary>Lo que vale la mercadería que hay en este momento.</summary>
        public static Reporte ValorInventario()
        {
            var r = new Reporte { Titulo = "Valor del inventario", Periodo = "Al " + DateTime.Now.ToString("dd-MM-yyyy HH:mm") };
            r.Columnas.AddRange(new[]
            {
                new ColumnaReporte("Producto", TipoColumna.Texto, 38), new ColumnaReporte("Código", TipoColumna.Texto, 15),
                new ColumnaReporte("Categoría", TipoColumna.Texto, 16), new ColumnaReporte("Stock", TipoColumna.Cantidad, 10),
                new ColumnaReporte("Unidad", TipoColumna.Texto, 7), new ColumnaReporte("Costo neto", TipoColumna.Pesos, 11),
                new ColumnaReporte("Valor al costo", TipoColumna.Pesos, 14), new ColumnaReporte("Precio venta", TipoColumna.Pesos, 12),
                new ColumnaReporte("Valor a la venta", TipoColumna.Pesos, 15)
            });
            List<ProductoReporte> productos;
            using (var cn = Db.Abrir())
                productos = cn.Query<ProductoReporte>(SelectProductos + "WHERE " + ProductoRepo.StockTotal + " <> 0 ORDER BY p.NOMBRE").ToList();
            long costo = 0, venta = 0;
            foreach (var p in productos)
            {
                // Un stock negativo es un error por corregir, no mercadería: vale $0
                var hay = Math.Max(0, p.Stock);
                long c = Redondear(hay * p.Costo), v = Redondear(hay * p.PrecioVenta);
                costo += c;
                venta += v;
                r.Filas.Add(new object[] { p.Nombre, p.CodigoBarras, p.Categoria, p.Stock, p.Unidad, p.Costo == 0 ? null : (object)p.Costo,
                    p.Costo == 0 ? null : (object)c, p.PrecioVenta, v });
            }
            r.Totales = new object[] { "Total", null, null, null, null, null, costo, null, venta };
            r.Notas.Add("El costo es sin IVA y el precio de venta es con IVA.");
            int sinCosto = productos.Count(p => p.Costo == 0 && p.Stock > 0), negativos = productos.Count(p => p.Stock < 0);
            if (sinCosto > 0) r.Notas.Add($"{sinCosto} producto(s) no tienen costo: no suman en \"Valor al costo\". Puede escribirlo en Productos (F3).");
            if (negativos > 0) r.Notas.Add($"{negativos} producto(s) tienen stock negativo: valen $0. Corríjalos con un conteo (F9).");
            return r;
        }

        /// <summary>Lo que se perdió, al costo que tenía ese día. Incluye lo que faltó o sobró al contar.</summary>
        public static Reporte Mermas(DateTime desde, DateTime hasta)
        {
            var r = Nuevo("Mermas y pérdidas", desde, hasta);
            r.Columnas.AddRange(new[]
            {
                new ColumnaReporte("Motivo", TipoColumna.Texto, 22), new ColumnaReporte("Producto", TipoColumna.Texto, 38), new ColumnaReporte("Código", TipoColumna.Texto, 15),
                new ColumnaReporte("Categoría", TipoColumna.Texto, 16), new ColumnaReporte("Cantidad", TipoColumna.Cantidad, 10), new ColumnaReporte("Unidad", TipoColumna.Texto, 7),
                new ColumnaReporte("Pérdida al costo", TipoColumna.Pesos, 14)
            });
            List<(string motivo, int producto, decimal cantidad, long costo)> filas;
            Dictionary<int, ProductoReporte> productos;
            using (var cn = Db.Abrir())
            using (var tx = cn.BeginTransaction(IsolationLevel.Snapshot))
            {
                filas = cn.Query<(string, int, decimal, long)>("SELECT CASE WHEN t.SIGNO <> 0 THEN t.NOMBRE WHEN d.CANTIDAD < 0 THEN 'Faltó al contar' ELSE 'Sobró al contar' END, " +
                    "d.PRODUCTO_ID, -d.CANTIDAD, COALESCE(d.COSTO_UNITARIO, p.COSTO) FROM INVENTARIO_DOCUMENTOS h JOIN TIPOS_INVENTARIO t ON t.CODIGO = h.TIPO " +
                    "JOIN INVENTARIO_DETALLE d ON d.DOCUMENTO_ID = h.ID JOIN PRODUCTOS p ON p.ID = d.PRODUCTO_ID " +
                    "WHERE h.FECHA >= @desde AND h.FECHA < @hasta AND (t.ES_PERDIDA OR t.CODIGO IN ('CONTEO', 'TOMA'))", new { desde = desde.Date, hasta = hasta.Date.AddDays(1) }, tx).ToList();
                productos = cn.Query<ProductoReporte>(SelectProductos, transaction: tx).ToDictionary(p => p.Id);
            }
            foreach (var g in filas.GroupBy(f => (f.motivo, f.producto)).Select(g => (g.Key, cantidad: g.Sum(f => f.cantidad), costo: g.Sum(f => Redondear(f.cantidad * f.costo))))
                .OrderByDescending(g => g.costo).ThenBy(g => productos[g.Key.producto].Nombre))
            {
                var p = productos[g.Key.producto];
                r.Filas.Add(new object[] { g.Key.motivo.Trim(), p.Nombre, p.CodigoBarras, p.Categoria, g.cantidad, p.Unidad, g.costo });
            }
            r.Totales = new object[] { "Total", null, null, null, null, null, filas.Sum(f => Redondear(f.cantidad * f.costo)) };
            r.Notas.Add("Costo neto (sin IVA) que tenía el producto ese día. Lo que sobró al contar se resta.");
            r.Notas.Add("No incluye las devoluciones a proveedores, las otras salidas ni el inventario puesto en 0.");
            int n = filas.Where(f => f.costo == 0).Select(f => f.producto).Distinct().Count();
            if (n > 0) r.Notas.Add($"{n} producto(s) no tienen costo: suman $0.");
            return r;
        }

        /// <summary>Lo que se regaló: cuánto costó y cuánto se habría cobrado.</summary>
        public static Reporte Cortesias(DateTime desde, DateTime hasta)
        {
            var r = Nuevo("Cortesías", desde, hasta);
            r.Columnas.AddRange(new[]
            {
                new ColumnaReporte("Fecha", TipoColumna.FechaHora, 16), new ColumnaReporte("N°", TipoColumna.Texto, 9), new ColumnaReporte("Motivo", TipoColumna.Texto, 24), new ColumnaReporte("Cliente", TipoColumna.Texto, 22),
                new ColumnaReporte("Producto", TipoColumna.Texto, 34), new ColumnaReporte("Cantidad", TipoColumna.Cantidad, 10), new ColumnaReporte("Costo", TipoColumna.Pesos, 12),
                new ColumnaReporte("Valor de venta", TipoColumna.Pesos, 13), new ColumnaReporte("Autorizó", TipoColumna.Texto, 18)
            });
            long costo = 0, valor = 0;
            using (var cn = Db.Abrir())
                foreach (var f in cn.Query<FilaCortesia>("SELECT h.FECHA, c.FOLIO, m.NOMBRE AS MOTIVO, k.NOMBRE AS CLIENTE, p.NOMBRE AS PRODUCTO, -d.CANTIDAD AS CANTIDAD, COALESCE(d.COSTO_UNITARIO, 0) AS COSTO, d.VALOR_VENTA, a.NOMBRE AS AUTORIZA " +
                    "FROM CORTESIAS c JOIN INVENTARIO_DOCUMENTOS h ON h.ID = c.DOCUMENTO_ID JOIN MOTIVOS_CORTESIA m ON m.ID = c.MOTIVO_ID JOIN USUARIOS a ON a.ID = c.AUTORIZA_ID LEFT JOIN CLIENTES k ON k.ID = c.CLIENTE_ID " +
                    "JOIN INVENTARIO_DETALLE d ON d.DOCUMENTO_ID = h.ID JOIN PRODUCTOS p ON p.ID = d.PRODUCTO_ID WHERE h.FECHA >= @desde AND h.FECHA < @hasta ORDER BY h.FECHA DESC, d.ID", new { desde = desde.Date, hasta = hasta.Date.AddDays(1) }))
                {
                    long c = Redondear(f.Cantidad * f.Costo);
                    costo += c;
                    valor += f.ValorVenta;
                    r.Filas.Add(new object[] { f.Fecha, f.Folio.ToString("000000"), f.Motivo, f.Cliente, f.Producto, f.Cantidad, c, f.ValorVenta, f.Autoriza });
                }
            r.Totales = new object[] { null, "Total", null, null, null, null, costo, valor, null };
            r.Notas.Add("Costo: neto (sin IVA), el que tenía el producto ese día. Valor de venta: lo que se habría cobrado, con IVA.");
            r.Notas.Add("No suma a las ventas ni resta en la ganancia de los otros reportes. Un regalo puede pagar IVA: consúltelo con su contador.");
            return r;
        }

        private class FilaCortesia
        {
            public DateTime Fecha { get; set; }
            public int Folio { get; set; }
            public string Motivo { get; set; }
            public string Cliente { get; set; }
            public string Producto { get; set; }
            public decimal Cantidad { get; set; }
            public long Costo { get; set; }
            public long ValorVenta { get; set; }
            public string Autoriza { get; set; }
        }

        internal static Reporte Nuevo(string titulo, DateTime desde, DateTime hasta)
        {
            if (desde.Date > hasta.Date) throw new ValidacionException("La fecha \"Desde\" debe ser anterior a \"Hasta\".");
            return new Reporte
            {
                Titulo = titulo,
                Periodo = desde.Date == hasta.Date ? $"{desde:dd-MM-yyyy}" : $"Del {desde:dd-MM-yyyy} al {hasta:dd-MM-yyyy}"
            };
        }

        private static void NotaGanancia(Reporte r, List<MovimientoVenta> movs)
        {
            r.Notas.Add("Ganancia = venta sin IVA menos el costo que tenía el producto al venderlo.");
            int n = movs.Where(m => m.SinCosto).Select(m => m.ProductoId).Distinct().Count();
            if (n > 0) r.Notas.Add($"{n} producto(s) se vendieron sin tener costo: no cuentan en la ganancia.");
        }

        private static Dictionary<int, long> Pagado(IEnumerable<Linea> venta)
        {
            var v = new Venta { Descuento = venta.First().DescuentoVenta };
            foreach (var l in venta)
                v.Lineas.Add(new LineaVenta { Id = l.Id, Cantidad = l.Cantidad, PrecioUnitario = l.PrecioUnitario, Descuento = l.Descuento, AfectoIva = l.AfectoIva });
            return CalculoDevolucion.PagadoPorLinea(v);
        }

        private static long Redondear(decimal x) => (long)Math.Round(x, 0, MidpointRounding.AwayFromZero);
    }
}
