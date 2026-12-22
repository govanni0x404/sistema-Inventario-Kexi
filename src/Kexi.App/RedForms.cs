using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>
    /// Aparece si la red se corta justo al guardar. No deja hacer nada más hasta saber si la operación
    /// quedó guardada: así nadie cobra dos veces la misma venta.
    /// </summary>
    internal class ComprobandoForm : Ventana
    {
        private readonly Func<bool?> _comprobar;
        private bool? _resultado;
        private bool _cerrar;

        private ComprobandoForm(Func<bool?> comprobar)
        {
            _comprobar = comprobar;
            Ui.EstiloDialogo(this, "Se cortó la conexión", 500, 250);
            ControlBox = false;
            var btn = Ui.Boton("Dejar de esperar", 150);
            btn.Click += (s, e) =>
            {
                if (!Ui.Confirmar(this, "Si deja de esperar no sabrá si la operación quedó guardada.\n\n¿Seguro?")) return;
                Terminar();
            };
            var texto = new Label
            {
                Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 0),
                Text = "La conexión con la Caja se cortó justo al guardar.\n\nNO repita la operación ni cobre de nuevo. Kexi está comprobando si quedó guardada y le avisará apenas vuelva la conexión.\n\n" +
                       "Revise el cable o el wifi, y que la Caja esté encendida."
            };
            Controls.Add(texto);
            Controls.Add(new ProgressBar { Style = ProgressBarStyle.Marquee, Dock = DockStyle.Bottom, Height = 18 });
            Controls.Add(Ui.BarraBotones(btn));
            FormClosing += (s, e) => e.Cancel = !_cerrar;
            Shown += async (s, e) =>
            {
                while (!_cerrar)
                {
                    var r = await Task.Run(_comprobar);
                    if (_cerrar) return;
                    if (r != null) { _resultado = r; Terminar(); return; }
                    await Task.Delay(2000);
                }
            };
        }

        // El lector de códigos termina en Enter: no debe apretar el botón por accidente
        protected override bool ProcessCmdKey(ref Message msg, Keys tecla) =>
            tecla == Keys.Enter || tecla == Keys.Space || base.ProcessCmdKey(ref msg, tecla);

        private void Terminar()
        {
            _cerrar = true;
            Close();
        }

        public static bool? Esperar(Func<bool?> comprobar)
        {
            // La importación guarda en segundo plano: la ventana debe abrirse desde el hilo de la pantalla
            var principal = Application.OpenForms.Count > 0 ? Application.OpenForms[0] : null;
            if (principal != null && principal.InvokeRequired)
                return (bool?)principal.Invoke(new Func<bool?>(() => Esperar(comprobar)));
            using (var f = new ComprobandoForm(comprobar))
            {
                f.ShowDialog(ActiveForm);
                return f._resultado;
            }
        }
    }

    /// <summary>En la Caja: muestra los datos que hay que escribir en el otro equipo.</summary>
    internal class ConectarOtroForm : Ventana
    {
        public ConectarOtroForm(ConfigEquipo cfg)
        {
            Ui.EstiloDialogo(this, "Conectar otro equipo a esta Caja", 600, 440);
            var ips = RedLocal.Direcciones();
            var t = Ui.Tabla(150);
            Ui.Completo(t, new Label { Text = "En el otro equipo, abra Kexi, elija \"Equipo secundario\" y escriba:", AutoSize = true, Margin = new Padding(3, 3, 3, 8) });
            Dato(t, "Servidor (IP):", ips.Count == 0 ? "(este equipo no está conectado a una red)" : ips[0]);
            Dato(t, "Puerto:", cfg.Puerto.ToString());
            Dato(t, "Base de datos:", cfg.RutaBd);
            Dato(t, "Usuario BD:", cfg.Usuario);
            var clave = Dato(t, "Clave BD:", cfg.Clave);
            clave.UseSystemPasswordChar = true;
            var otras = ips.Count > 1 ? $"Si con {ips[0]} no conecta, pruebe con: {string.Join(", ", ips.Skip(1))}\n\n" : "";
            Ui.Completo(t, new Label
            {
                Height = 130, ForeColor = Estilo.TextoSuave, Margin = new Padding(3, 10, 3, 3),
                Text = otras + "• Los dos equipos deben estar en la misma red (mismo router).\n" +
                       "• El firewall de Windows de esta Caja debe permitir el puerto " + cfg.Puerto + ".\n" +
                       "• Cada equipo necesita un nombre distinto.\n" +
                       "• Si la dirección cambia sola, pida en el router una IP fija para esta Caja."
            });
            Ui.Completo(t, new Label());
            var btn = Ui.Boton("Cerrar (Esc)");
            btn.DialogResult = DialogResult.Cancel;
            CancelButton = btn;
            Controls.Add(t);
            var btnVer = Ui.Boton("Mostrar clave", 130);
            btnVer.Click += (s, e) =>
            {
                clave.UseSystemPasswordChar = !clave.UseSystemPasswordChar;
                btnVer.Text = clave.UseSystemPasswordChar ? "Mostrar clave" : "Ocultar clave";
            };
            Controls.Add(Ui.BarraBotones(btn, btnVer));
            Shown += (s, e) => btn.Focus();
        }

        // Casillas de solo lectura: se pueden copiar
        private static TextBox Dato(TableLayoutPanel t, string etiqueta, string valor) =>
            Ui.Campo(t, etiqueta, new TextBox { Text = valor, ReadOnly = true, Font = Estilo.Negrita });
    }
}
