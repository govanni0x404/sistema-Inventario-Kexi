using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Kexi.Core
{
    /// <summary>Escribe un reporte como archivo de Excel (.xlsx), sin necesitar Excel ni otras librerías.</summary>
    public static class ExcelReporte
    {
        // Posición de cada formato en styles.xml; el mismo en negrita (fila de totales) está 6 más adelante
        private const int EstiloTitulo = 15, EstiloEncabezado = 16, Negrita = 7;

        public static void Guardar(Reporte r, string ruta)
        {
            var datos = Crear(r);
            try { File.WriteAllBytes(ruta, datos); }
            catch (IOException) when (File.Exists(ruta))
            {
                throw new ValidacionException("No se pudo guardar: parece que ese archivo está abierto en Excel. Ciérrelo o use otro nombre.");
            }
        }

        public static byte[] Crear(Reporte r)
        {
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    Agregar(zip, "[Content_Types].xml",
                        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                        "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                        "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                        "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                        "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/></Types>");
                    Agregar(zip, "_rels/.rels", Relaciones(("officeDocument", "xl/workbook.xml")));
                    Agregar(zip, "xl/workbook.xml",
                        "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" " +
                        "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                        "<sheets><sheet name=\"Reporte\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
                    Agregar(zip, "xl/_rels/workbook.xml.rels", Relaciones(("worksheet", "worksheets/sheet1.xml"), ("styles", "styles.xml")));
                    Agregar(zip, "xl/styles.xml", Estilos());
                    Agregar(zip, "xl/worksheets/sheet1.xml", Hoja(r));
                }
                return ms.ToArray();
            }
        }

        private static void Agregar(ZipArchive zip, string nombre, string xml)
        {
            using (var w = new StreamWriter(zip.CreateEntry(nombre, CompressionLevel.Fastest).Open(), new UTF8Encoding(false)))
            {
                w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
                w.Write(xml);
            }
        }

        private static string Relaciones(params (string tipo, string destino)[] rel) =>
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            string.Concat(rel.Select((x, i) => $"<Relationship Id=\"rId{i + 1}\" " +
                $"Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/{x.tipo}\" Target=\"{x.destino}\"/>")) +
            "</Relationships>";

        private static string Estilos()
        {
            // Formatos 1 a 7, en el orden de TipoColumna: texto, fecha, entero, cantidad, pesos, porcentaje, fecha y hora
            int[] formatos = { 49, 164, 3, 165, 166, 167, 168 };
            var xf = new StringBuilder("<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>");
            foreach (var fuente in new[] { 0, 1 })
                foreach (var f in formatos)
                    xf.Append($"<xf numFmtId=\"{f}\" fontId=\"{fuente}\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\"/>");
            xf.Append("<xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>");
            xf.Append("<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/>");
            return "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                "<numFmts count=\"5\"><numFmt numFmtId=\"168\" formatCode=\"dd\\-mm\\-yyyy\\ hh:mm\"/><numFmt numFmtId=\"164\" formatCode=\"dd\\-mm\\-yyyy\"/><numFmt numFmtId=\"165\" formatCode=\"#,##0.000\"/>" +
                "<numFmt numFmtId=\"166\" formatCode=\"&quot;$&quot;#,##0;\\-&quot;$&quot;#,##0\"/><numFmt numFmtId=\"167\" formatCode=\"0.0%\"/></numFmts>" +
                "<fonts count=\"3\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font>" +
                "<font><b/><sz val=\"15\"/><name val=\"Calibri\"/></font></fonts>" +
                "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>" +
                "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFE1E6EE\"/></patternFill></fill></fills>" +
                "<borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf/></cellStyleXfs>" +
                $"<cellXfs count=\"17\">{xf}</cellXfs></styleSheet>";
        }

        private static string Hoja(Reporte r)
        {
            const int filaEncabezado = 4;
            var s = new StringBuilder("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            // Los títulos quedan fijos al bajar
            s.Append($"<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"{filaEncabezado}\" topLeftCell=\"A{filaEncabezado + 1}\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews><cols>");
            // Las columnas de texto lo son hasta el final: así Excel no cambia los códigos de barras que se escriban
            for (int i = 0; i < r.Columnas.Count; i++)
                s.Append($"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{r.Columnas[i].Ancho + 3}\"{(r.Columnas[i].Tipo == TipoColumna.Texto ? " style=\"1\"" : "")} customWidth=\"1\"/>");
            s.Append("</cols><sheetData>");

            int fila = 1;
            Fila(s, fila++, new[] { Texto(r.Titulo, EstiloTitulo) });
            Fila(s, fila++, new[] { Texto(r.Periodo, 0) });
            fila = filaEncabezado;
            Fila(s, fila++, r.Columnas.Select(c => Texto(c.Titulo, EstiloEncabezado)));
            foreach (var f in r.Filas) Fila(s, fila++, f.Select((v, i) => Celda(v, r.Columnas[i].Tipo, 0)));
            int ultima = fila - 1;
            if (r.Totales != null) Fila(s, fila++, r.Totales.Select((v, i) => Celda(v, r.Columnas[i].Tipo, Negrita)));
            fila++;
            foreach (var n in r.Notas) Fila(s, fila++, new[] { Texto(n, 0) });
            s.Append("</sheetData>");
            if (r.Filas.Count > 0) s.Append($"<autoFilter ref=\"A{filaEncabezado}:{Letra(r.Columnas.Count - 1)}{ultima}\"/>");
            return s.Append("</worksheet>").ToString();
        }

        private static void Fila(StringBuilder s, int numero, IEnumerable<(string atributos, string contenido)> celdas)
        {
            s.Append($"<row r=\"{numero}\">");
            int i = 0;
            foreach (var c in celdas)
            {
                if (c.contenido != null) s.Append($"<c r=\"{Letra(i)}{numero}\" {c.atributos}>{c.contenido}</c>");
                i++;
            }
            s.Append("</row>");
        }

        private static (string, string) Texto(string t, int estilo) =>
            string.IsNullOrEmpty(t) ? (null, null) : ($"s=\"{estilo}\" t=\"inlineStr\"", $"<is><t xml:space=\"preserve\">{Escapar(t)}</t></is>");

        private static (string, string) Celda(object v, TipoColumna tipo, int extra)
        {
            if (v == null) return (null, null);
            // Cantidades enteras sin decimales; las de kilos, con gramos
            if (tipo == TipoColumna.Cantidad && v is decimal q && q == Math.Floor(q)) tipo = TipoColumna.Entero;
            int estilo = (int)tipo + 1 + extra;
            if (v is string t) return Texto(t, estilo);
            var n = v is DateTime d ? d.ToOADate().ToString(CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture);
            return ($"s=\"{estilo}\"", $"<v>{n}</v>");
        }

        private static string Letra(int i) => ((char)('A' + i)).ToString(); // ningún reporte pasa de 26 columnas

        private static string Escapar(string t)
        {
            var s = new StringBuilder(t.Length);
            foreach (var c in t)
                switch (c)
                {
                    case '&': s.Append("&amp;"); break;
                    case '<': s.Append("&lt;"); break;
                    case '>': s.Append("&gt;"); break;
                    default: s.Append(c < ' ' || c >= '\uFFFE' ? ' ' : c); break; // Excel no abre archivos con caracteres de control
                }
            return s.ToString();
        }
    }
}
