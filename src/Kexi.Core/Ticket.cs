using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Kexi.Core
{
    /// <summary>Datos del negocio que van en el encabezado del comprobante.</summary>
    public class DatosNegocio
    {
        public string Nombre = "", Rut = "", Giro = "", Direccion = "", Telefono = "", MensajePie = "";
        /// <summary>Logo sobre fondo blanco, o null.</summary>
        public ImagenTicket Logo;
    }

    /// <summary>Imagen en grises, un byte por punto (0 = negro, 255 = blanco), de arriba a abajo.</summary>
    public class ImagenTicket
    {
        public int Ancho, Alto;
        public byte[] Gris;
    }

    public class LineaTicket
    {
        public string Texto = "";
        public bool Negrita;
        /// <summary>Letra al doble: cada carácter ocupa dos columnas.</summary>
        public bool Grande;
    }

    /// <summary>
    /// Documento para impresora térmica: líneas de texto de ancho fijo.
    /// La vista previa, el PDF y la impresora usan estas mismas líneas, así siempre salen iguales.
    /// </summary>
    public class Ticket
    {
        /// <summary>Ancho de cada carácter: 1,5 mm (el estándar de las impresoras de 58 y 80 mm).</summary>
        public const float MmPorColumna = 1.5f;
        public const float MmPorLinea = 3.6f;

        public int AnchoPapelMm { get; }
        public int Columnas { get; }
        public float MargenMm => (AnchoPapelMm - Columnas * MmPorColumna) / 2f;
        public float AltoMm => 8f + (Logo == null ? 0 : LogoAltoMm + EspacioLogoMm) + Lineas.Sum(l => l.Grande ? MmPorLinea * 2 : MmPorLinea);
        /// <summary>Va arriba, centrado, antes de la primera línea.</summary>
        public ImagenTicket Logo { get; private set; }
        public float LogoAnchoMm { get; private set; }
        public float LogoAltoMm { get; private set; }
        public const float EspacioLogoMm = 2f;
        public List<LineaTicket> Lineas { get; } = new List<LineaTicket>();

        private static readonly CultureInfo Chile = CultureInfo.GetCultureInfo("es-CL");

        public Ticket(int anchoPapelMm)
        {
            AnchoPapelMm = anchoPapelMm == 58 ? 58 : 80;
            Columnas = AnchoPapelMm == 58 ? 32 : 48;
        }

        public static Ticket DeVenta(Venta v, DatosNegocio n, int anchoPapelMm)
        {
            var t = new Ticket(anchoPapelMm);
            var tot = v.Totales;

            t.Encabezado(n);
            t.Centro("COMPROBANTE INTERNO", negrita: true);
            t.Centro("N° " + v.Folio.ToString("000000"), negrita: true);
            t.Centro("No válido como boleta ni factura");
            t.Separador();
            t.Par("Fecha:", v.Fecha.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture));
            t.Par("Cajero:", v.CajeroNombre);
            t.Par("Caja:", v.EquipoNombre);
            if (v.VendedorNombre != null) t.Par("Vendedor:", v.VendedorNombre);
            t.Cliente(v.ClienteNombre, v.ClienteRut);
            t.Separador();

            t.Productos(v.Lineas);

            if (tot.Descuento > 0)
            {
                t.Par("Subtotal", Clp.Formatear(tot.Subtotal));
                t.Par("Descuento", Clp.Formatear(-tot.Descuento));
            }
            t.Par("TOTAL", Clp.Formatear(tot.Total), negrita: true, grande: true);
            if (tot.Neto != 0 || tot.Iva != 0)
            {
                t.Par("Neto", Clp.Formatear(tot.Neto));
                t.Par($"IVA {v.IvaPorcentaje.ToString("0.##", Chile)}%", Clp.Formatear(tot.Iva));
            }
            if (tot.Exento != 0) t.Par("Exento", Clp.Formatear(tot.Exento));
            t.Separador();

            foreach (var p in v.Pagos)
            {
                t.Par(p.MedioNombre, Clp.Formatear(p.Monto));
                if (p.Recibido.HasValue)
                {
                    t.Par("  Recibido", Clp.Formatear(p.Recibido.Value));
                    t.Par("  Vuelto", Clp.Formatear(p.Vuelto), negrita: true);
                }
            }
            if (v.CreditoVence.HasValue) t.Par("  Pagar antes del", v.CreditoVence.Value.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture), negrita: true);
            if (v.Redondeo != 0) t.Par("Redondeo (Ley 20.956)", Clp.Formatear(v.Redondeo));
            if (!string.IsNullOrWhiteSpace(n.MensajePie))
            {
                t.Lineas.Add(new LineaTicket());
                t.Centro(n.MensajePie);
            }
            if (v.CreditoVence.HasValue) t.Firma();
            return t;
        }

        /// <summary>Papel que el vendedor le entrega al cliente para que pague en la caja.</summary>
        public static Ticket DePreventa(Preventa p, DatosNegocio n, int anchoPapelMm)
        {
            var t = new Ticket(anchoPapelMm);
            t.Encabezado(n);
            t.Centro(p.Tipo == TiposPreventa.Espera ? "VENTA EN ESPERA" : "PREVENTA", negrita: true);
            t.Centro(p.Codigo, negrita: true, grande: true);
            t.Centro("Presente este número en la caja");
            t.Separador();
            t.Par("Fecha:", p.Fecha.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture));
            t.Par("Vendedor:", p.VendedorNombre);
            t.Cliente(p.ClienteNombre, p.ClienteRut);
            if (p.Nota != null) t.Izquierda("Nota: " + p.Nota);
            t.Separador();
            t.Productos(p.Lineas);
            var tot = p.Totales;
            if (tot.Descuento > 0)
            {
                t.Par("Subtotal", Clp.Formatear(tot.Subtotal));
                t.Par("Descuento", Clp.Formatear(-tot.Descuento));
            }
            t.Par("TOTAL", Clp.Formatear(tot.Total), negrita: true, grande: true);
            t.Separador();
            t.Centro("Todavía no está pagado");
            t.Centro("No válido como boleta ni factura");
            return t;
        }

        private void Productos(IEnumerable<LineaVenta> lineas)
        {
            foreach (var l in lineas)
            {
                Izquierda(l.Descripcion);
                var cant = l.EsPeso ? l.Cantidad.ToString("0.000", Chile) + " kg" : l.Cantidad.ToString("0.###", Chile);
                Par($"  {cant} x {Clp.Formatear(l.PrecioUnitario)}", Clp.Formatear(l.Bruto));
                if (l.Descuento > 0) Par("  Descuento", Clp.Formatear(-l.Descuento));
            }
            Separador();
        }

        public static Ticket DeNotaCredito(NotaCredito c, DatosNegocio n, int anchoPapelMm)
        {
            var t = new Ticket(anchoPapelMm);
            t.Encabezado(n);
            t.Centro("NOTA DE CRÉDITO INTERNA", negrita: true);
            t.Centro("N° " + c.Folio.ToString("000000"), negrita: true);
            t.Centro("No válida como documento tributario");
            t.Separador();
            t.Par("Fecha:", c.Fecha.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture));
            t.Par("Del comprobante:", "N° " + c.VentaFolio.ToString("000000"));
            t.Par("Autorizó:", c.UsuarioNombre);
            t.Cliente(c.ClienteNombre, c.ClienteRut);
            t.Separador();
            foreach (var l in c.Lineas)
            {
                t.Izquierda(l.Descripcion);
                t.Par("  Devuelve " + (l.EsPeso ? l.Cantidad.ToString("0.000", Chile) + " kg" : l.Cantidad.ToString("0.###", Chile)), Clp.Formatear(l.Monto));
            }
            t.Separador();
            t.Par("TOTAL", Clp.Formatear(c.Total), negrita: true, grande: true);
            c.DesglosarIva(out var neto, out var iva);
            if (neto != 0 || iva != 0)
            {
                t.Par("Neto", Clp.Formatear(neto));
                t.Par($"IVA {c.IvaPorcentaje.ToString("0.##", Chile)}%", Clp.Formatear(iva));
            }
            if (c.Exento != 0) t.Par("Exento", Clp.Formatear(c.Exento));
            t.Separador();
            t.Izquierda(c.MedioPago == MediosPago.ACredito ? "Se descuenta de su deuda:" : "Dinero devuelto:");
            t.Par("  " + c.MedioNombre, Clp.Formatear(c.MontoDevuelto), negrita: true);
            t.Izquierda("Motivo: " + c.Motivo);
            t.Firma();
            return t;
        }

        public static Ticket DeCortesia(Cortesia c, DatosNegocio n, int anchoPapelMm)
        {
            var t = new Ticket(anchoPapelMm);
            t.Encabezado(n);
            t.Centro("ENTREGA POR CORTESÍA", negrita: true);
            t.Centro("N° " + c.Folio.ToString("000000"), negrita: true);
            t.Centro("No válida como documento tributario");
            t.Separador();
            t.Par("Fecha:", c.Fecha.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture));
            t.Par("Entregó:", c.UsuarioNombre);
            t.Par("Autorizó:", c.AutorizaNombre);
            t.Cliente(c.ClienteNombre, c.ClienteRut);
            t.Izquierda("Motivo: " + c.MotivoNombre);
            if (c.Nota != null) t.Izquierda("Nota: " + c.Nota);
            t.Separador();
            foreach (var l in c.Lineas)
            {
                t.Izquierda(l.Descripcion);
                t.Par("  " + (l.EsPeso ? l.Cantidad.ToString("0.000", Chile) + " kg" : l.Cantidad.ToString("0.###", Chile)), "Regalo");
            }
            t.Separador();
            t.Par("A PAGAR", Clp.Formatear(0), negrita: true, grande: true);
            t.Firma();
            return t;
        }

        public static Ticket DeAbono(Abono a, DatosNegocio n, int anchoPapelMm)
        {
            var t = new Ticket(anchoPapelMm);
            t.Encabezado(n);
            t.Centro("COMPROBANTE DE ABONO", negrita: true);
            t.Centro("N° " + a.Folio.ToString("000000"), negrita: true);
            if (a.AnuladoEn.HasValue) t.Centro("ANULADO", negrita: true, grande: true);
            t.Separador();
            t.Par("Fecha:", a.Fecha.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture));
            t.Par("Recibió:", a.UsuarioNombre);
            t.Cliente(a.ClienteNombre, a.ClienteRut);
            t.Separador();
            t.Par("ABONO", Clp.Formatear(a.Monto), negrita: true, grande: true);
            t.Par(a.MedioNombre, Clp.Formatear(a.Pagado));
            if (a.Pagado != a.Monto) t.Par("Redondeo (Ley 20.956)", Clp.Formatear(a.Pagado - a.Monto));
            if (a.Nota != null) t.Izquierda("Nota: " + a.Nota);
            t.Separador();
            if (!a.AnuladoEn.HasValue) t.Par("Queda debiendo", Clp.Formatear(a.SaldoDespues), negrita: true);
            return t;
        }

        public static Ticket DeMovimientoCaja(MovimientoCaja m, DatosNegocio n, int anchoPapelMm)
        {
            var t = new Ticket(anchoPapelMm);
            t.Encabezado(n);
            t.Centro(m.EsIngreso ? "INGRESO DE EFECTIVO" : "RETIRO DE EFECTIVO", negrita: true);
            t.Separador();
            t.Par("Fecha:", m.Fecha.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture));
            t.Par("Caja:", m.EquipoNombre);
            t.Par("Lo hizo:", m.UsuarioNombre);
            t.Izquierda("Motivo: " + m.Motivo);
            t.Separador();
            t.Par("MONTO", Clp.Formatear(m.Monto), negrita: true, grande: true);
            t.Firma("Firma");
            return t;
        }

        public static Ticket DeCierre(CierreCaja c, DatosNegocio n, int anchoPapelMm)
        {
            string Hora(DateTime f) => f.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture);
            var t = new Ticket(anchoPapelMm);
            var r = c.Resumen;
            t.Encabezado(n);
            t.Centro(c.CerradaEn == null ? "CAJA ABIERTA" : "CIERRE DE CAJA", negrita: true);
            t.Separador();
            t.Par("Caja:", c.EquipoNombre);
            t.Par("Cajero:", c.UsuarioNombre);
            t.Par("Abierta:", Hora(c.AbiertaEn));
            if (c.CerradaEn.HasValue)
            {
                t.Par("Cerrada:", Hora(c.CerradaEn.Value));
                if (c.CerradaPor != null && c.CerradaPor != c.UsuarioNombre) t.Par("La cerró:", c.CerradaPor);
            }
            t.Separador();
            t.Par($"VENTAS ({r.CantidadVentas})", Clp.Formatear(r.TotalVentas), negrita: true);
            foreach (var (nombre, monto) in new[] { ("Efectivo", r.Efectivo), ("Tarjeta de débito", r.Debito), ("Tarjeta de crédito", r.Credito), ("Transferencia", r.Transferencia), ("A crédito", r.ACredito) })
                if (monto != 0) t.Par("  " + nombre, Clp.Formatear(monto));
            if (r.AbonosOtros != 0) t.Par("Abonos sin efectivo", Clp.Formatear(r.AbonosOtros));
            if (r.DevueltoOtros != 0) t.Par("Devuelto sin efectivo", Clp.Formatear(-r.DevueltoOtros));
            t.Separador();
            t.Par("EFECTIVO", "", negrita: true);
            t.Par("  Monto inicial", Clp.Formatear(r.MontoInicial));
            t.Par("  Ventas", Clp.Formatear(r.Efectivo));
            if (r.AbonosEfectivo != 0) t.Par("  Abonos", Clp.Formatear(r.AbonosEfectivo));
            if (r.DevueltoEfectivo != 0) t.Par("  Devoluciones", Clp.Formatear(-r.DevueltoEfectivo));
            foreach (var m in c.Movimientos) { t.Izquierda("  " + m.Motivo); t.Par("", Clp.Formatear(m.EsIngreso ? m.Monto : -m.Monto)); }
            t.Par("Debe haber", Clp.Formatear(r.EfectivoEsperado), negrita: true);
            if (c.Contado == null) return t;
            t.Par("Contado", Clp.Formatear(c.Contado.Value), negrita: true);
            t.Par("Diferencia", c.TextoDiferencia, negrita: true);
            if (c.Conteo.Count > 0)
            {
                t.Separador();
                foreach (var (valor, cantidad) in c.Conteo) t.Par($"  {cantidad} x {Clp.Formatear(valor)}", Clp.Formatear((long)valor * cantidad));
            }
            if (c.Observacion != null) { t.Separador(); t.Izquierda("Observación: " + c.Observacion); }
            t.Firma("Firma del cajero");
            return t;
        }

        private void Firma(string texto = "Firma del cliente")
        {
            for (int i = 0; i < 3; i++) Lineas.Add(new LineaTicket());
            Centro(new string('_', 24));
            Centro(texto);
        }

        private void Encabezado(DatosNegocio n)
        {
            if (n.Logo != null)
            {
                // Lo más grande que quepa en 18 mm de alto y el 70 % del ancho útil
                float f = Math.Min(18f / n.Logo.Alto, Columnas * MmPorColumna * 0.7f / n.Logo.Ancho);
                Logo = n.Logo;
                LogoAnchoMm = n.Logo.Ancho * f;
                LogoAltoMm = n.Logo.Alto * f;
            }
            Centro(n.Nombre, negrita: true, grande: true);
            if (!string.IsNullOrWhiteSpace(n.Rut)) Centro("RUT: " + n.Rut);
            Centro(n.Giro);
            Centro(n.Direccion);
            if (!string.IsNullOrWhiteSpace(n.Telefono)) Centro("Tel: " + n.Telefono);
            Separador();
        }

        private void Cliente(string nombre, string rut)
        {
            if (string.IsNullOrWhiteSpace(nombre)) return;
            Izquierda("Cliente: " + nombre);
            Par("RUT:", rut);
        }

        public void Separador() => Lineas.Add(new LineaTicket { Texto = new string('-', Columnas) });

        public void Izquierda(string texto)
        {
            foreach (var l in Cortar(texto, Columnas)) Lineas.Add(new LineaTicket { Texto = l });
        }

        public void Centro(string texto, bool negrita = false, bool grande = false)
        {
            int ancho = grande ? Columnas / 2 : Columnas;
            foreach (var l in Cortar(texto, ancho))
                Lineas.Add(new LineaTicket { Texto = new string(' ', (ancho - l.Length) / 2) + l, Negrita = negrita, Grande = grande });
        }

        /// <summary>Texto a la izquierda y valor a la derecha. Si no caben, se recorta el texto, nunca el valor.</summary>
        public void Par(string izquierda, string derecha, bool negrita = false, bool grande = false)
        {
            izquierda = izquierda ?? ""; derecha = derecha ?? "";
            int ancho = grande ? Columnas / 2 : Columnas;
            if (derecha.Length > ancho) derecha = derecha.Substring(0, ancho);
            int libre = Math.Max(0, ancho - derecha.Length - 1);
            if (izquierda.Length > libre) izquierda = izquierda.Substring(0, libre);
            Lineas.Add(new LineaTicket { Texto = izquierda + new string(' ', ancho - izquierda.Length - derecha.Length) + derecha, Negrita = negrita, Grande = grande });
        }

        /// <summary>Corta por palabras; una palabra más larga que la línea se parte.</summary>
        internal static IEnumerable<string> Cortar(string texto, int ancho)
        {
            var actual = "";
            foreach (var palabra in (texto ?? "").Split(new[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = palabra;
                if (actual.Length > 0 && actual.Length + 1 + p.Length <= ancho) { actual += " " + p; continue; }
                if (actual.Length > 0) yield return actual;
                while (p.Length > ancho) { yield return p.Substring(0, ancho); p = p.Substring(ancho); }
                actual = p;
            }
            if (actual.Length > 0) yield return actual;
        }
    }
}
