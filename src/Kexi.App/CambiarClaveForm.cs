using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    internal class CambiarClaveForm : Ventana
    {
        private readonly Usuario _usuario;
        private readonly bool _forzado;
        private readonly TextBox _txtActual = new TextBox { MaxLength = 100, UseSystemPasswordChar = true };
        private readonly TextBox _txtNueva = new TextBox { MaxLength = 100, UseSystemPasswordChar = true };
        private readonly TextBox _txtRepetir = new TextBox { MaxLength = 100, UseSystemPasswordChar = true };

        /// <param name="forzado">true al entrar por primera vez: no se pide la clave actual (ya se validó).</param>
        public CambiarClaveForm(Usuario usuario, bool forzado)
        {
            _usuario = usuario;
            _forzado = forzado;
            Ui.EstiloDialogo(this, "Cambiar clave - " + usuario.Nombre, 440, forzado ? 210 : 250);

            var t = Ui.Tabla(140);
            if (!forzado) Ui.Campo(t, "Clave actual:", _txtActual);
            Ui.Campo(t, "Clave nueva:", _txtNueva);
            Ui.Campo(t, "Repetir clave:", _txtRepetir);
            Ui.Completo(t, new Label { Text = "Mínimo 4 caracteres.", ForeColor = Estilo.TextoSuave, AutoSize = true });

            var btnGuardar = Ui.Boton("Guardar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar));
            AcceptButton = btnGuardar;
            CancelButton = btnCancelar;
            btnGuardar.Click += (s, e) => Guardar();
        }

        private void Guardar()
        {
            if (!_forzado)
            {
                if (UsuarioRepo.Login(_usuario.NombreUsuario, _txtActual.Text) == null)
                {
                    Ui.Aviso(this, "La clave actual no es correcta.");
                    _txtActual.Focus();
                    return;
                }
            }
            if (_txtNueva.Text != _txtRepetir.Text)
            {
                Ui.Aviso(this, "Las claves nuevas no coinciden.");
                _txtRepetir.Focus();
                return;
            }
            if (_forzado && _txtNueva.Text == "admin")
            {
                Ui.Aviso(this, "Elija una clave distinta a la inicial.");
                return;
            }
            if (Ui.Intentar(this, () => UsuarioRepo.CambiarClave(_usuario.Id, _txtNueva.Text, debeCambiar: false)))
            {
                Ui.Info(this, "Clave cambiada correctamente.");
                DialogResult = DialogResult.OK;
                Close();
            }
        }
    }
}
