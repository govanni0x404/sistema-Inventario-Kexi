using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Kexi.Core
{
    public enum Alineacion { Izquierda, Centro, Derecha }

    /// <summary>Algo dibujado en una hoja, en milímetros desde arriba a la izquierda. En un texto, Y es la línea base.</summary>
    public class Trazo
    {
        public float X, Y, Ancho, Alto;
        /// <summary>0 = negro, 255 = blanco.</summary>
        public int Gris;
        /// <summary>null = rectángulo relleno, o imagen si la trae.</summary>
        public string Texto;
        public float Puntos;
        public bool Negrita;
        /// <summary>El lado que debe quedar justo si la letra de la pantalla mide un poco distinto.</summary>
        public Alineacion Alineacion;
        public ImagenTicket Imagen;
    }

    /// <summary>
    /// Documento tamaño carta. La vista previa, el PDF y la impresora usan estos mismos trazos, así siempre salen iguales.
    /// La letra es Helvetica (en Windows, Arial: mide lo mismo), que viene en todo lector de PDF.
    /// </summary>
    public class Hoja
    {
        public const float AnchoMm = 215.9f, AltoMm = 279.4f, MargenMm = 15f;
        private const float MmPorPunto = 25.4f / 72f, Pie = 12f;
        public static float Derecha => AnchoMm - MargenMm;
        public static float AnchoUtil => AnchoMm - 2 * MargenMm;

        public List<List<Trazo>> Paginas { get; } = new List<List<Trazo>> { new List<Trazo>() };
        /// <summary>Hasta dónde va escrita la página actual.</summary>
        public float Y { get; set; } = MargenMm;

        private List<Trazo> Actual => Paginas[Paginas.Count - 1];

        public void NuevaPagina()
        {
            Paginas.Add(new List<Trazo>());
            Y = MargenMm;
        }

        /// <summary>Pasa a otra página si no quedan esos milímetros.</summary>
        public bool Reservar(float alto)
        {
            if (Y + alto <= AltoMm - MargenMm - Pie) return false;
            NuevaPagina();
            return true;
        }

        // ---------------------------------------------------------------- Dibujar
        public void Rectangulo(float x, float y, float ancho, float alto, int gris = 0) => Actual.Add(new Trazo { X = x, Y = y, Ancho = ancho, Alto = alto, Gris = gris });
        public void Linea(float y, int gris = 170) => Rectangulo(MargenMm, y, AnchoUtil, 0.2f, gris);

        public void Texto(float x, float y, string texto, float puntos = 10, bool negrita = false, Alineacion a = Alineacion.Izquierda, int gris = 0)
        {
            texto = Limpiar(texto);
            if (texto.Length == 0) return;
            float ancho = Medir(texto, puntos, negrita);
            Actual.Add(new Trazo { X = a == Alineacion.Izquierda ? x : a == Alineacion.Centro ? x - ancho / 2 : x - ancho, Y = y, Ancho = ancho, Texto = texto, Puntos = puntos, Negrita = negrita, Alineacion = a, Gris = gris });
        }

        /// <summary>Escribe en Y, cortando por palabras, y baja.</summary>
        public void Parrafo(string texto, float puntos = 10, bool negrita = false, int gris = 0)
        {
            foreach (var l in Cortar(texto, AnchoUtil, puntos, negrita))
            {
                Reservar(puntos * 0.5f);
                Y += puntos * 0.5f;
                Texto(MargenMm, Y, l, puntos, negrita, gris: gris);
            }
        }

        /// <summary>Datos del negocio a la izquierda; a la derecha, el nombre del documento y sus datos.</summary>
        public void Encabezado(DatosNegocio n, string titulo, params string[] datos)
        {
            float x = MargenMm, y = MargenMm;
            if (n.Logo != null)
            {
                float f = Math.Min(24f / n.Logo.Alto, 40f / n.Logo.Ancho);
                Actual.Add(new Trazo { X = x, Y = y, Ancho = n.Logo.Ancho * f, Alto = n.Logo.Alto * f, Imagen = n.Logo });
                x += n.Logo.Ancho * f + 5;
            }
            float ancho = Derecha - 70 - x, izq = y;
            foreach (var l in Cortar(n.Nombre, ancho, 14, true)) Texto(x, izq += 6, l, 14, true);
            foreach (var dato in new[] { string.IsNullOrWhiteSpace(n.Rut) ? "" : "RUT: " + n.Rut, n.Giro, n.Direccion, string.IsNullOrWhiteSpace(n.Telefono) ? "" : "Tel: " + n.Telefono })
                foreach (var l in Cortar(dato, ancho, 9, false)) Texto(x, izq += 4.4f, l, 9, gris: 70);
            float der = y;
            foreach (var l in Cortar(titulo, 66, 15, true)) Texto(Derecha, der += 6, l, 15, true, Alineacion.Derecha);
            foreach (var d in datos) Texto(Derecha, der += 5, d, 10, a: Alineacion.Derecha, gris: 50);
            Y = Math.Max(Math.Max(izq, der), n.Logo == null ? 0 : y + 24) + 5;
            Linea(Y);
            Y += 3;
        }

        /// <param name="columnas">Título, parte del ancho que ocupa y si va a la derecha.</param>
        public void Tabla(IList<(string titulo, float peso, bool derecha)> columnas, IEnumerable<string[]> filas, float puntos = 9)
        {
            float total = columnas.Sum(c => c.peso);
            var anchos = columnas.Select(c => c.peso / total * AnchoUtil).ToArray();
            void Fila(IReadOnlyList<string[]> celdas, float y, bool negrita)
            {
                float x = MargenMm;
                for (int i = 0; i < anchos.Length; i++)
                {
                    for (int k = 0; k < celdas[i].Length; k++)
                        Texto(columnas[i].derecha ? x + anchos[i] - 1.5f : x + 1.5f, y + 4.2f + k * puntos * 0.45f, celdas[i][k], puntos, negrita, columnas[i].derecha ? Alineacion.Derecha : Alineacion.Izquierda);
                    x += anchos[i];
                }
            }
            void Titulos()
            {
                Rectangulo(MargenMm, Y, AnchoUtil, 6.5f, 228);
                Fila(columnas.Select(c => new[] { c.titulo }).ToList(), Y, true);
                Y += 6.5f;
            }
            Reservar(20);
            Titulos();
            foreach (var f in filas)
            {
                var celdas = f.Select((t, i) => Cortar(t, anchos[i] - 3, puntos, false).DefaultIfEmpty("").ToArray()).ToList();
                float alto = 2.4f + celdas.Max(c => c.Length) * puntos * 0.45f;
                if (Reservar(alto)) Titulos();
                Fila(celdas, Y, false);
                Y += alto;
                Linea(Y, 215);
            }
            Y += 3;
        }

        /// <summary>Texto y monto a la derecha de la hoja, para los totales.</summary>
        public void Total(string texto, string monto, bool grande = false)
        {
            float p = grande ? 13 : 10;
            Y += grande ? 7 : 5;
            Texto(Derecha - 45, Y, texto, p, grande, Alineacion.Derecha);
            Texto(Derecha - 1.5f, Y, monto, p, grande, Alineacion.Derecha);
        }

        /// <summary>Número de página abajo en todas. Se llama al final.</summary>
        public Hoja Terminar(string pie = null)
        {
            var ultima = Actual;
            for (int i = 0; i < Paginas.Count; i++)
            {
                var pagina = Paginas[i];
                Paginas.Add(pagina); // para que Texto escriba en ella
                if (pie != null) Texto(MargenMm, AltoMm - MargenMm, pie, 8, gris: 110);
                if (Paginas.Count > 2) Texto(Derecha, AltoMm - MargenMm, $"Página {i + 1} de {Paginas.Count - 1}", 8, a: Alineacion.Derecha, gris: 110);
                Paginas.RemoveAt(Paginas.Count - 1);
            }
            return this;
        }

        // ---------------------------------------------------------------- Medir
        private static readonly int[] Normal =
        {
            278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
            1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
            333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584
        };
        private static readonly int[] Gruesa =
        {
            278, 333, 474, 556, 556, 889, 722, 238, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 333, 333, 584, 584, 584, 611,
            975, 722, 722, 722, 722, 667, 611, 778, 722, 278, 556, 722, 611, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 333, 278, 333, 584, 556,
            333, 556, 611, 556, 611, 556, 333, 611, 611, 278, 278, 556, 278, 889, 611, 611, 611, 611, 389, 556, 333, 611, 556, 778, 556, 556, 500, 389, 280, 389, 584
        };

        public static float Medir(string texto, float puntos, bool negrita)
        {
            var tabla = negrita ? Gruesa : Normal;
            int suma = 0;
            foreach (var c in texto)
            {
                char b = c < 127 ? c : c == '°' ? '`' : c == '·' ? '.' : char.IsLetter(c) ? c.ToString().Normalize(NormalizationForm.FormD)[0] : '0'; // las letras con tilde miden igual que sin ella
                suma += b >= 32 && b < 127 ? tabla[b - 32] : 556;
            }
            return suma / 1000f * puntos * MmPorPunto;
        }

        public static IEnumerable<string> Cortar(string texto, float anchoMm, float puntos, bool negrita)
        {
            var actual = "";
            foreach (var palabra in Limpiar(texto).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = palabra;
                if (actual.Length > 0 && Medir(actual + " " + p, puntos, negrita) <= anchoMm) { actual += " " + p; continue; }
                if (actual.Length > 0) yield return actual;
                while (p.Length > 1 && Medir(p, puntos, negrita) > anchoMm)
                {
                    int n = p.Length - 1;
                    while (n > 1 && Medir(p.Substring(0, n), puntos, negrita) > anchoMm) n--;
                    yield return p.Substring(0, n);
                    p = p.Substring(n);
                }
                actual = p;
            }
            if (actual.Length > 0) yield return actual;
        }

        private static string Limpiar(string t) => (t ?? "").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();

        // ---------------------------------------------------------------- Documentos
        private static readonly CultureInfo Chile = CultureInfo.GetCultureInfo("es-CL");

        /// <param name="movs">Toda la cuenta, del más antiguo al más nuevo.</param>
        public static Hoja DeEstadoCuenta(EstadoCredito e, List<MovimientoCuenta> movs, DatosNegocio n)
        {
            // Desde la última vez que quedó en cero: lo anterior ya está pagado
            int desde = movs.FindLastIndex(m => m.Saldo == 0 && e.Deuda != 0) + 1;
            var h = new Hoja();
            h.Encabezado(n, "ESTADO DE CUENTA", "Al " + DateTime.Today.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture));
            h.Parrafo("Cliente: " + e.Nombre, 11, true);
            h.Parrafo("RUT: " + e.Rut);
            h.Y += 4;
            h.Tabla(new (string, float, bool)[] { ("Fecha", 24, false), ("Movimiento", 62, false), ("Vence", 24, false), ("Compra", 26, true), ("Pago", 26, true), ("Debe", 26, true) },
                movs.Skip(desde).Select(m => new[]
                {
                    m.Fecha.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture), m.Detalle, m.Vence?.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) ?? "",
                    m.Monto > 0 ? Clp.Formatear(m.Monto) : "", m.Monto < 0 ? Clp.Formatear(-m.Monto) : "", Clp.Formatear(m.Saldo)
                }));
            h.Reservar(24);
            if (e.Vencido > 0) h.Total("Atrasado", Clp.Formatear(e.Vencido));
            h.Total("TOTAL QUE DEBE", Clp.Formatear(e.Deuda), grande: true);
            if (desde > 0) { h.Y += 8; h.Parrafo("Se muestra desde la última vez que la cuenta quedó en $0.", 9, gris: 70); }
            return h.Terminar("Documento interno: no es boleta ni factura.");
        }

        public static Hoja DePedido(Pedido p, Proveedor pr, DatosNegocio n)
        {
            var h = new Hoja();
            h.Encabezado(n, "PEDIDO", "N° " + p.Numero, "Fecha: " + p.Fecha.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture));
            h.Parrafo("Proveedor: " + pr.Nombre + (pr.Rut == null ? "" : "   RUT: " + pr.Rut), 11, true);
            var contacto = string.Join("   ", new[] { pr.Contacto, pr.Telefono, pr.Email }.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (contacto.Length > 0) h.Parrafo(contacto);
            h.Parrafo("Pide: " + p.UsuarioNombre);
            if (p.Nota != null) h.Parrafo("Nota: " + p.Nota);
            h.Y += 4;
            h.Tabla(new (string, float, bool)[] { ("Código", 34, false), ("Producto", 84, false), ("Cantidad", 24, true), ("Costo neto", 24, true), ("Total", 26, true) }, p.Lineas.Select(l => new[]
            {
                l.CodigoBarras ?? "", l.Nombre, l.EsPeso ? l.Cantidad.ToString("0.000", Chile) + " kg" : l.Cantidad.ToString("#,0.###", Chile),
                l.CostoUnitario.HasValue ? Clp.Formatear(l.CostoUnitario.Value) : "", l.CostoUnitario.HasValue ? Clp.Formatear(l.Total) : ""
            }));
            h.Reservar(24);
            h.Total("TOTAL NETO", Clp.Formatear(p.Lineas.Sum(l => l.Total)), grande: true);
            h.Y += 8;
            h.Parrafo("Costos de referencia, sin IVA.", 9, gris: 70);
            return h.Terminar("Pedido a proveedor: documento interno.");
        }

        public static Hoja DeCotizacion(Preventa p, DatosNegocio n)
        {
            var h = new Hoja();
            h.Encabezado(n, "COTIZACIÓN", "N° " + p.Numero, "Fecha: " + p.Fecha.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture), "Válida hasta: " + p.ValidaHasta.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture));
            if (p.ClienteNombre != null) h.Parrafo($"Cliente: {p.ClienteNombre}   RUT: {p.ClienteRut}");
            h.Parrafo("Atendió: " + p.VendedorNombre);
            if (p.Nota != null) h.Parrafo("Nota: " + p.Nota);
            h.Y += 4;
            bool conDescuento = p.Lineas.Any(l => l.Descuento > 0);
            var columnas = new List<(string, float, bool)> { ("Producto", 90, false), ("Cantidad", 24, true), ("Precio", 24, true) };
            if (conDescuento) columnas.Add(("Descuento", 24, true));
            columnas.Add(("Total", 26, true));
            h.Tabla(columnas, p.Lineas.Select(l =>
            {
                var f = new List<string> { l.Descripcion, l.EsPeso ? l.Cantidad.ToString("0.000", Chile) + " kg" : l.Cantidad.ToString("#,0.###", Chile), Clp.Formatear(l.PrecioUnitario) };
                if (conDescuento) f.Add(l.Descuento > 0 ? Clp.Formatear(-l.Descuento) : "");
                f.Add(Clp.Formatear(l.Total));
                return f.ToArray();
            }));
            var t = p.Totales;
            h.Reservar(38);
            if (t.Descuento > 0)
            {
                h.Total("Subtotal", Clp.Formatear(t.Subtotal));
                h.Total("Descuento", Clp.Formatear(-t.Descuento));
            }
            if (t.Neto != 0) h.Total("Neto", Clp.Formatear(t.Neto));
            if (t.Iva != 0) h.Total($"IVA {p.IvaPorcentaje.ToString("0.##", Chile)}%", Clp.Formatear(t.Iva));
            if (t.Exento != 0) h.Total("Exento", Clp.Formatear(t.Exento));
            h.Total("TOTAL", Clp.Formatear(t.Total), grande: true);
            h.Y += 8;
            h.Parrafo("Precios en pesos chilenos, con IVA incluido. Sujeto a que haya stock al momento de comprar.", 9, gris: 70);
            return h.Terminar("Cotización: no es boleta ni factura.");
        }
    }
}
