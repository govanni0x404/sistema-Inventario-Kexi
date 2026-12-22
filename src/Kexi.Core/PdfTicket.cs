using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Kexi.Core
{
    /// <summary>
    /// Guarda un comprobante como PDF, sin programas ni librerías extra (Windows 7 no trae impresora PDF).
    /// Una sola página del ancho del papel y del largo justo. Courier viene incluida en todo lector de PDF.
    /// </summary>
    public static class PdfTicket
    {
        private const float PtPorMm = 72f / 25.4f;

        public static void Guardar(Ticket t, string ruta) => File.WriteAllBytes(ruta, Crear(t));

        public static byte[] Crear(Ticket t)
        {
            var latin = Encoding.GetEncoding(1252); // WinAnsi: incluye tildes, ñ y °
            float ancho = t.AnchoPapelMm * PtPorMm, alto = t.AltoMm * PtPorMm;
            float cuerpo = Ticket.MmPorColumna * PtPorMm / 0.6f; // en Courier cada letra mide 0,6 del tamaño

            var c = new StringBuilder();
            float y = alto - 4f * PtPorMm;
            if (t.Logo != null)
            {
                y -= t.LogoAltoMm * PtPorMm;
                c.Append($"q {N(t.LogoAnchoMm * PtPorMm)} 0 0 {N(t.LogoAltoMm * PtPorMm)} {N((ancho - t.LogoAnchoMm * PtPorMm) / 2)} {N(y)} cm /L Do Q\n");
                y -= Ticket.EspacioLogoMm * PtPorMm;
            }
            c.Append("BT\n");
            foreach (var l in t.Lineas)
            {
                float tam = l.Grande ? cuerpo * 2 : cuerpo;
                y -= (l.Grande ? 2 : 1) * Ticket.MmPorLinea * PtPorMm;
                if (l.Texto.Length == 0) continue;
                var texto = Escapar(l.Texto);
                c.Append($"/{(l.Negrita ? "F2" : "F1")} {N(tam)} Tf 1 0 0 1 {N(t.MargenMm * PtPorMm)} {N(y + tam * 0.25f)} Tm ({texto}) Tj\n");
            }
            c.Append("ET");
            var contenido = latin.GetBytes(c.ToString());

            var objetos = new List<byte[]>
            {
                latin.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
                latin.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
                latin.GetBytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(ancho)} {N(alto)}] " +
                               $"/Resources << /Font << /F1 4 0 R /F2 5 0 R >>{(t.Logo == null ? "" : " /XObject << /L 7 0 R >>")} >> /Contents 6 0 R >>"),
                latin.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>"),
                latin.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Courier-Bold /Encoding /WinAnsiEncoding >>"),
                Unir(latin.GetBytes($"<< /Length {contenido.Length} >>\nstream\n"), contenido, latin.GetBytes("\nendstream"))
            };
            if (t.Logo != null) objetos.Add(Imagen(t.Logo));

            return Archivo(objetos);
        }

        /// <summary>PDF de una hoja carta, con una o más páginas.</summary>
        public static byte[] Crear(Hoja h)
        {
            var latin = Encoding.GetEncoding(1252);
            var imagenes = h.Paginas.SelectMany(p => p).Where(t => t.Imagen != null).Select(t => t.Imagen).Distinct().ToList();
            int paginas = h.Paginas.Count, primeraImagen = 5 + paginas * 2;
            var recursos = "/Resources << /Font << /F1 3 0 R /F2 4 0 R >>" + (imagenes.Count == 0 ? "" : " /XObject << " + string.Join(" ", imagenes.Select((_, i) => $"/I{i} {primeraImagen + i} 0 R")) + " >>") + " >>";
            var objetos = new List<byte[]>
            {
                latin.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
                latin.GetBytes($"<< /Type /Pages /Kids [{string.Join(" ", Enumerable.Range(0, paginas).Select(i => $"{5 + i * 2} 0 R"))}] /Count {paginas} >>"),
                latin.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
                latin.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>")
            };
            for (int i = 0; i < paginas; i++)
            {
                var c = new StringBuilder();
                foreach (var t in h.Paginas[i])
                {
                    string x = N(t.X * PtPorMm), gris = N(t.Gris / 255f) + " g ";
                    if (t.Texto != null)
                        c.Append($"BT {gris}/{(t.Negrita ? "F2" : "F1")} {N(t.Puntos)} Tf {x} {N((Hoja.AltoMm - t.Y) * PtPorMm)} Td ({Escapar(t.Texto)}) Tj ET\n");
                    else
                    {
                        string y = N((Hoja.AltoMm - t.Y - t.Alto) * PtPorMm), ancho = N(t.Ancho * PtPorMm), alto = N(t.Alto * PtPorMm);
                        c.Append(t.Imagen != null ? $"q {ancho} 0 0 {alto} {x} {y} cm /I{imagenes.IndexOf(t.Imagen)} Do Q\n" : $"{gris}{x} {y} {ancho} {alto} re f\n");
                    }
                }
                var contenido = latin.GetBytes(c.ToString());
                objetos.Add(latin.GetBytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(Hoja.AnchoMm * PtPorMm)} {N(Hoja.AltoMm * PtPorMm)}] {recursos} /Contents {6 + i * 2} 0 R >>"));
                objetos.Add(Unir(latin.GetBytes($"<< /Length {contenido.Length} >>\nstream\n"), contenido, latin.GetBytes("\nendstream")));
            }
            objetos.AddRange(imagenes.Select(Imagen));
            return Archivo(objetos);
        }

        private static byte[] Imagen(ImagenTicket i)
        {
            var datos = Comprimir(i.Gris);
            return Unir(Encoding.ASCII.GetBytes($"<< /Type /XObject /Subtype /Image /Width {i.Ancho} /Height {i.Alto} /ColorSpace /DeviceGray " +
                $"/BitsPerComponent 8 /Filter /FlateDecode /Length {datos.Length} >>\nstream\n"), datos, Encoding.ASCII.GetBytes("\nendstream"));
        }

        private static string Escapar(string t) => t.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

        private static byte[] Archivo(List<byte[]> objetos)
        {
            var latin = Encoding.GetEncoding(1252);
            using (var ms = new MemoryStream())
            {
                void Escribir(byte[] b) => ms.Write(b, 0, b.Length);
                Escribir(latin.GetBytes("%PDF-1.4\n%âãÏÓ\n"));
                var posiciones = new List<long>();
                for (int i = 0; i < objetos.Count; i++)
                {
                    posiciones.Add(ms.Position);
                    Escribir(latin.GetBytes($"{i + 1} 0 obj\n"));
                    Escribir(objetos[i]);
                    Escribir(latin.GetBytes("\nendobj\n"));
                }
                long xref = ms.Position;
                var fin = new StringBuilder($"xref\n0 {objetos.Count + 1}\n0000000000 65535 f \n");
                foreach (var p in posiciones) fin.Append(p.ToString("0000000000", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
                fin.Append($"trailer\n<< /Size {objetos.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
                Escribir(latin.GetBytes(fin.ToString()));
                return ms.ToArray();
            }
        }

        private static string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>Formato zlib, el que pide PDF: dos bytes de cabecera, los datos y una suma de control.</summary>
        private static byte[] Comprimir(byte[] datos)
        {
            using (var ms = new MemoryStream())
            {
                ms.WriteByte(0x78);
                ms.WriteByte(0x9C);
                using (var z = new DeflateStream(ms, CompressionMode.Compress, leaveOpen: true)) z.Write(datos, 0, datos.Length);
                uint a = 1, b = 0;
                foreach (var d in datos) { a = (a + d) % 65521; b = (b + a) % 65521; }
                foreach (var v in new[] { b >> 8, b, a >> 8, a }) ms.WriteByte((byte)v);
                return ms.ToArray();
            }
        }

        private static byte[] Unir(params byte[][] partes)
        {
            using (var ms = new MemoryStream())
            {
                foreach (var p in partes) ms.Write(p, 0, p.Length);
                return ms.ToArray();
            }
        }
    }
}
