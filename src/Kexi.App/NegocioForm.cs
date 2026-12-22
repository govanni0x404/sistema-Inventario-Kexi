using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Datos del negocio y opciones generales (compartidos por todos los equipos).</summary>
    internal class NegocioForm : Ventana
    {
        public NegocioForm()
        {
            Ui.EstiloDialogo(this, "Datos del negocio", 610, 545);
            var t = Ui.Tabla(190);
            var nombre = Ui.Campo(t, "Nombre del negocio:", Ui.Texto(100));
            var rut = Ui.Campo(t, "RUT:", Ui.Texto(12));
            var giro = Ui.Campo(t, "Giro:", Ui.Texto(150));
            var direccion = Ui.Campo(t, "Dirección:", Ui.Texto(200));
            var telefono = Ui.Campo(t, "Teléfono:", Ui.Texto(30));
            var iva = Ui.Campo(t, "IVA (%):", new NumericUpDown { Minimum = 0, Maximum = 50, DecimalPlaces = 0 });
            var sinStock = Ui.Campo(t, "Vender sin stock:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            var letras = Ui.Campo(t, "Letras para buscar al vender:", new NumericUpDown { Minimum = 1, Maximum = 10, DecimalPlaces = 0 });
            var pie = Ui.Campo(t, "Mensaje al pie del comprobante:", Ui.Texto(200));
            var muestra = new PictureBox { Size = new Size(130, 72), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(3) };
            var btnLogo = Ui.Boton("Elegir archivo...");
            var btnSinLogo = Ui.Boton("Quitar", 80);
            var filaLogo = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            filaLogo.Controls.AddRange(new Control[] { muestra, btnLogo, btnSinLogo });
            Ui.Campo(t, "Logo (inicio y comprobante):", filaLogo);
            Ui.Completo(t, new Label { AutoSize = true }); // la última fila se estira con el espacio que sobra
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
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar));
            AcceptButton = btnGuardar;
            CancelButton = btnCancelar;

            btnGuardar.Click += (s, e) =>
            {
                if (nombre.Text.Trim().Length == 0) { Ui.Aviso(this, "Ingrese el nombre del negocio."); return; }
                if (rut.Text.Trim().Length > 0 && !Rut.EsValido(rut.Text)) { Ui.Aviso(this, "El RUT del negocio no es válido."); return; }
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
    }
}
