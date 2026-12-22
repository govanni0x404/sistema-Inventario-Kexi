using System.Globalization;
using System.Windows.Forms;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Configuraciones generales: cómo funciona Kexi en todos los equipos. Los datos de la empresa van en EmpresaForm.</summary>
    internal class GeneralForm : Ventana
    {
        public GeneralForm()
        {
            Ui.EstiloDialogo(this, "Configuraciones generales", 640, 380);
            var t = Ui.Tabla(230);
            Ui.Completo(t, new Label { Text = "Ventas", AutoSize = true, Font = Estilo.Negrita, Margin = new Padding(3, 3, 3, 6) });
            var iva = Ui.Campo(t, "IVA (%):", new NumericUpDown { Minimum = 0, Maximum = 50, DecimalPlaces = 0 });
            var sinStock = Ui.Campo(t, "Vender sin stock:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            var letras = Ui.Campo(t, "Letras para buscar al vender:", new NumericUpDown { Minimum = 1, Maximum = 10, DecimalPlaces = 0 });
            var pie = Ui.Campo(t, "Mensaje del comprobante:", Ui.Texto(200));
            Ui.Completo(t, new Label { Text = "Estos cambios valen para todos los equipos.", AutoSize = true, ForeColor = Estilo.TextoSuave, Margin = new Padding(3, 8, 3, 3) });
            sinStock.Items.AddRange(new object[] { "Bloquear la venta", "Permitir, mostrando un aviso" });

            var btnGuardar = Ui.Boton("Guardar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar));
            AcceptButton = btnGuardar;
            CancelButton = btnCancelar;

            // Si no se pudo leer, no se deja guardar: pisaría lo que hay con valores en blanco
            btnGuardar.Enabled = Ui.Intentar(this, () =>
            {
                iva.Value = decimal.Parse(ConfigNegocio.Obtener("IVA_PORCENTAJE", "19"), CultureInfo.InvariantCulture);
                sinStock.SelectedIndex = ConfigNegocio.Obtener("PERMITIR_VENTA_SIN_STOCK", "NO") == "SI" ? 1 : 0;
                letras.Value = ConfigNegocio.LetrasBuscar();
                pie.Text = ConfigNegocio.Obtener("MENSAJE_PIE_COMPROBANTE");
            });

            btnGuardar.Click += (s, e) =>
            {
                if (Ui.Intentar(this, () => ConfigNegocio.Guardar(new[]
                {
                    ("IVA_PORCENTAJE", "IVA %", ((int)iva.Value).ToString(CultureInfo.InvariantCulture)),
                    ("PERMITIR_VENTA_SIN_STOCK", "Vender sin stock", sinStock.SelectedIndex == 1 ? "SI" : "NO"),
                    (ConfigNegocio.ClaveLetrasBuscar, "Letras para buscar al vender", ((int)letras.Value).ToString(CultureInfo.InvariantCulture)),
                    ("MENSAJE_PIE_COMPROBANTE", "Mensaje al pie", pie.Text.Trim())
                }, null, false)))
                    DialogResult = DialogResult.OK;
            };
        }
    }
}
