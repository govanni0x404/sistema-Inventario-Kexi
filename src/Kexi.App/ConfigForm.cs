using System;
using System.Drawing;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Ventana para indicar si este equipo es la Caja principal o un secundario, y dónde está la BD.</summary>
    internal class ConfigForm : Ventana
    {
        private readonly RadioButton _rbCaja = new RadioButton { Text = "Caja principal (aquí está la base de datos)", AutoSize = true };
        private readonly RadioButton _rbSecundario = new RadioButton { Text = "Equipo secundario (se conecta a la Caja)", AutoSize = true };
        private readonly TextBox _txtServidor = new TextBox();
        private readonly NumericUpDown _numPuerto = new NumericUpDown { Minimum = 1, Maximum = 65535 };
        private readonly TextBox _txtRuta = new TextBox();
        private readonly TextBox _txtUsuario = new TextBox();
        private readonly TextBox _txtClave = new TextBox { UseSystemPasswordChar = true };
        private readonly TextBox _txtEquipo = new TextBox();
        private readonly CheckBox _chkPreventa = new CheckBox { Text = "En este equipo solo se hacen preventas (no cobra ni ve la caja)", AutoSize = true };
        private readonly Label _lblEstado = new Label { AutoSize = false, Height = 40 };

        private readonly ConfigEquipo _original;

        public ConfigForm(ConfigEquipo cfg)
        {
            _original = cfg;
            Text = "Kexi - Configuración de conexión";
            Font = Estilo.Normal;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 485);
            BackColor = Estilo.Fondo;

            var tabla = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 12
            };
            tabla.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
            tabla.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var titulo = new Label { Text = "¿Qué rol cumple este equipo?", Font = Estilo.Negrita, AutoSize = true };
            tabla.Controls.Add(titulo, 0, 0); tabla.SetColumnSpan(titulo, 2);
            tabla.Controls.Add(_rbCaja, 0, 1); tabla.SetColumnSpan(_rbCaja, 2);
            tabla.Controls.Add(_rbSecundario, 0, 2); tabla.SetColumnSpan(_rbSecundario, 2);

            Fila(tabla, 3, "Servidor (IP):", _txtServidor);
            Fila(tabla, 4, "Puerto:", _numPuerto);
            Fila(tabla, 5, "Base de datos:", _txtRuta);
            Fila(tabla, 6, "Usuario BD:", _txtUsuario);
            Fila(tabla, 7, "Clave BD:", _txtClave);
            Fila(tabla, 8, "Nombre equipo:", _txtEquipo);

            tabla.Controls.Add(_chkPreventa, 0, 9); tabla.SetColumnSpan(_chkPreventa, 2);
            tabla.Controls.Add(_lblEstado, 0, 10); tabla.SetColumnSpan(_lblEstado, 2);
            _lblEstado.Dock = DockStyle.Fill;

            var botones = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true };
            var btnGuardar = Ui.Boton("Guardar", 110);
            var btnCancelar = Ui.Boton("Cancelar", 110);
            var btnProbar = Ui.Boton("Probar conexión", 140);
            btnCancelar.DialogResult = DialogResult.Cancel;
            btnGuardar.Aspecto = Aspecto.Principal;
            botones.Controls.AddRange(new Control[] { btnGuardar, btnCancelar, btnProbar });
            tabla.Controls.Add(botones, 0, 11); tabla.SetColumnSpan(botones, 2);

            Controls.Add(tabla);
            AcceptButton = btnGuardar;
            CancelButton = btnCancelar;

            // Cargar valores actuales
            _rbCaja.Checked = cfg.Modo == ModoEquipo.Caja;
            _rbSecundario.Checked = cfg.Modo == ModoEquipo.Secundario;
            _txtServidor.Text = cfg.Servidor;
            _numPuerto.Value = cfg.Puerto;
            _txtRuta.Text = cfg.RutaBd;
            _txtUsuario.Text = cfg.Usuario;
            _txtClave.Text = cfg.Clave;
            _txtEquipo.Text = cfg.NombreEquipo;
            _chkPreventa.Checked = cfg.SoloPreventa;

            _rbCaja.CheckedChanged += (s, e) => { if (_rbCaja.Checked && _txtServidor.Text.Trim().Length == 0) _txtServidor.Text = "localhost"; };
            btnProbar.Click += (s, e) => Probar();
            btnGuardar.Click += (s, e) => Guardar();
        }

        private static void Fila(TableLayoutPanel t, int fila, string texto, Control c)
        {
            t.Controls.Add(new Label { Text = texto, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) }, 0, fila);
            c.Dock = DockStyle.Fill;
            t.Controls.Add(c, 1, fila);
        }

        private static bool EsEsteEquipo(string servidor) =>
            servidor.Equals("localhost", StringComparison.OrdinalIgnoreCase) || servidor.StartsWith("127.") || servidor == "::1" ||
            servidor.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase) || RedLocal.Direcciones().Contains(servidor);

        private ConfigEquipo LeerFormulario() => new ConfigEquipo
        {
            Modo = _rbCaja.Checked ? ModoEquipo.Caja : ModoEquipo.Secundario,
            Servidor = _txtServidor.Text.Trim(),
            Puerto = (int)_numPuerto.Value,
            RutaBd = _txtRuta.Text.Trim(),
            Usuario = _txtUsuario.Text.Trim(),
            Clave = _txtClave.Text,
            SoloPreventa = _chkPreventa.Checked,
            AnchoPapel = _original.AnchoPapel,
            Colores = _original.Colores,
            TemaOscuro = _original.TemaOscuro,
            TamanoLetra = _original.TamanoLetra,
            RespaldoAutomatico = _original.RespaldoAutomatico,
            CarpetaRespaldos = _original.CarpetaRespaldos,
            CarpetaCopia = _original.CarpetaCopia,
            NombreEquipo = _txtEquipo.Text.Trim().Length > 0 ? _txtEquipo.Text.Trim() : Environment.MachineName
        };

        private bool Probar()
        {
            _lblEstado.ForeColor = Estilo.TextoSuave;
            _lblEstado.Text = "Probando conexión...";
            Cursor = Cursors.WaitCursor;
            Refresh();
            var error = Db.ProbarConexion(LeerFormulario());
            Cursor = Cursors.Default;
            if (error == null)
            {
                _lblEstado.ForeColor = Estilo.Ok;
                _lblEstado.Text = "Conexión correcta.";
                return true;
            }
            _lblEstado.ForeColor = Estilo.Error;
            _lblEstado.Text = "Error: " + error;
            return false;
        }

        private void Guardar()
        {
            if (_txtServidor.Text.Trim().Length == 0 || _txtRuta.Text.Trim().Length == 0)
            {
                MessageBox.Show("Ingrese el servidor y la base de datos.", "Kexi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (_rbSecundario.Checked && EsEsteEquipo(_txtServidor.Text.Trim()))
            {
                MessageBox.Show("Un equipo secundario debe tener la dirección de la Caja, no la suya.\n\n" +
                    "En la Caja, abra Configuración → Conectar otro equipo: ahí aparece la dirección.", "Kexi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtServidor.Focus();
                return;
            }
            if (!Probar() &&
                MessageBox.Show("La conexión falló. ¿Guardar de todas formas?", "Kexi",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            LeerFormulario().Guardar();
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
