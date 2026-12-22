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
            Ui.EstiloDialogo(this, "Datos del negocio", 610, 510);
            var t = Ui.Tabla(190);
            var nombre = Ui.Campo(t, "Nombre del negocio:", Ui.Texto(100));
            var rut = Ui.Campo(t, "RUT:", Ui.Texto(12));
            var giro = Ui.Campo(t, "Giro:", Ui.Texto(150));
            var direccion = Ui.Campo(t, "Dirección:", Ui.Texto(200));
            var telefono = Ui.Campo(t, "Teléfono:", Ui.Texto(30));
            var iva = Ui.Campo(t, "IVA (%):", new NumericUpDown { Minimum = 0, Maximum = 50, DecimalPlaces = 0 });
            var sinStock = Ui.Campo(t, "Vender sin stock:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            var pie = Ui.Campo(t, "Mensaje al pie del comprobante:", Ui.Texto(200));
            var muestra = new PictureBox { Size = new Size(130, 72), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(3) };
            var btnLogo = Ui.Boton("Elegir archivo...");
            var btnSinLogo = Ui.Boton("Quitar", 80);
            var filaLogo = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            filaLogo.Controls.AddRange(new Control[] { muestra, btnLogo, btnSinLogo });
            Ui.Campo(t, "Logo (inicio y comprobante):", filaLogo);
            byte[] logo = null;
            bool logoCambiado = false;
            void MostrarLogo(byte[] nuevo)
            {
                logo = nuevo;
                var anterior = muestra.Image;
                muestra.Image = Ui.Imagen(nuevo);
                anterior?.Dispose();
                btnSinLogo.Enabled = nuevo != null;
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
                if (Ui.Intentar(this, () =>
                {
                    ConfigNegocio.Guardar("NEGOCIO_NOMBRE", nombre.Text.Trim());
                    ConfigNegocio.Guardar("NEGOCIO_RUT", rut.Text.Trim().Length > 0 ? Rut.Formatear(rut.Text) : "");
                    ConfigNegocio.Guardar("NEGOCIO_GIRO", giro.Text.Trim());
                    ConfigNegocio.Guardar("NEGOCIO_DIRECCION", direccion.Text.Trim());
                    ConfigNegocio.Guardar("NEGOCIO_TELEFONO", telefono.Text.Trim());
                    ConfigNegocio.Guardar("IVA_PORCENTAJE", ((int)iva.Value).ToString(CultureInfo.InvariantCulture));
                    ConfigNegocio.Guardar("PERMITIR_VENTA_SIN_STOCK", sinStock.SelectedIndex == 1 ? "SI" : "NO");
                    ConfigNegocio.Guardar("MENSAJE_PIE_COMPROBANTE", pie.Text.Trim());
                    if (logoCambiado) LogoRepo.Guardar(logo);
                }))
                {
                    DialogResult = DialogResult.OK;
                    Close();
                }
            };
        }
    }
}
