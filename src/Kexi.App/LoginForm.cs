using System;
using System.Drawing;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Inicio de sesión. Si el usuario debe cambiar su clave, se le pide antes de entrar.</summary>
    internal class LoginForm : Ventana
    {
        private readonly TextBox _txtUsuario = new TextBox { MaxLength = 40 };
        private readonly TextBox _txtClave = new TextBox { MaxLength = 100, UseSystemPasswordChar = true };
        private readonly Label _lblError = new Label { ForeColor = Estilo.Error, AutoSize = false, Height = 24, TextAlign = ContentAlignment.MiddleCenter };

        public Usuario UsuarioIngresado { get; private set; }

        /// <param name="logo">Imagen del negocio, o null.</param>
        public LoginForm(string nombreNegocio, byte[] logo = null)
        {
            Text = "Kexi - Iniciar sesión";
            Font = Estilo.Normal;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(400, 412);
            BackColor = Estilo.Superficie;

            var titulo = new Label { Text = "Kexi", Font = Estilo.Titulo, ForeColor = Color.White, Dock = DockStyle.Top, Height = 50, TextAlign = ContentAlignment.BottomCenter };
            var negocio = new Label { Text = nombreNegocio, Font = Estilo.Subtitulo, ForeColor = Estilo.Actual.LateralSuave, Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopCenter, UseMnemonic = false };
            var btnEntrar = new BotonKexi("Entrar") { Height = 42, Aspecto = Aspecto.Principal, Font = Estilo.Negrita };
            var btnSalir = new BotonKexi("Salir") { Height = 36, DialogResult = DialogResult.Cancel };
            _txtUsuario.Font = _txtClave.Font = Estilo.Subtitulo;
            var franja = new Panel { Dock = DockStyle.Top, Height = 98, BackColor = Estilo.Actual.Lateral };
            franja.Controls.Add(negocio);
            franja.Controls.Add(titulo);

            var col = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(50, 8, 50, 10), ColumnCount = 1 };
            foreach (var c in new Control[]
            {
                new Label { Text = "Usuario", AutoSize = true, Margin = new Padding(0, 14, 3, 2) }, _txtUsuario,
                new Label { Text = "Clave", AutoSize = true, Margin = new Padding(0, 10, 3, 2) }, _txtClave, _lblError, btnEntrar, btnSalir
            })
            {
                if (!(c is Label l && l.AutoSize)) c.Dock = DockStyle.Fill;
                col.Controls.Add(c);
            }

            col.Controls.Add(new Panel { Height = 0 }); // ocupa lo que sobra, para no estirar el último botón

            var version = Ui.EtiquetaVersion();
            Controls.Add(col);
            Controls.Add(version);
            Controls.Add(franja);
            var imagen = Ui.Imagen(logo);
            if (imagen != null)
            {
                var cuadro = new Panel { Dock = DockStyle.Top, Height = 118, BackColor = Estilo.Actual.Lateral };
                bool papel = NecesitaPapel(imagen);
                cuadro.Paint += (s, e) => DibujarLogo(e.Graphics, cuadro.ClientSize, imagen, papel);
                Controls.Add(cuadro);
                ClientSize = new Size(ClientSize.Width, ClientSize.Height + 118);
                FormClosed += (s, e) => imagen.Dispose();
            }

            AcceptButton = btnEntrar;
            CancelButton = btnSalir;
            btnEntrar.Click += (s, e) => Entrar();
            Shown += (s, e) => _txtUsuario.Focus();
        }

        /// <summary>Un logo transparente o de fondo blanco se hizo para papel: necesita un margen blanco.</summary>
        private static bool NecesitaPapel(Image imagen)
        {
            var esquina = ((Bitmap)imagen).GetPixel(0, 0);
            return esquina.A < 250 || esquina.GetBrightness() > 0.93f;
        }

        /// <summary>El logo centrado en la franja, con el blanco justo alrededor y no de lado a lado.</summary>
        private static void DibujarLogo(Graphics g, Size area, Image imagen, bool papel)
        {
            int arriba = Estilo.Px(18), margen = papel ? Estilo.Px(8) : 0;
            float alto = area.Height - arriba - margen * 2, ancho = area.Width - Estilo.Px(100) - margen * 2;
            float f = Math.Min(alto / imagen.Height, ancho / imagen.Width);
            int w = Math.Max(1, (int)(imagen.Width * f)), h = Math.Max(1, (int)(imagen.Height * f));
            var donde = new Rectangle((area.Width - w) / 2, arriba + margen + ((int)alto - h) / 2, w, h);
            if (papel) Formas.Llenar(g, Rectangle.Inflate(donde, margen, margen), Estilo.Px(10), Color.White, Color.Empty);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(imagen, donde);
        }

        private void Entrar()
        {
            _lblError.Text = "";
            if (_txtUsuario.Text.Trim().Length == 0) { _txtUsuario.Focus(); return; }

            Usuario u = null;
            if (!Ui.Intentar(this, () => u = UsuarioRepo.Login(_txtUsuario.Text, _txtClave.Text))) return;
            if (u == null)
            {
                AuditoriaRepo.Anotar("ENTRADA_FALLIDA", _txtUsuario.Text.Trim());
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

            AuditoriaRepo.Anotar("ENTRADA", null, u.Id);
            UsuarioIngresado = u;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
