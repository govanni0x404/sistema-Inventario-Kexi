using System;
using System.Drawing;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Inicio de sesión. Si el usuario debe cambiar su clave, se le pide antes de entrar.</summary>
    internal class LoginForm : Form
    {
        private readonly TextBox _txtUsuario = new TextBox { MaxLength = 40 };
        private readonly TextBox _txtClave = new TextBox { MaxLength = 100, UseSystemPasswordChar = true };
        private readonly Label _lblError = new Label { ForeColor = Estilo.Error, AutoSize = false, Height = 24, TextAlign = ContentAlignment.MiddleCenter };

        public Usuario UsuarioIngresado { get; private set; }

        public LoginForm(string nombreNegocio)
        {
            Text = "Kexi - Iniciar sesión";
            Font = Estilo.Normal;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(400, 380);
            BackColor = Color.White;

            var titulo = new Label { Text = "Kexi", Font = Estilo.Titulo, ForeColor = Estilo.Primario, AutoSize = false, Height = 50, TextAlign = ContentAlignment.MiddleCenter };
            var negocio = new Label { Text = nombreNegocio, Font = Estilo.Subtitulo, ForeColor = Estilo.TextoSuave, AutoSize = false, Height = 28, TextAlign = ContentAlignment.MiddleCenter };
            var btnEntrar = new Button { Text = "Entrar", Height = 38, BackColor = Estilo.Primario, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = Estilo.Negrita };
            btnEntrar.FlatAppearance.BorderSize = 0;
            var btnSalir = new Button { Text = "Salir", Height = 32, DialogResult = DialogResult.Cancel };

            var col = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(50, 20, 50, 10), ColumnCount = 1 };
            foreach (var c in new Control[]
            {
                titulo, negocio, new Label { Text = "Usuario", AutoSize = true, Margin = new Padding(3, 14, 3, 2) }, _txtUsuario,
                new Label { Text = "Clave", AutoSize = true, Margin = new Padding(3, 10, 3, 2) }, _txtClave, _lblError, btnEntrar, btnSalir
            })
            {
                if (!(c is Label l && l.AutoSize)) c.Dock = DockStyle.Fill;
                col.Controls.Add(c);
            }

            var version = Ui.EtiquetaVersion();
            Controls.Add(version);
            version.Location = new Point(ClientSize.Width - version.PreferredWidth - 8, ClientSize.Height - version.PreferredHeight - 6);
            Controls.Add(col);

            AcceptButton = btnEntrar;
            CancelButton = btnSalir;
            btnEntrar.Click += (s, e) => Entrar();
            Shown += (s, e) => _txtUsuario.Focus();
        }

        private void Entrar()
        {
            _lblError.Text = "";
            if (_txtUsuario.Text.Trim().Length == 0) { _txtUsuario.Focus(); return; }

            Usuario u = null;
            if (!Ui.Intentar(this, () => u = UsuarioRepo.Login(_txtUsuario.Text, _txtClave.Text))) return;
            if (u == null)
            {
                _lblError.Text = "Usuario o clave incorrectos.";
                _txtClave.SelectAll();
                _txtClave.Focus();
                return;
            }

            if (u.DebeCambiarClave)
            {
                Ui.Info(this, "Por seguridad, debe crear una clave nueva antes de continuar.");
                using (var f = new CambiarClaveForm(u, forzado: true))
                    if (f.ShowDialog(this) != DialogResult.OK) return;
                u.DebeCambiarClave = false;
            }

            UsuarioIngresado = u;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
