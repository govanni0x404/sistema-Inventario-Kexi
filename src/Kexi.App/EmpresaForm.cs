using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Datos de la empresa y opciones generales (compartidos por todos los equipos).</summary>
    internal class EmpresaForm : Ventana
    {
        public EmpresaForm()
        {
            Ui.EstiloDialogo(this, "Empresa", 640, 480);
            var t = Ui.Tabla(190);
            var nombre = Ui.Campo(t, "Nombre de la empresa:", Ui.Texto(100));
            var rut = Ui.Campo(t, "RUT:", Ui.Texto(12));
            var giro = Ui.Campo(t, "Giro:", Ui.Texto(150));
            var direccion = Ui.Campo(t, "Dirección:", Ui.Texto(200));
            var telefono = Ui.Campo(t, "Teléfono:", Ui.Texto(30));
            var v = Ui.Tabla(210);
            var iva = Ui.Campo(v, "IVA (%):", new NumericUpDown { Minimum = 0, Maximum = 50, DecimalPlaces = 0 });
            var sinStock = Ui.Campo(v, "Vender sin stock:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            var letras = Ui.Campo(v, "Letras para buscar al vender:", new NumericUpDown { Minimum = 1, Maximum = 10, DecimalPlaces = 0 });
            var pie = Ui.Campo(v, "Mensaje al pie del comprobante:", Ui.Texto(200));
            var muestra = new PictureBox { Size = new Size(130, 72), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(3) };
            var btnLogo = Ui.Boton("Elegir archivo...");
            var btnSinLogo = Ui.Boton("Quitar", 80);
            var filaLogo = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            filaLogo.Controls.AddRange(new Control[] { muestra, btnLogo, btnSinLogo });
            Ui.Campo(t, "Logo (inicio y comprobante):", filaLogo);
            foreach (var x in new[] { t, v }) Ui.Completo(x, new Label { AutoSize = true }); // la última fila se estira con el espacio que sobra
            muestra.Paint += (s, e) => { if (muestra.Image == null) TextRenderer.DrawText(e.Graphics, "Sin logo", Estilo.Chica, muestra.ClientRectangle, Estilo.TextoSuave, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); };
            byte[] logo = null;
            bool logoCambiado = false;
            void MostrarLogo(byte[] nuevo)
            {
                logo = nuevo;
                var anterior = muestra.Image;
                muestra.Image = Ui.Imagen(nuevo);
                anterior?.Dispose();
                btnSinLogo.Enabled = nuevo != null;
                muestra.BackColor = nuevo == null ? Estilo.Campo : Color.White; // el logo se imprime sobre papel blanco
                muestra.Invalidate();
            }
            btnSinLogo.Enabled = false;
            btnSinLogo.Click += (s, e) => { MostrarLogo(null); logoCambiado = true; };
            btnLogo.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Title = "Elegir el logo", Filter = "Imágenes|*.png;*.jpg;*.jpeg;*.bmp;*.gif" })
                    if (d.ShowDialog(this) == DialogResult.OK && Ui.Intentar(this, () => MostrarLogo(LogoRepo.Preparar(d.FileName)))) logoCambiado = true;
            };
            sinStock.Items.AddRange(new object[] { "Bloquear la venta", "Permitir, mostrando un aviso" });

            Ui.Intentar(this, () =>
            {
                nombre.Text = ConfigNegocio.Obtener("NEGOCIO_NOMBRE");
                rut.Text = ConfigNegocio.Obtener("NEGOCIO_RUT");
                giro.Text = ConfigNegocio.Obtener("NEGOCIO_GIRO");
                direccion.Text = ConfigNegocio.Obtener("NEGOCIO_DIRECCION");
                telefono.Text = ConfigNegocio.Obtener("NEGOCIO_TELEFONO");
                iva.Value = decimal.Parse(ConfigNegocio.Obtener("IVA_PORCENTAJE", "19"), CultureInfo.InvariantCulture);
                sinStock.SelectedIndex = ConfigNegocio.Obtener("PERMITIR_VENTA_SIN_STOCK", "NO") == "SI" ? 1 : 0;
                letras.Value = ConfigNegocio.LetrasBuscar();
                pie.Text = ConfigNegocio.Obtener("MENSAJE_PIE_COMPROBANTE");
                MostrarLogo(LogoRepo.Obtener());
            });
            rut.Leave += (s, e) => { if (Rut.EsValido(rut.Text)) rut.Text = Rut.Formatear(rut.Text); };

            var btnGuardar = Ui.Boton("Guardar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar));
            Partes(("Datos", Icono.Documento, t), ("Ventas", Icono.Carrito, v), ("SII", Icono.Candado, Sii()), ("Folios", Icono.Lista, Folios()));
            AcceptButton = btnGuardar;
            CancelButton = btnCancelar;

            btnGuardar.Click += (s, e) =>
            {
                if (nombre.Text.Trim().Length == 0) { Ui.Aviso(this, "Ingrese el nombre de la empresa."); _ver(0); nombre.Focus(); return; }
                if (rut.Text.Trim().Length > 0 && !Rut.EsValido(rut.Text)) { Ui.Aviso(this, "El RUT de la empresa no es válido."); _ver(0); rut.Focus(); return; }
                if (Ui.Intentar(this, () => ConfigNegocio.Guardar(new[]
                {
                    ("NEGOCIO_NOMBRE", "Nombre", nombre.Text.Trim()), ("NEGOCIO_RUT", "RUT", rut.Text.Trim().Length > 0 ? Rut.Formatear(rut.Text) : ""),
                    ("NEGOCIO_GIRO", "Giro", giro.Text.Trim()), ("NEGOCIO_DIRECCION", "Dirección", direccion.Text.Trim()), ("NEGOCIO_TELEFONO", "Teléfono", telefono.Text.Trim()),
                    ("IVA_PORCENTAJE", "IVA %", ((int)iva.Value).ToString(CultureInfo.InvariantCulture)),
                    ("PERMITIR_VENTA_SIN_STOCK", "Vender sin stock", sinStock.SelectedIndex == 1 ? "SI" : "NO"), (ConfigNegocio.ClaveLetrasBuscar, "Letras para buscar al vender", ((int)letras.Value).ToString(CultureInfo.InvariantCulture)),
                    ("MENSAJE_PIE_COMPROBANTE", "Mensaje al pie", pie.Text.Trim())
                }, logo, logoCambiado)))
                {
                    DialogResult = DialogResult.OK;
                    Close();
                }
            };
        }

        private System.Action<int> _ver;

        /// <summary>Botones arriba que cambian lo que se ve abajo.</summary>
        private void Partes(params (string nombre, Icono icono, Control panel)[] partes)
        {
            var arriba = new TableLayoutPanel { Dock = DockStyle.Top, Height = 52, Padding = new Padding(14, 8, 14, 4), ColumnCount = partes.Length, RowCount = 1 };
            var botones = new BotonKexi[partes.Length];
            _ver = n =>
            {
                for (int i = 0; i < partes.Length; i++)
                {
                    partes[i].panel.Visible = i == n;
                    botones[i].Aspecto = i == n ? Aspecto.Principal : Aspecto.Normal;
                }
            };
            for (int i = 0; i < partes.Length; i++)
            {
                int n = i;
                arriba.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / partes.Length));
                botones[i] = new BotonKexi(partes[i].nombre, 16, partes[i].icono) { Dock = DockStyle.Fill, Margin = new Padding(3), TabStop = false };
                botones[i].Click += (s, e) => _ver(n);
                arriba.Controls.Add(botones[i], i, 0);
                partes[i].panel.Dock = DockStyle.Fill;
                Controls.Add(partes[i].panel);
                partes[i].panel.BringToFront(); // Dock.Fill va último: ocupa lo que dejan las barras
            }
            Controls.Add(arriba);
            _ver(0);
        }

        private static Label Proximamente(string texto) => new Label { Text = "PRÓXIMAMENTE\n" + texto, AutoSize = true, ForeColor = Estilo.Acento, Margin = new Padding(3, 4, 3, 12) };

        /// <summary>Solo el diseño: todavía no guarda ni pide nada. La clave no se debe guardar hasta que exista la conexión con el SII.</summary>
        private static Control Sii()
        {
            var t = Ui.Tabla(190);
            Ui.Completo(t, Proximamente("Aquí se conectará Kexi con el SII para emitir boletas y facturas electrónicas. Por ahora no se puede llenar."));
            Ui.Campo(t, "RUT del representante:", new TextBox { Enabled = false });
            Ui.Campo(t, "Clave del SII:", new TextBox { Enabled = false });
            Ui.Campo(t, "Certificado digital:", new TextBox { Enabled = false });
            Ui.Campo(t, "Clave del certificado:", new TextBox { Enabled = false });
            var ambiente = Ui.Campo(t, "Ambiente:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Enabled = false });
            ambiente.Items.AddRange(new object[] { "Certificación (pruebas)", "Producción (ventas reales)" });
            ambiente.SelectedIndex = 0;
            Ui.Completo(t, new Label { AutoSize = true });
            return t;
        }

        private static Control Folios()
        {
            var p = new Panel { Padding = new Padding(16, 10, 16, 8) };
            var g = Ui.Grilla();
            foreach (var (titulo, peso) in new[] { ("Documento", 220f), ("Desde", 70f), ("Hasta", 70f), ("Quedan", 70f), ("Vence", 90f) }) g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable });
            foreach (var d in new[] { "Boleta electrónica (39)", "Factura electrónica (33)", "Nota de crédito electrónica (61)", "Guía de despacho electrónica (52)" }) g.Rows.Add(d, "—", "—", "—", "—");
            g.DefaultCellStyle.ForeColor = g.DefaultCellStyle.SelectionForeColor = Estilo.Apagado;
            g.DefaultCellStyle.SelectionBackColor = Estilo.Superficie;
            g.TabStop = false;
            var aviso = Proximamente("Aquí se cargarán los folios (archivos CAF) que entrega el SII, y se repartirán entre las cajas.");
            aviso.AutoSize = false;
            aviso.Dock = DockStyle.Top;
            aviso.Height = 62;
            var cargar = Ui.Boton("Cargar folios...", 150);
            cargar.Enabled = false;
            var abajo = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46 };
            abajo.Controls.Add(cargar);
            p.Controls.Add(g);
            p.Controls.Add(aviso);
            p.Controls.Add(abajo);
            return p;
        }
    }
}
