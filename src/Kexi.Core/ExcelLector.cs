using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace Kexi.Core
{
    /// <summary>Contenido de una celda. Numero solo viene si Excel la guardó como número (no como texto).</summary>
    public struct Celda
    {
        public string Texto;
        public decimal? Numero;
        public bool Vacia => Numero == null && string.IsNullOrWhiteSpace(Texto);
        public override string ToString() => Numero?.ToString("0.######", CultureInfo.InvariantCulture) ?? Texto ?? "";
    }

    public class FilaExcel
    {
        /// <summary>El mismo número de fila que se ve en Excel.</summary>
        public int Numero;
        public List<Celda> Celdas = new List<Celda>();
        public Celda this[int col] => col >= 0 && col < Celdas.Count ? Celdas[col] : default;
    }

    /// <summary>Lee la primera hoja de un .xlsx, o un .csv, sin necesitar Excel instalado.</summary>
    public static class ExcelLector
    {
        public const int MaximoFilas = 50_000;
        private const int MaximoColumnas = 100;
        private const long MaximoXml = 300L * 1024 * 1024; // un archivo dañado o malicioso podría inflarse sin fin
        private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string RelEstricto = "http://purl.oclc.org/ooxml/officeDocument/relationships";

        public static List<FilaExcel> Leer(string ruta)
        {
            byte[] datos;
            try
            {
                // ReadWrite: así se puede leer aunque esté abierto en Excel
                using (var f = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (f.Length > 50 * 1024 * 1024) throw new ValidacionException("El archivo es demasiado grande (más de 50 MB).");
                    using (var ms = new MemoryStream())
                    {
                        f.CopyTo(ms);
                        datos = ms.ToArray();
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                throw new ValidacionException("No se pudo abrir el archivo. Si está abierto en otro programa, ciérrelo e intente de nuevo.");
            }
            return Leer(datos);
        }

        public static List<FilaExcel> Leer(byte[] datos)
        {
            if (datos.Length == 0) throw new ValidacionException("El archivo está vacío.");
            if (datos.Length > 3 && datos[0] == 0xD0 && datos[1] == 0xCF && datos[2] == 0x11)
                throw new ValidacionException("Es un Excel antiguo (.xls) o tiene clave. Ábralo en Excel, elija Guardar como → Libro de Excel (.xlsx), sin clave, y use ese archivo.");
            if (datos.Length > 3 && datos[0] == 'P' && datos[1] == 'K')
            {
                try { return LeerXlsx(datos); }
                catch (Exception ex) when (ex is InvalidDataException || ex is XmlException || ex is FormatException || ex is OverflowException)
                {
                    throw new ValidacionException("El archivo de Excel está dañado o no es una planilla. Ábralo en Excel y guárdelo de nuevo como .xlsx.");
                }
            }
            return LeerCsv(datos);
        }

        // ---------- XLSX ----------
        private static List<FilaExcel> LeerXlsx(byte[] datos)
        {
            using (var zip = new ZipArchive(new MemoryStream(datos), ZipArchiveMode.Read))
            {
                var textos = LeerTextos(zip);
                var hoja = Entrada(zip, PrimeraHoja(zip)) ?? throw new InvalidDataException();
                var filas = new List<FilaExcel>();
                using (var x = Abrir(hoja))
                {
                    FilaExcel fila = null;
                    int numero = 0, col = 0;
                    while (x.Read())
                    {
                        if (x.NodeType != XmlNodeType.Element) continue;
                        if (x.LocalName == "row")
                        {
                            numero = int.TryParse(x.GetAttribute("r"), out var n) ? n : numero + 1;
                            col = 0;
                            fila = new FilaExcel { Numero = numero };
                            Agregar(filas, fila);
                        }
                        else if (x.LocalName == "c" && fila != null)
                        {
                            var c = Columna(x.GetAttribute("r"));
                            if (c >= 0) col = c;
                            var celda = LeerCelda(x, textos);
                            if (col < MaximoColumnas && !celda.Vacia)
                            {
                                while (fila.Celdas.Count < col) fila.Celdas.Add(default);
                                if (fila.Celdas.Count == col) fila.Celdas.Add(celda);
                            }
                            col++;
                        }
                    }
                }
                return filas.Where(f => f.Celdas.Count > 0).ToList();
            }
        }

        private static void Agregar(List<FilaExcel> filas, FilaExcel fila)
        {
            // Las filas vacías con formato no cuentan
            if (filas.Count > 0 && filas[filas.Count - 1].Celdas.Count == 0) filas.RemoveAt(filas.Count - 1);
            if (filas.Count >= MaximoFilas) throw new ValidacionException($"La planilla tiene más de {MaximoFilas:N0} filas. Divídala en dos archivos.");
            filas.Add(fila);
        }

        /// <summary>Lee una celda y deja el lector al final de ella.</summary>
        private static Celda LeerCelda(XmlReader x, List<string> textos)
        {
            var tipo = x.GetAttribute("t");
            if (x.IsEmptyElement) return default;
            string valor = null;
            var texto = new StringBuilder();
            int prof = x.Depth;
            while (x.Read() && x.Depth > prof)
            {
                if (x.NodeType != XmlNodeType.Element) continue;
                if (x.LocalName == "v") valor = Contenido(x);
                else if (x.LocalName == "t") texto.Append(Contenido(x));
                else if (x.LocalName == "rPh" || x.LocalName == "f") Contenido(x);
            }
            if (tipo == "inlineStr") return new Celda { Texto = texto.ToString() };
            if (valor == null) return default;
            if (tipo == "s")
            {
                int i = int.Parse(valor, CultureInfo.InvariantCulture);
                return new Celda { Texto = i >= 0 && i < textos.Count ? textos[i] : "" };
            }
            if (tipo == "b") return new Celda { Texto = valor == "1" ? "Sí" : "No" };
            if (tipo == "str" || tipo == "e" || tipo == "d") return new Celda { Texto = valor };
            // Excel guarda 0,3 como 0.30000000000000004: se limpia
            var d = double.Parse(valor, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (double.IsNaN(d) || Math.Abs(d) > 1e20) return new Celda { Texto = valor };
            return new Celda { Numero = decimal.TryParse(valor, NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? Math.Round(m, 6) : Math.Round((decimal)d, 6) };
        }

        /// <summary>Texto del elemento actual, sin salirse de él (a diferencia de ReadElementContentAsString).</summary>
        private static string Contenido(XmlReader x)
        {
            if (x.IsEmptyElement) return "";
            var s = new StringBuilder();
            int prof = x.Depth;
            while (x.Read() && x.Depth > prof)
                if (x.NodeType == XmlNodeType.Text || x.NodeType == XmlNodeType.CDATA || x.NodeType == XmlNodeType.SignificantWhitespace || x.NodeType == XmlNodeType.Whitespace)
                    s.Append(x.Value);
            return s.ToString();
        }

        private static List<string> LeerTextos(ZipArchive zip)
        {
            var lista = new List<string>();
            var e = Entrada(zip, "xl/sharedStrings.xml");
            if (e == null) return lista;
            using (var x = Abrir(e))
            {
                StringBuilder s = null;
                while (x.Read())
                {
                    if (x.LocalName == "si" && x.NodeType == XmlNodeType.Element)
                    {
                        s = new StringBuilder();
                        if (x.IsEmptyElement) lista.Add("");
                    }
                    else if (x.LocalName == "si" && x.NodeType == XmlNodeType.EndElement) lista.Add(s.ToString());
                    else if (x.NodeType == XmlNodeType.Element && x.LocalName == "t") s?.Append(Contenido(x));
                    else if (x.NodeType == XmlNodeType.Element && x.LocalName == "rPh") Contenido(x); // guía de pronunciación
                }
            }
            return lista;
        }

        /// <summary>La primera hoja visible, en el orden en que se ven las pestañas.</summary>
        private static string PrimeraHoja(ZipArchive zip)
        {
            string id = null, primera = null;
            using (var x = Abrir(Entrada(zip, "xl/workbook.xml") ?? throw new InvalidDataException()))
                while (id == null && x.Read())
                    if (x.NodeType == XmlNodeType.Element && x.LocalName == "sheet")
                    {
                        var r = x.GetAttribute("id", Rel) ?? x.GetAttribute("id", RelEstricto);
                        primera = primera ?? r;
                        if ((x.GetAttribute("state") ?? "visible") == "visible") id = r;
                    }
            id = id ?? primera;
            using (var x = Abrir(Entrada(zip, "xl/_rels/workbook.xml.rels") ?? throw new InvalidDataException()))
                while (x.Read())
                    if (x.NodeType == XmlNodeType.Element && x.LocalName == "Relationship" && x.GetAttribute("Id") == id)
                    {
                        var destino = x.GetAttribute("Target") ?? "";
                        return destino.StartsWith("/") ? destino.Substring(1) : "xl/" + destino;
                    }
            throw new InvalidDataException();
        }

        private static ZipArchiveEntry Entrada(ZipArchive zip, string nombre) =>
            zip.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), nombre, StringComparison.OrdinalIgnoreCase));

        private static XmlReader Abrir(ZipArchiveEntry e)
        {
            if (e.Length > MaximoXml) throw new ValidacionException("La planilla es demasiado grande.");
            return XmlReader.Create(e.Open(), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = true,
                MaxCharactersInDocument = MaximoXml, IgnoreComments = true, IgnoreProcessingInstructions = true
            });
        }

        /// <summary>"C12" → 2. Devuelve -1 si no trae letras.</summary>
        private static int Columna(string referencia)
        {
            int n = 0;
            foreach (var c in referencia ?? "")
            {
                if (c < 'A' || c > 'Z' || n > 20_000) break;
                n = n * 26 + (c - 'A' + 1);
            }
            return n - 1;
        }

        // ---------- CSV ----------
        private static List<FilaExcel> LeerCsv(byte[] datos)
        {
            var texto = Decodificar(datos);
            if (texto.IndexOf('\0') >= 0) throw new ValidacionException("Ese archivo no es una planilla. Use un Excel (.xlsx) o un .csv.");
            var separador = Separador(texto);
            var filas = new List<FilaExcel>();
            var fila = new FilaExcel { Numero = 1 };
            var s = new StringBuilder();
            bool comillas = false;
            int numero = 1;

            void CerrarCelda() { if (fila.Celdas.Count < MaximoColumnas) fila.Celdas.Add(new Celda { Texto = s.ToString().Trim() }); s.Clear(); }
            void CerrarFila()
            {
                CerrarCelda();
                if (fila.Celdas.Any(c => !c.Vacia))
                {
                    if (filas.Count >= MaximoFilas) throw new ValidacionException($"El archivo tiene más de {MaximoFilas:N0} filas. Divídalo en dos.");
                    filas.Add(fila);
                }
                fila = new FilaExcel { Numero = ++numero };
            }

            for (int i = 0; i < texto.Length; i++)
            {
                char c = texto[i];
                if (comillas)
                {
                    if (c != '"') s.Append(c);
                    else if (i + 1 < texto.Length && texto[i + 1] == '"') { s.Append('"'); i++; }
                    else comillas = false;
                }
                else if (c == '"' && s.ToString().Trim().Length == 0) { s.Clear(); comillas = true; }
                else if (c == separador) CerrarCelda();
                else if (c == '\n') CerrarFila();
                else if (c != '\r') s.Append(c);
            }
            if (s.Length > 0 || fila.Celdas.Count > 0) CerrarFila();
            return filas;
        }

        private static string Decodificar(byte[] d)
        {
            if (d.Length >= 2 && d[0] == 0xFF && d[1] == 0xFE) return Encoding.Unicode.GetString(d, 2, d.Length - 2);
            int inicio = d.Length >= 3 && d[0] == 0xEF && d[1] == 0xBB && d[2] == 0xBF ? 3 : 0;
            try { return new UTF8Encoding(false, true).GetString(d, inicio, d.Length - inicio); }
            catch (DecoderFallbackException) { return Encoding.GetEncoding(1252).GetString(d); } // "CSV" de Excel en español
        }

        /// <summary>El que más se repite en las primeras líneas: en Chile Excel usa punto y coma.</summary>
        private static char Separador(string texto)
        {
            var muestra = texto.Substring(0, Math.Min(texto.Length, 5000));
            return new[] { ';', '\t', ',' }.OrderByDescending(c => muestra.Count(x => x == c)).First();
        }
    }
}
