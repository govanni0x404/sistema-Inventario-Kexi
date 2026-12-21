using System;
using System.Drawing;
using System.Drawing.Printing;
using System.Drawing.Text;
using System.IO;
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
    }

    /// <summary>Vista previa del comprobante: guardar en PDF, imprimir o solo cerrar (Enter o Esc).</summary>
    internal class ComprobanteForm : Form
    {
        private const float Zoom = 1.45f;
        private readonly Venta _venta;
        private readonly DatosNegocio _negocio;
        private readonly Panel _fondo = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.FromArgb(150, 155, 163) };
        private readonly PictureBox _papel = new PictureBox { BackColor = Color.White, SizeMode = PictureBoxSizeMode.AutoSize };
        private readonly RadioButton _rb58 = new RadioButton { Text = "58 mm", AutoSize = true, Margin = new Padding(6, 6, 3, 3) };
        private readonly RadioButton _rb80 = new RadioButton { Text = "80 mm", AutoSize = true, Margin = new Padding(6, 6, 3, 3) };
        private readonly Label _lblAviso = new Label { AutoSize = true, ForeColor = Estilo.Ok, Margin = new Padding(16, 8, 3, 3) };
        private Ticket _ticket;

        /// <param name="recienVendida">true al terminar una venta: muestra el vuelto en grande.</param>
        public ComprobanteForm(Venta venta, DatosNegocio negocio, bool recienVendida)
        {
            _venta = venta;
            _negocio = negocio;
            Text = "Comprobante N° " + venta.Folio.ToString("000000");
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

            var btnCerrar = Ui.Boton(recienVendida ? "Nueva venta (Enter)" : "Cerrar (Esc)", 165);
            var btnPdf = Ui.Boton("Guardar PDF (F6)", 150);
            var btnImprimir = Ui.Boton("Imprimir (F7)", 130);
            btnCerrar.Click += (s, e) => Close();
            btnPdf.Click += (s, e) => GuardarPdf();
            btnImprimir.Click += (s, e) => Imprimir();

            _fondo.Controls.Add(_papel);
            Controls.Add(_fondo);
            Controls.Add(opciones);
            if (recienVendida)
                Controls.Add(new Label
                {
                    Dock = DockStyle.Top, Height = 64, Font = Estilo.Titulo, TextAlign = ContentAlignment.MiddleCenter,
                    ForeColor = Color.White, BackColor = Estilo.Ok,
                    Text = venta.Vuelto > 0 ? "Vuelto: " + Clp.Formatear(venta.Vuelto) : "Venta registrada"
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
            ConfigEquipo.Actual.AnchoPapel = _ticket.AnchoPapelMm;
            // Se recuerda para la próxima vez; si Windows no deja escribir el archivo, igual sirve por hoy
            try { ConfigEquipo.Actual.Guardar(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        private void Armar()
        {
            _ticket = Ticket.DeVenta(_venta, _negocio, _rb58.Checked ? 58 : 80);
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
                FileName = $"Comprobante-{_venta.Folio:000000}.pdf"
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

    /// <summary>Ventas realizadas: buscar por fecha y volver a ver el comprobante.</summary>
    internal class VentasForm : Form
    {
        private readonly DateTimePicker _desde = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 120, Margin = new Padding(3, 5, 10, 3) };
        private readonly DateTimePicker _hasta = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 120, Margin = new Padding(3, 5, 10, 3) };
        private readonly Label _lblTotal = new Label { AutoSize = true, Font = Estilo.Negrita, Margin = new Padding(16, 9, 3, 3) };
        private readonly DataGridView _grilla = Ui.Grilla();

        public VentasForm()
        {
            Text = Sesion.Usuario.EsAdmin ? "Ventas realizadas" : "Mis ventas";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(960, 620);
            MinimumSize = new Size(760, 400);
            ShowInTaskbar = false;
            BackColor = Estilo.Fondo;

            var arriba = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(10, 4, 10, 4), WrapContents = false };
            arriba.Controls.AddRange(new Control[]
            {
                new Label { Text = "Desde:", AutoSize = true, Margin = new Padding(3, 9, 3, 3) }, _desde,
                new Label { Text = "Hasta:", AutoSize = true, Margin = new Padding(3, 9, 3, 3) }, _hasta, _lblTotal
            });
            foreach (var (titulo, peso, derecha) in new[]
            {
                ("Comprobante", 80f, false), ("Fecha", 110f, false), ("Cajero", 130f, false), ("Caja", 110f, false), ("Pago", 170f, false), ("Total", 90f, true)
            })
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable };
                if (derecha) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                _grilla.Columns.Add(c);
            }
            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            var btnVer = Ui.Boton("Ver comprobante (Enter)", 190);
            btnCerrar.Click += (s, e) => Close();
            btnVer.Click += (s, e) => Ver();
            Controls.Add(_grilla);
            Controls.Add(arriba);
            Controls.Add(Ui.BarraBotones(btnCerrar, btnVer));

            _desde.ValueChanged += (s, e) => Cargar();
            _hasta.ValueChanged += (s, e) => Cargar();
            _grilla.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) Ver(); };
            Load += (s, e) => Cargar();
            Shown += (s, e) => _grilla.Focus();
        }

        private void Cargar()
        {
            const int max = 1000;
            System.Collections.Generic.List<VentaResumen> ventas = null;
            if (!Ui.Intentar(this, () => ventas = VentaRepo.Listar(_desde.Value, _hasta.Value, Sesion.Usuario.EsAdmin ? (int?)null : Sesion.Usuario.Id, max))) return;
            _grilla.Rows.Clear();
            long total = 0;
            foreach (var v in ventas)
            {
                int i = _grilla.Rows.Add(v.Folio.ToString("000000"), v.Fecha.ToString("dd-MM-yyyy HH:mm"), v.CajeroNombre, v.EquipoNombre, v.Medios, Clp.Formatear(v.Total));
                _grilla.Rows[i].Tag = v.Id;
                total += v.Total;
            }
            _lblTotal.Text = ventas.Count == max
                ? $"Se muestran las últimas {max} ventas: elija menos días"
                : $"{ventas.Count} venta(s)  ·  {Clp.Formatear(total)}";
        }

        private void Ver()
        {
            if (_grilla.CurrentRow == null) return;
            Venta v = null;
            DatosNegocio n = null;
            if (!Ui.Intentar(this, () => { v = VentaRepo.Obtener((int)_grilla.CurrentRow.Tag); n = ConfigNegocio.Datos(); }) || v == null) return;
            using (var f = new ComprobanteForm(v, n, recienVendida: false)) f.ShowDialog(this);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Escape) { Close(); return true; }
            if (tecla == Keys.Enter && _grilla.Focused) { Ver(); return true; }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }
}
