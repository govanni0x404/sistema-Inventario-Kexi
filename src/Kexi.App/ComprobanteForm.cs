using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Dibuja un comprobante en milímetros. Lo usan la vista previa y la impresora.</summary>
    internal static class DibujoTicket
    {
        // En Consolas cada letra mide 0,55 del tamaño: así ocupa justo 1,5 mm
        private const float Cuerpo = Ticket.MmPorColumna / 0.55f;

        /// <summary>Dibuja desde la línea indicada mientras quepa en altoMm. Devuelve la primera línea que no cupo.</summary>
        public static int Dibujar(Graphics g, Ticket t, int desde, float altoMm)
        {
            g.PageUnit = GraphicsUnit.Millimeter;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            using (var formato = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
            using (var normal = new Font("Consolas", Cuerpo, FontStyle.Regular, GraphicsUnit.Millimeter))
            using (var negrita = new Font("Consolas", Cuerpo, FontStyle.Bold, GraphicsUnit.Millimeter))
            using (var grande = new Font("Consolas", Cuerpo * 2, FontStyle.Bold, GraphicsUnit.Millimeter))
            {
                float y = 4f;
                if (t.Logo != null && desde == 0)
                {
                    using (var logo = Imagen(t.Logo)) g.DrawImage(logo, (t.AnchoPapelMm - t.LogoAnchoMm) / 2f, y, t.LogoAnchoMm, t.LogoAltoMm);
                    y += t.LogoAltoMm + Ticket.EspacioLogoMm;
                }
                for (int i = desde; i < t.Lineas.Count; i++)
                {
                    var l = t.Lineas[i];
                    float alto = l.Grande ? Ticket.MmPorLinea * 2 : Ticket.MmPorLinea;
                    if (y + alto > altoMm && i > desde) return i;
                    if (l.Texto.Length > 0)
                        g.DrawString(l.Texto, l.Grande ? grande : l.Negrita ? negrita : normal, Brushes.Black, t.MargenMm, y, formato);
                    y += alto;
                }
                return t.Lineas.Count;
            }
        }

        internal static Bitmap Imagen(ImagenTicket i)
        {
            var b = new Bitmap(i.Ancho, i.Alto, PixelFormat.Format24bppRgb);
            var datos = b.LockBits(new Rectangle(0, 0, i.Ancho, i.Alto), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            var fila = new byte[i.Ancho * 3];
            for (int y = 0; y < i.Alto; y++)
            {
                for (int x = 0; x < i.Ancho; x++) fila[x * 3] = fila[x * 3 + 1] = fila[x * 3 + 2] = i.Gris[y * i.Ancho + x];
                Marshal.Copy(fila, 0, datos.Scan0 + y * datos.Stride, fila.Length);
            }
            b.UnlockBits(datos);
            return b;
        }
    }

    /// <summary>Vista previa del comprobante: guardar en PDF, imprimir o solo cerrar (Enter o Esc).</summary>
    internal class ComprobanteForm : Ventana
    {
        private const float Zoom = 1.45f;
        private readonly Func<int, Ticket> _armar;
        private readonly string _archivo;
        private readonly Panel _fondo = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Estilo.Oscuro ? Estilo.Fondo : Color.FromArgb(150, 155, 163) };
        private readonly PictureBox _papel = new PictureBox { BackColor = Color.White, SizeMode = PictureBoxSizeMode.AutoSize };
        private readonly RadioButton _rb58 = new RadioButton { Text = "58 mm", AutoSize = true, Margin = new Padding(6, 6, 3, 3) };
        private readonly RadioButton _rb80 = new RadioButton { Text = "80 mm", AutoSize = true, Margin = new Padding(6, 6, 3, 3) };
        private readonly Label _lblAviso = new Label { AutoSize = true, ForeColor = Estilo.Ok, Margin = new Padding(16, 8, 3, 3) };
        private Ticket _ticket;

        /// <param name="recienVendida">true al terminar una venta: muestra el vuelto en grande.</param>
        public static ComprobanteForm DeVenta(Venta v, DatosNegocio n, bool recienVendida) => new ComprobanteForm(
            $"Comprobante N° {v.Folio:000000}", $"Comprobante-{v.Folio:000000}.pdf", mm => Ticket.DeVenta(v, n, mm),
            !recienVendida ? null : v.Vuelto > 0 ? "Vuelto: " + Clp.Formatear(v.Vuelto) : "Venta registrada",
            recienVendida ? "Nueva venta (Enter)" : "Cerrar (Esc)");

        /// <param name="recienHecha">true al terminar la devolución: muestra en grande cuánto entregar.</param>
        public static ComprobanteForm DeNota(NotaCredito c, DatosNegocio n, bool recienHecha) => new ComprobanteForm(
            $"Nota de crédito N° {c.Folio:000000}", $"Nota-de-credito-{c.Folio:000000}.pdf", mm => Ticket.DeNotaCredito(c, n, mm),
            recienHecha ? "Devolver: " + Clp.Formatear(c.MontoDevuelto) : null, "Cerrar (Esc)");

        public static ComprobanteForm DeMovimientoCaja(MovimientoCaja m, DatosNegocio n) => new ComprobanteForm(
            m.EsIngreso ? "Ingreso de efectivo" : "Retiro de efectivo", $"{(m.EsIngreso ? "Ingreso" : "Retiro")}-{m.Fecha:yyyyMMdd-HHmm}.pdf", mm => Ticket.DeMovimientoCaja(m, n, mm), null, "Cerrar (Esc)");

        public static ComprobanteForm DeCierre(CierreCaja c, DatosNegocio n) => new ComprobanteForm(
            c.CerradaEn == null ? "Caja abierta" : $"Cierre de caja del {c.CerradaEn:dd-MM-yyyy}", $"Caja-{c.EquipoNombre}-{c.CerradaEn ?? DateTime.Now:yyyyMMdd-HHmm}.pdf", mm => Ticket.DeCierre(c, n, mm), null, "Cerrar (Esc)");

        public static ComprobanteForm DeCortesia(Cortesia c, DatosNegocio n) => new ComprobanteForm(
            $"Cortesía N° {c.Folio:000000}", $"Cortesia-{c.Folio:000000}.pdf", mm => Ticket.DeCortesia(c, n, mm), "Regalo entregado", "Cerrar (Esc)");

        public static ComprobanteForm DeAbono(Abono a, DatosNegocio n, bool recien) => new ComprobanteForm(
            $"Abono N° {a.Folio:000000}", $"Abono-{a.Folio:000000}.pdf", mm => Ticket.DeAbono(a, n, mm),
            recien ? "Queda debiendo " + Clp.Formatear(a.SaldoDespues) : null, "Cerrar (Esc)");

        public static ComprobanteForm DePreventa(Preventa p, DatosNegocio n, bool recien) => new ComprobanteForm(
            $"{TiposPreventa.Nombre(p.Tipo)} N° {p.Numero}", $"{p.Codigo}.pdf", mm => Ticket.DePreventa(p, n, mm),
            recien ? "Número para la caja: " + p.Codigo : null, recien ? "Continuar (Enter)" : "Cerrar (Esc)");

        private ComprobanteForm(string titulo, string archivo, Func<int, Ticket> armar, string aviso, string textoCerrar)
        {
            _armar = armar;
            _archivo = archivo;
            Text = titulo;
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(620, 720);
            MinimumSize = new Size(560, 420);
            ShowInTaskbar = false;
            MinimizeBox = false;
            BackColor = Estilo.Fondo;

            _rb58.Checked = ConfigEquipo.Actual.AnchoPapel == 58;
            _rb80.Checked = !_rb58.Checked;
            var opciones = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(10, 4, 10, 4), WrapContents = false };
            opciones.Controls.AddRange(new Control[] { new Label { Text = "Papel:", AutoSize = true, Margin = new Padding(3, 8, 3, 3) }, _rb58, _rb80, _lblAviso });

            var btnCerrar = Ui.Boton(textoCerrar, 165);
            var btnPdf = Ui.Boton("Guardar PDF (F6)", 150);
            var btnImprimir = Ui.Boton("Imprimir (F7)", 130);
            btnCerrar.Click += (s, e) => Close();
            btnPdf.Click += (s, e) => GuardarPdf();
            btnImprimir.Click += (s, e) => Imprimir();

            _fondo.Controls.Add(_papel);
            Controls.Add(_fondo);
            Controls.Add(opciones);
            if (aviso != null)
                Controls.Add(new Label
                {
                    Dock = DockStyle.Top, Height = 64, Font = Estilo.Titulo, TextAlign = ContentAlignment.MiddleCenter,
                    ForeColor = Color.White, BackColor = Estilo.OkFondo,
                    Text = aviso
                });
            Controls.Add(Ui.BarraBotones(btnCerrar, btnPdf, btnImprimir));

            _rb58.CheckedChanged += (s, e) => CambiarAncho();
            _fondo.Resize += (s, e) => Centrar();
            FormClosed += (s, e) => _papel.Image?.Dispose();
            Armar();
            Shown += (s, e) => { btnCerrar.Focus(); Centrar(); };
        }

        private void CambiarAncho()
        {
            Armar();
            int ancho = _ticket.AnchoPapelMm;
            // Se recuerda para la próxima vez; si Windows no deja escribir el archivo, igual sirve por hoy
            try { ConfigEquipo.Modificar(c => c.AnchoPapel = ancho); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        private void Armar()
        {
            _ticket = _armar(_rb58.Checked ? 58 : 80);
            const float ppp = 96 * Zoom;
            var img = new Bitmap((int)(_ticket.AnchoPapelMm / 25.4f * ppp), (int)(_ticket.AltoMm / 25.4f * ppp));
            img.SetResolution(ppp, ppp);
            using (var g = Graphics.FromImage(img))
            {
                g.Clear(Color.White);
                DibujoTicket.Dibujar(g, _ticket, 0, float.MaxValue);
            }
            var anterior = _papel.Image;
            _papel.Image = img;
            anterior?.Dispose();
            Centrar();
        }

        private void Centrar()
        {
            _fondo.AutoScrollPosition = Point.Empty;
            _papel.Location = new Point(Math.Max(10, (_fondo.ClientSize.Width - _papel.Width) / 2), 14);
        }

        private void GuardarPdf()
        {
            using (var d = new SaveFileDialog
            {
                Title = "Guardar comprobante en PDF", Filter = "Documento PDF (*.pdf)|*.pdf", DefaultExt = "pdf",
                FileName = _archivo
            })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if (Ui.Intentar(this, () => PdfTicket.Guardar(_ticket, d.FileName))) _lblAviso.Text = "PDF guardado: " + Path.GetFileName(d.FileName);
            }
        }

        private void Imprimir()
        {
            if (PrinterSettings.InstalledPrinters.Count == 0)
            {
                Ui.Aviso(this, "Este equipo no tiene impresoras instaladas. Puede guardar el comprobante en PDF.");
                return;
            }
            using (var doc = new PrintDocument { DocumentName = Text })
            using (var d = new PrintDialog { Document = doc, UseEXDialog = true })
            {
                int linea = 0;
                doc.OriginAtMargins = false;
                doc.BeginPrint += (s, e) => linea = 0;
                doc.PrintPage += (s, e) =>
                {
                    // En rollo térmico cabe todo; en hoja normal continúa en la página siguiente
                    float alto = e.PageBounds.Height / 100f * 25.4f - 4f;
                    linea = DibujoTicket.Dibujar(e.Graphics, _ticket, linea, alto);
                    e.HasMorePages = linea < _ticket.Lineas.Count;
                };
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if (Ui.Intentar(this, doc.Print)) _lblAviso.Text = "Enviado a la impresora";
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Escape) { Close(); return true; }
            if (tecla == Keys.F6) { GuardarPdf(); return true; }
            if (tecla == Keys.F7) { Imprimir(); return true; }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }
}
