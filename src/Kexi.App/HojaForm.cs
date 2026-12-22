using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;
using Kexi.Core;

namespace Kexi.App
{
    /// <summary>Dibuja una página carta. Lo usan la vista previa y la impresora.</summary>
    internal static class DibujoHoja
    {
        public static void Dibujar(Graphics g, Hoja h, int pagina)
        {
            g.PageUnit = GraphicsUnit.Millimeter;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            using (var formato = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces })
                foreach (var t in h.Paginas[pagina])
                    if (t.Imagen != null)
                        using (var img = DibujoTicket.Imagen(t.Imagen)) g.DrawImage(img, t.X, t.Y, t.Ancho, t.Alto);
                    else
                        using (var brocha = new SolidBrush(Color.FromArgb(t.Gris, t.Gris, t.Gris)))
                            if (t.Texto == null) g.FillRectangle(brocha, t.X, t.Y, t.Ancho, t.Alto);
                            else
                            {
                                float mm = t.Puntos * 25.4f / 72f;
                                using (var f = new Font("Arial", mm, t.Negrita ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Millimeter))
                                {
                                    formato.Alignment = t.Alineacion == Alineacion.Derecha ? StringAlignment.Far : t.Alineacion == Alineacion.Centro ? StringAlignment.Center : StringAlignment.Near;
                                    g.DrawString(t.Texto, f, brocha, t.X + (t.Alineacion == Alineacion.Derecha ? t.Ancho : t.Alineacion == Alineacion.Centro ? t.Ancho / 2 : 0), t.Y - mm * 0.905f, formato);
                                }
                            }
        }
    }

    /// <summary>Vista previa de un documento carta: guardar en PDF, imprimir o cerrar.</summary>
    internal class HojaForm : Ventana
    {
        private readonly Hoja _hoja;
        private readonly string _archivo;
        private readonly Panel _fondo = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Estilo.Oscuro ? Estilo.Fondo : Color.FromArgb(150, 155, 163) };
        private readonly PictureBox _papel = new PictureBox { BackColor = Color.White, SizeMode = PictureBoxSizeMode.AutoSize };
        private readonly Label _lblPagina = new Label { AutoSize = true, Margin = new Padding(6, 9, 6, 3) };
        private readonly Label _lblAviso = new Label { AutoSize = true, ForeColor = Estilo.Ok, Margin = new Padding(16, 9, 3, 3) };
        private readonly BotonKexi _btnAntes = Ui.Boton("‹ Anterior", 100), _btnDespues = Ui.Boton("Siguiente ›", 100);
        private int _pagina;

        public HojaForm(string titulo, string archivo, Hoja hoja)
        {
            _hoja = hoja;
            _archivo = archivo;
            Text = titulo;
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(860, 720);
            MinimumSize = new Size(620, 420);
            ShowInTaskbar = false;
            MinimizeBox = false;
            var arriba = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(10, 4, 10, 4), WrapContents = false };
            arriba.Controls.AddRange(new Control[] { _btnAntes, _lblPagina, _btnDespues, _lblAviso });
            _btnAntes.Visible = _btnDespues.Visible = hoja.Paginas.Count > 1;
            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            var btnPdf = Ui.Boton("Guardar PDF (F6)", 160);
            var btnImprimir = Ui.Boton("Imprimir (F7)", 130);
            _fondo.Controls.Add(_papel);
            Controls.Add(_fondo);
            Controls.Add(arriba);
            Controls.Add(Ui.BarraBotones(btnCerrar, btnImprimir, btnPdf));
            btnCerrar.Click += (s, e) => Close();
            btnPdf.Click += (s, e) => GuardarPdf();
            btnImprimir.Click += (s, e) => Imprimir();
            _btnAntes.Click += (s, e) => Ir(_pagina - 1);
            _btnDespues.Click += (s, e) => Ir(_pagina + 1);
            _fondo.Resize += (s, e) => Centrar();
            FormClosed += (s, e) => _papel.Image?.Dispose();
            Load += (s, e) => Ir(0);
            Shown += (s, e) => btnPdf.Focus();
        }

        private void Ir(int pagina)
        {
            if (pagina < 0 || pagina >= _hoja.Paginas.Count) return;
            _pagina = pagina;
            float ppp = Math.Max(72, (_fondo.ClientSize.Width - 50) / (Hoja.AnchoMm / 25.4f)); // que se vea el ancho completo
            var img = new Bitmap((int)(Hoja.AnchoMm / 25.4f * ppp), (int)(Hoja.AltoMm / 25.4f * ppp));
            img.SetResolution(ppp, ppp);
            using (var g = Graphics.FromImage(img))
            {
                g.Clear(Color.White);
                DibujoHoja.Dibujar(g, _hoja, pagina);
            }
            var anterior = _papel.Image;
            _papel.Image = img;
            anterior?.Dispose();
            _lblPagina.Text = $"Página {pagina + 1} de {_hoja.Paginas.Count}";
            _btnAntes.Enabled = pagina > 0;
            _btnDespues.Enabled = pagina < _hoja.Paginas.Count - 1;
            Centrar();
        }

        private void Centrar()
        {
            _fondo.AutoScrollPosition = Point.Empty;
            _papel.Location = new Point(Math.Max(10, (_fondo.ClientSize.Width - _papel.Width) / 2), 14);
        }

        private void GuardarPdf()
        {
            using (var d = new SaveFileDialog { Title = "Guardar en PDF", Filter = "Documento PDF (*.pdf)|*.pdf", DefaultExt = "pdf", FileName = _archivo })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if (Ui.Intentar(this, () => File.WriteAllBytes(d.FileName, PdfTicket.Crear(_hoja)))) _lblAviso.Text = "PDF guardado: " + Path.GetFileName(d.FileName);
            }
        }

        private void Imprimir()
        {
            if (PrinterSettings.InstalledPrinters.Count == 0)
            {
                Ui.Aviso(this, "Este equipo no tiene impresoras instaladas. Puede guardar el documento en PDF.");
                return;
            }
            using (var doc = new PrintDocument { DocumentName = Text, OriginAtMargins = false })
            using (var d = new PrintDialog { Document = doc, UseEXDialog = true })
            {
                int pagina = 0;
                doc.BeginPrint += (s, e) => pagina = 0;
                doc.PrintPage += (s, e) =>
                {
                    e.Graphics.TranslateTransform(-e.PageSettings.HardMarginX, -e.PageSettings.HardMarginY); // en centésimas de pulgada: desde el borde del papel
                    DibujoHoja.Dibujar(e.Graphics, _hoja, pagina++);
                    e.HasMorePages = pagina < _hoja.Paginas.Count;
                };
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if (Ui.Intentar(this, doc.Print)) _lblAviso.Text = "Enviado a la impresora";
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            switch (tecla)
            {
                case Keys.Escape: Close(); return true;
                case Keys.F6: GuardarPdf(); return true;
                case Keys.F7: Imprimir(); return true;
                case Keys.PageUp: Ir(_pagina - 1); return true;
                case Keys.PageDown: Ir(_pagina + 1); return true;
            }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }
}
