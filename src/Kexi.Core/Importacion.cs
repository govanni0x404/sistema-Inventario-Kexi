using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Kexi.Core
{
    public enum EstadoImportacion { Nuevo, Actualiza, SinCambios, Error }

    /// <summary>Un producto leído de la planilla. null = la celda está vacía: en un producto que ya existe no se cambia.</summary>
    public class FilaImportacion
    {
        public int Fila { get; set; }
        public string CodigoBarras { get; set; } = "";
        public string Nombre { get; set; }
        public string Categoria { get; set; }
        public string Proveedor { get; set; }
        public string TipoVenta { get; set; }
        public long? Costo { get; set; }
        public long? PrecioVenta { get; set; }
        public bool? AfectoIva { get; set; }
        public decimal? StockMinimo { get; set; }
        /// <summary>Solo se usa en productos nuevos.</summary>
        public decimal? Stock { get; set; }

        /// <summary>Producto que ya existe en Kexi; null = se crea.</summary>
        public int? ProductoId { get; set; }
        public EstadoImportacion Estado { get; set; }
        /// <summary>Qué cambia, qué revisar o por qué no se puede importar.</summary>
        public string Detalle { get; set; } = "";

        public void Falla(string motivo)
        {
            Detalle = Estado == EstadoImportacion.Error ? Detalle + " " + motivo : motivo;
            Estado = EstadoImportacion.Error;
        }
    }

    public class PlanillaProductos
    {
        public List<FilaImportacion> Filas { get; } = new List<FilaImportacion>();
        /// <summary>Títulos de la planilla que Kexi no reconoce.</summary>
        public List<string> ColumnasSinUsar { get; } = new List<string>();
        /// <summary>Títulos reconocidos, con el dato al que corresponden.</summary>
        public List<string> ColumnasUsadas { get; } = new List<string>();
    }

    /// <summary>Entiende una planilla de productos: busca los títulos y convierte cada fila.</summary>
    public static class LectorProductos
    {
        private const int Codigo = 0, Nombre = 1, Categoria = 2, Proveedor = 3, Tipo = 4, Costo = 5, Precio = 6, Iva = 7, Minimo = 8, Stock = 9;

        /// <summary>Títulos que se crean en la plantilla y al exportar, en el mismo orden que las constantes.</summary>
        public static readonly string[] Titulos =
        {
            "Código de barras", "Nombre", "Categoría", "Proveedor", "Se vende", "Costo neto (sin IVA)", "Precio venta (con IVA)", "Afecto a IVA", "Stock mínimo", "Stock"
        };

        // Otros nombres comunes para cada dato, del más claro al menos claro
        private static readonly string[][] Sinonimos =
        {
            new[] { "codigo de barras", "codigo de barra", "codigo barras", "codigo barra", "cod barras", "cod barra", "ean 13", "ean13", "ean", "codigo", "cod" },
            new[] { "nombre", "nombre producto", "nombre del producto", "producto", "articulo", "descripcion", "detalle" },
            new[] { "categoria", "familia", "rubro", "departamento" },
            new[] { "proveedor" },
            new[] { "se vende", "tipo de venta", "tipo venta", "unidad de medida", "unidad" },
            new[] { "costo neto sin iva", "costo neto", "costo sin iva", "costo", "costo unitario", "precio costo", "precio de costo", "precio compra", "precio de compra" },
            new[] { "precio venta con iva", "precio venta", "precio de venta", "precio con iva", "precio", "pvp", "precio unitario" },
            new[] { "afecto a iva", "afecto iva", "afecto" },
            new[] { "stock minimo", "minimo", "stock critico" },
            new[] { "stock inicial", "stock actual", "stock", "existencia", "existencias", "cantidad", "saldo" }
        };

        public static PlanillaProductos Interpretar(List<FilaExcel> filas)
        {
            int[] col = null;
            int inicio = 0;
            for (; inicio < Math.Min(filas.Count, 20); inicio++)
            {
                col = BuscarColumnas(filas[inicio]);
                if ((col[Codigo] >= 0 || col[Nombre] >= 0) && col.Count(c => c >= 0) >= 2) break;
                col = null;
            }
            if (col == null)
                throw new ValidacionException("No encontré los títulos de las columnas. La primera fila debe tener al menos \"Nombre\" y \"Precio venta\". Puede partir desde la plantilla.");

            var p = new PlanillaProductos();
            var titulos = filas[inicio];
            for (int i = 0; i < titulos.Celdas.Count; i++)
            {
                if (titulos[i].Vacia) continue;
                int campo = Array.IndexOf(col, i);
                var t = titulos[i].ToString().Trim();
                if (campo < 0) p.ColumnasSinUsar.Add(t);
                else p.ColumnasUsadas.Add(Normalizar(t) == Normalizar(Titulos[campo]) ? Titulos[campo] : $"{Titulos[campo]} (de \"{t}\")");
            }
            foreach (var f in filas.Skip(inicio + 1))
                if (col.Any(c => c >= 0 && !f[c].Vacia))
                    p.Filas.Add(Convertir(f, col));
            if (p.Filas.Count == 0) throw new ValidacionException("La planilla no tiene productos: solo están los títulos.");
            MarcarRepetidos(p.Filas);
            return p;
        }

        private static int[] BuscarColumnas(FilaExcel f)
        {
            var titulos = f.Celdas.Select(c => c.Numero.HasValue ? "" : Normalizar(c.Texto)).ToList();
            var usadas = new HashSet<int>();
            return Sinonimos.Select(nombres =>
            {
                foreach (var n in nombres)
                {
                    int i = titulos.IndexOf(n);
                    if (i >= 0 && usadas.Add(i)) return i;
                }
                return -1;
            }).ToArray();
        }

        /// <summary>Minúsculas, sin tildes ni signos: "Código  de Barras:" → "codigo de barras".</summary>
        public static string Normalizar(string s)
        {
            var r = new StringBuilder();
            foreach (var c in (s ?? "").Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (char.IsLetterOrDigit(c)) r.Append(char.ToLowerInvariant(c));
                else if (r.Length > 0 && r[r.Length - 1] != ' ') r.Append(' ');
            }
            return r.ToString().Trim();
        }

        private static FilaImportacion Convertir(FilaExcel f, int[] col)
        {
            var r = new FilaImportacion { Fila = f.Numero };
            r.CodigoBarras = LeerCodigo(f[col[Codigo]], r);
            r.Nombre = LeerTexto(f[col[Nombre]], 150, "El nombre", r);
            r.Categoria = LeerTexto(f[col[Categoria]], 80, "La categoría", r);
            r.Proveedor = LeerTexto(f[col[Proveedor]], 150, "El proveedor", r);
            r.TipoVenta = LeerTipo(f[col[Tipo]], r);
            r.Costo = LeerPesos(f[col[Costo]], "costo", r);
            r.PrecioVenta = LeerPesos(f[col[Precio]], "precio", r);
            r.AfectoIva = LeerSiNo(f[col[Iva]], r);
            r.StockMinimo = LeerCantidad(f[col[Minimo]], "stock mínimo", r);
            r.Stock = LeerCantidad(f[col[Stock]], "stock", r);
            return r;
        }

        private static string LeerTexto(Celda c, int max, string campo, FilaImportacion r)
        {
            if (c.Vacia) return null;
            var t = Regex.Replace(c.ToString(), @"\s+", " ").Trim();
            if (t.Length > max) { r.Falla($"{campo} supera {max} letras."); return t.Substring(0, max); }
            return t;
        }

        private static string LeerCodigo(Celda c, FilaImportacion r)
        {
            if (c.Vacia) return "";
            if (c.Numero is decimal n)
            {
                if (n == 0) return "";
                if (n < 0 || n != Math.Floor(n)) { r.Falla("El código de barras no es válido."); return ""; }
                // Excel solo recuerda 15 cifras: el resto las cambia por ceros
                if (n >= 1_000_000_000_000_000m) { r.Falla("El código de barras es muy largo y Excel lo cambió. En Excel, ponga esa columna como Texto y escríbalo de nuevo."); return ""; }
                return n.ToString("0", CultureInfo.InvariantCulture);
            }
            var t = c.Texto.Trim().TrimStart('\'').Trim();
            if (Regex.IsMatch(t, @"^\d+([.,]\d+)?[eE]\+?\d+$"))
            {
                r.Falla($"Excel cambió el código de barras a \"{t}\" y se perdieron números. Guarde como .xlsx en vez de .csv.");
                return "";
            }
            if (t.Length > 30) { r.Falla("El código de barras supera 30 letras."); return ""; }
            return t.Trim('0').Length == 0 ? "" : t;
        }

        private static string LeerTipo(Celda c, FilaImportacion r)
        {
            if (c.Vacia) return null;
            switch (Normalizar(c.ToString()))
            {
                case "unidad": case "unidades": case "por unidad": case "un": case "und": case "unid": case "uni": case "u": case "c u":
                    return TiposVenta.Unidad;
                case "kg": case "kgs": case "kilo": case "kilos": case "por kg": case "por kilo": case "peso": case "granel": case "a granel": case "a granel por kilo":
                    return TiposVenta.Peso;
            }
            r.Falla($"\"Se vende\" debe decir Unidad o Kg (dice \"{c}\").");
            return null;
        }

        private static bool? LeerSiNo(Celda c, FilaImportacion r)
        {
            if (c.Vacia) return null;
            switch (Normalizar(c.ToString()))
            {
                case "si": case "s": case "x": case "1": case "afecto": case "19": case "true": case "verdadero": return true;
                case "no": case "n": case "0": case "exento": case "false": case "falso": return false;
            }
            r.Falla($"\"Afecto a IVA\" debe decir Sí o No (dice \"{c}\").");
            return null;
        }

        /// <summary>Pesos sin decimales. Acepta 1500, 1.500, $1.500 y 1500,4 (redondea).</summary>
        private static long? LeerPesos(Celda c, string campo, FilaImportacion r)
        {
            if (c.Vacia) return null;
            decimal? v = c.Numero;
            if (v == null)
            {
                var t = Regex.Replace(c.Texto, @"[\s$]", "");
                if (Regex.IsMatch(t, @"^\d+$") || Regex.IsMatch(t, @"^\d{1,3}(\.\d{3})+$") || Regex.IsMatch(t, @"^\d{1,3}(,\d{3})+$"))
                    t = t.Replace(".", "").Replace(",", "");
                else if (Regex.IsMatch(t, @"^(\d+|\d{1,3}(\.\d{3})+),\d{1,2}$")) t = t.Replace(".", "").Replace(',', '.');
                else if (!Regex.IsMatch(t, @"^\d+\.\d{1,2}$")) t = null;
                if (decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d)) v = d;
            }
            if (v == null) { r.Falla($"El {campo} no es un número (dice \"{c}\")."); return null; }
            if (v < 0) { r.Falla($"El {campo} no puede ser negativo."); return null; }
            if (v > 999_999_999) { r.Falla($"El {campo} es demasiado grande."); return null; }
            return (long)Math.Round(v.Value, 0, MidpointRounding.AwayFromZero);
        }

        private static decimal? LeerCantidad(Celda c, string campo, FilaImportacion r)
        {
            if (c.Vacia) return null;
            decimal? v = c.Numero;
            if (v == null)
            {
                var t = Regex.Replace(c.Texto, @"\s", "");
                // En un texto, "1.500" puede ser mil quinientos o un kilo y medio: mejor preguntar que adivinar
                if (Regex.IsMatch(t, @"^[1-9]\d{0,2}[.,]\d{3}$")) { r.Falla($"El {campo} \"{t}\" es dudoso: escriba {t.Replace(".", "").Replace(",", "")} o {t.Substring(0, t.Length - 3).TrimEnd('.', ',')},{t.Substring(t.Length - 3).TrimEnd('0').PadRight(1, '0')}."); return null; }
                if (Regex.IsMatch(t, @"^\d{1,3}(\.\d{3}){2,}$")) t = t.Replace(".", "");
                if (Regex.IsMatch(t, @"^-?\d+([.,]\d+)?$") && decimal.TryParse(t.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var d)) v = d;
            }
            if (v == null) { r.Falla($"El {campo} no es un número (dice \"{c}\")."); return null; }
            if (v < 0) { r.Falla($"El {campo} no puede ser negativo."); return null; }
            if (v > 999_999) { r.Falla($"El {campo} es demasiado grande."); return null; }
            return Math.Round(v.Value, 3, MidpointRounding.AwayFromZero);
        }

        private static void MarcarRepetidos(List<FilaImportacion> filas)
        {
            var vistos = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var f in filas)
            {
                var clave = f.CodigoBarras.Length > 0 ? "C" + f.CodigoBarras : f.Nombre != null ? "N" + f.Nombre.ToUpperInvariant() : null;
                if (clave == null) continue;
                if (vistos.TryGetValue(clave, out var otra)) f.Falla($"Está repetido: es igual al de la fila {otra}.");
                else vistos[clave] = f.Fila;
            }
        }

        /// <summary>Planilla vacía con los títulos correctos.</summary>
        public static Reporte Plantilla() => NuevaPlanilla("Una fila por producto. Obligatorios: Nombre y Precio venta. Sin código de barras, Kexi crea uno. \"Se vende\": Unidad o Kg.");

        public static Reporte NuevaPlanilla(string ayuda)
        {
            var r = new Reporte { Titulo = "Productos", Periodo = ayuda };
            var tipos = new[] { TipoColumna.Texto, TipoColumna.Texto, TipoColumna.Texto, TipoColumna.Texto, TipoColumna.Texto, TipoColumna.Pesos, TipoColumna.Pesos, TipoColumna.Texto, TipoColumna.Cantidad, TipoColumna.Cantidad };
            var anchos = new[] { 18, 40, 18, 22, 10, 20, 21, 12, 13, 12 };
            for (int i = 0; i < Titulos.Length; i++) r.Columnas.Add(new ColumnaReporte(Titulos[i], tipos[i], anchos[i]));
            return r;
        }
    }
}
