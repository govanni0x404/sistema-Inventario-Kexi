using System.Collections.Generic;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    // ======================= CATEGORÍAS =======================
    internal class CategoriasForm : ListaBaseForm<Categoria>
    {
        public CategoriasForm() : base("Categorías", Sesion.Usuario.PuedeEditarCatalogo) { Size = new System.Drawing.Size(600, 560); }

        protected override IEnumerable<Columna<Categoria>> Columnas() => new[]
        {
            new Columna<Categoria>("Nombre", c => c.Nombre, 300),
            new Columna<Categoria>("Estado", c => c.Activo ? "Activa" : "Inactiva", 80)
        };

        protected override List<Categoria> Cargar(string filtro, bool inactivos) =>
            CategoriaRepo.Listar(inactivos).FindAll(c => filtro.Length == 0 || c.Nombre.IndexOf(filtro, System.StringComparison.OrdinalIgnoreCase) >= 0);

        protected override bool Nuevo() => Editar(new Categoria());

        protected override bool Editar(Categoria c)
        {
            using (var f = new CategoriaEditForm(c)) return f.ShowDialog(this) == DialogResult.OK;
        }

        protected override bool EsActivo(Categoria c) => c.Activo;
        protected override void CambiarActivo(Categoria c, bool activo) => CategoriaRepo.CambiarActivo(c.Id, activo);
        protected override bool MismoItem(Categoria a, Categoria b) => a.Id == b.Id;
    }

    internal class CategoriaEditForm : Form
    {
        public CategoriaEditForm(Categoria c)
        {
            Ui.EstiloDialogo(this, c.Id == 0 ? "Nueva categoría" : "Editar categoría", 420, 150);
            var t = Ui.Tabla(90);
            var txt = Ui.Campo(t, "Nombre:", Ui.Texto(80));
            txt.Text = c.Nombre;
            var btnGuardar = Ui.Boton("Guardar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar));
            AcceptButton = btnGuardar;
            CancelButton = btnCancelar;
            btnGuardar.Click += (s, e) =>
            {
                var copia = new Categoria { Id = c.Id, Nombre = txt.Text, Activo = c.Activo };
                if (Ui.Intentar(this, () => CategoriaRepo.Guardar(copia)))
                {
                    c.Id = copia.Id; c.Nombre = copia.Nombre;
                    DialogResult = DialogResult.OK;
                }
            };
        }
    }

    // ======================= PROVEEDORES =======================
    internal class ProveedoresForm : ListaBaseForm<Proveedor>
    {
        public ProveedoresForm() : base("Proveedores", Sesion.Usuario.PuedeEditarCatalogo) { }

        protected override IEnumerable<Columna<Proveedor>> Columnas() => new[]
        {
            new Columna<Proveedor>("RUT", p => p.Rut, 90),
            new Columna<Proveedor>("Nombre", p => p.Nombre, 220),
            new Columna<Proveedor>("Contacto", p => p.Contacto, 120),
            new Columna<Proveedor>("Teléfono", p => p.Telefono, 100),
            new Columna<Proveedor>("Email", p => p.Email, 150)
        };

        protected override List<Proveedor> Cargar(string filtro, bool inactivos) => ProveedorRepo.Listar(filtro, inactivos);
        protected override bool Nuevo() => Editar(new Proveedor());

        protected override bool Editar(Proveedor p)
        {
            using (var f = new ProveedorEditForm(p)) return f.ShowDialog(this) == DialogResult.OK;
        }

        protected override bool EsActivo(Proveedor p) => p.Activo;
        protected override void CambiarActivo(Proveedor p, bool activo) => ProveedorRepo.CambiarActivo(p.Id, activo);
        protected override bool MismoItem(Proveedor a, Proveedor b) => a.Id == b.Id;
    }

    internal class ProveedorEditForm : Form
    {
        public ProveedorEditForm(Proveedor p)
        {
            Ui.EstiloDialogo(this, p.Id == 0 ? "Nuevo proveedor" : "Editar proveedor", 520, 330);
            var t = Ui.Tabla(110);
            var rut = Ui.Campo(t, "RUT:", Ui.Texto(12));
            var nombre = Ui.Campo(t, "Nombre:", Ui.Texto(150));
            var contacto = Ui.Campo(t, "Contacto:", Ui.Texto(100));
            var telefono = Ui.Campo(t, "Teléfono:", Ui.Texto(30));
            var email = Ui.Campo(t, "Email:", Ui.Texto(120));
            var direccion = Ui.Campo(t, "Dirección:", Ui.Texto(200));
            rut.Text = p.Rut; nombre.Text = p.Nombre; contacto.Text = p.Contacto;
            telefono.Text = p.Telefono; email.Text = p.Email; direccion.Text = p.Direccion;
            rut.Leave += (s, e) => { if (Rut.EsValido(rut.Text)) rut.Text = Rut.Formatear(rut.Text); };

            var btnGuardar = Ui.Boton("Guardar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar));
            AcceptButton = btnGuardar;
            CancelButton = btnCancelar;
            Shown += (s, e) => nombre.Focus();
            btnGuardar.Click += (s, e) =>
            {
                var copia = new Proveedor
                {
                    Id = p.Id, Rut = rut.Text, Nombre = nombre.Text, Contacto = Nulo(contacto.Text), Telefono = Nulo(telefono.Text),
                    Email = Nulo(email.Text), Direccion = Nulo(direccion.Text), Activo = p.Activo
                };
                if (Ui.Intentar(this, () => ProveedorRepo.Guardar(copia)))
                {
                    p.Id = copia.Id;
                    DialogResult = DialogResult.OK;
                }
            };
        }

        internal static string Nulo(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    // ======================= USUARIOS =======================
    internal class UsuariosForm : ListaBaseForm<Usuario>
    {
        public UsuariosForm() : base("Usuarios", Sesion.Usuario.EsAdmin) { Size = new System.Drawing.Size(800, 560); }

        protected override IEnumerable<Columna<Usuario>> Columnas() => new[]
        {
            new Columna<Usuario>("Usuario", u => u.NombreUsuario, 120),
            new Columna<Usuario>("Nombre", u => u.Nombre, 220),
            new Columna<Usuario>("Rol", u => Roles.Nombre(u.Rol), 110),
            new Columna<Usuario>("Estado", u => u.Activo ? "Activo" : "Inactivo", 80)
        };

        protected override List<Usuario> Cargar(string filtro, bool inactivos) =>
            UsuarioRepo.Listar().FindAll(u => (inactivos || u.Activo) &&
                (filtro.Length == 0 || u.Nombre.IndexOf(filtro, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                 u.NombreUsuario.IndexOf(filtro, System.StringComparison.OrdinalIgnoreCase) >= 0));

        protected override bool Nuevo() => Editar(new Usuario { Rol = Roles.Cajero, DebeCambiarClave = true });

        protected override bool Editar(Usuario u)
        {
            using (var f = new UsuarioEditForm(u)) return f.ShowDialog(this) == DialogResult.OK;
        }

        protected override bool EsActivo(Usuario u) => u.Activo;
        protected override void CambiarActivo(Usuario u, bool activo) => UsuarioRepo.CambiarActivo(u.Id, activo);
        protected override bool MismoItem(Usuario a, Usuario b) => a.Id == b.Id;
        protected override string Descripcion(Usuario u) => u.Nombre;
    }

    internal class UsuarioEditForm : Form
    {
        public UsuarioEditForm(Usuario u)
        {
            bool nuevo = u.Id == 0;
            Ui.EstiloDialogo(this, nuevo ? "Nuevo usuario" : "Editar usuario", 480, 320);
            var t = Ui.Tabla(130);
            var usuario = Ui.Campo(t, "Usuario:", Ui.Texto(40));
            var nombre = Ui.Campo(t, "Nombre:", Ui.Texto(100));
            var rol = Ui.Campo(t, "Rol:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            var clave = Ui.Campo(t, nuevo ? "Clave:" : "Clave nueva:", new TextBox { MaxLength = 100, UseSystemPasswordChar = true });
            if (!nuevo) Ui.Completo(t, new Label { Text = "Deje la clave en blanco para no cambiarla.", ForeColor = Estilo.TextoSuave, AutoSize = true });
            var debeCambiar = Ui.Completo(t, new CheckBox { Text = "Pedir que cambie la clave al entrar", AutoSize = true });

            foreach (var r in Roles.Todos) rol.Items.Add(Roles.Nombre(r));
            usuario.Text = u.NombreUsuario;
            nombre.Text = u.Nombre;
            rol.SelectedIndex = System.Array.IndexOf(Roles.Todos, u.Rol);
            debeCambiar.Checked = u.DebeCambiarClave;

            var btnGuardar = Ui.Boton("Guardar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar));
            AcceptButton = btnGuardar;
            CancelButton = btnCancelar;
            btnGuardar.Click += (s, e) =>
            {
                var copia = new Usuario
                {
                    Id = u.Id, NombreUsuario = usuario.Text, Nombre = nombre.Text,
                    Rol = rol.SelectedIndex >= 0 ? Roles.Todos[rol.SelectedIndex] : null,
                    DebeCambiarClave = debeCambiar.Checked, Activo = u.Activo
                };
                if (!nuevo && copia.Id == Sesion.Usuario.Id && copia.Rol != Roles.Admin &&
                    !Ui.Confirmar(this, "Está quitando el rol de Administrador a su propio usuario. ¿Continuar?"))
                    return;
                if (Ui.Intentar(this, () => UsuarioRepo.Guardar(copia, clave.Text)))
                {
                    u.Id = copia.Id;
                    DialogResult = DialogResult.OK;
                }
            };
        }
    }
}
