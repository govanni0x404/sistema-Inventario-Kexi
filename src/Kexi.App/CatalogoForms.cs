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

    internal class CategoriaEditForm : Ventana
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

    internal class ProveedorEditForm : Ventana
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

    // ======================= CLIENTES =======================
    internal class ClientesForm : ListaBaseForm<Cliente>
    {
        public ClientesForm() : base("Clientes", Sesion.Usuario.PuedeVender) { }

        protected override IEnumerable<Columna<Cliente>> Columnas() => new[]
        {
            new Columna<Cliente>("RUT", c => c.Rut, 90),
            new Columna<Cliente>("Nombre", c => c.Nombre, 220),
            new Columna<Cliente>("Giro", c => c.Giro, 150),
            new Columna<Cliente>("Teléfono", c => c.Telefono, 100),
            new Columna<Cliente>("Comuna", c => c.Comuna, 100)
        };

        protected override List<Cliente> Cargar(string filtro, bool inactivos) => ClienteRepo.Listar(filtro, inactivos);
        protected override bool Nuevo() => Editar(new Cliente());

        protected override bool Editar(Cliente c)
        {
            using (var f = new ClienteEditForm(c)) return f.ShowDialog(this) == DialogResult.OK;
        }

        protected override bool EsActivo(Cliente c) => c.Activo;
        protected override void CambiarActivo(Cliente c, bool activo) => ClienteRepo.CambiarActivo(c.Id, activo);
        protected override bool MismoItem(Cliente a, Cliente b) => a.Id == b.Id;
    }

    internal class ClienteEditForm : Ventana
    {
        /// <summary>Cliente ya guardado (después de aceptar).</summary>
        public Cliente Guardado { get; private set; }

        public ClienteEditForm(Cliente c)
        {
            Ui.EstiloDialogo(this, c.Id == 0 ? "Nuevo cliente" : "Editar cliente", 560, 500);
            var t = Ui.Tabla(170);
            var rut = Ui.Campo(t, "RUT:", Ui.Texto(12));
            var nombre = Ui.Campo(t, "Nombre:", Ui.Texto(150));
            var giro = Ui.Campo(t, "Giro:", Ui.Texto(150));
            var telefono = Ui.Campo(t, "Teléfono:", Ui.Texto(30));
            var email = Ui.Campo(t, "Email:", Ui.Texto(120));
            var direccion = Ui.Campo(t, "Dirección:", Ui.Texto(200));
            var comuna = Ui.Campo(t, "Comuna:", Ui.Texto(60));
            var lista = Ui.Campo(t, "Lista precios:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Enabled = Sesion.Usuario.Puede(Permisos.Precio) });
            lista.Items.Add(new Opcion(null, "Normal"));
            Ui.Intentar(this, () => { foreach (var l in PrecioRepo.Listas(incluirInactivas: true)) if (l.Activo || l.Id == c.ListaId) lista.Items.Add(new Opcion(l.Id, l.Nombre)); });
            lista.SelectedIndex = 0;
            foreach (Opcion o in lista.Items) if (o.Id == c.ListaId) { lista.SelectedItem = o; break; }
            bool puedeCredito = Sesion.Usuario.Puede(Permisos.Credito);
            var limite = Ui.Campo(t, "Límite de crédito:", Ui.TextoPesos());
            var dias = Ui.Campo(t, "Días para pagar:", new NumericUpDown { Maximum = 365, TextAlign = HorizontalAlignment.Right, Value = c.CreditoDias });
            limite.Text = c.CreditoLimite?.ToString();
            limite.Enabled = dias.Enabled = puedeCredito;
            Ui.Completo(t, new Label { Text = "Límite vacío = no se le vende a crédito.", ForeColor = Estilo.TextoSuave, AutoSize = true });
            Ui.Completo(t, new Label { Text = "El RUT y el nombre son obligatorios.", ForeColor = Estilo.TextoSuave, AutoSize = true });
            rut.Text = c.Rut; nombre.Text = c.Nombre; giro.Text = c.Giro; telefono.Text = c.Telefono;
            email.Text = c.Email; direccion.Text = c.Direccion; comuna.Text = c.Comuna;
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
                long? cupo = null;
                if (limite.Text.Trim().Length > 0)
                {
                    if (!Ui.LeerPesos(limite.Text, out var l)) { Ui.Aviso(this, "El límite de crédito no es un número."); limite.Focus(); return; }
                    cupo = l;
                }
                var copia = new Cliente
                {
                    Id = c.Id, Rut = rut.Text, Nombre = nombre.Text, Giro = ProveedorEditForm.Nulo(giro.Text), Telefono = ProveedorEditForm.Nulo(telefono.Text),
                    Email = ProveedorEditForm.Nulo(email.Text), Direccion = ProveedorEditForm.Nulo(direccion.Text), Comuna = ProveedorEditForm.Nulo(comuna.Text), ListaId = (lista.SelectedItem as Opcion)?.Id, CreditoLimite = cupo, CreditoDias = (int)dias.Value, Activo = c.Activo
                };
                if (Ui.Intentar(this, () => ClienteRepo.Guardar(copia)))
                {
                    Guardado = copia;
                    DialogResult = DialogResult.OK;
                }
            };
        }
    }

    /// <summary>Elegir el cliente de una venta, o crear uno nuevo en el momento.</summary>
    internal class SelectorClienteForm : Ventana
    {
        private readonly TextBox _txt = new TextBox { MaxLength = 150, Dock = DockStyle.Top };
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly Timer _timer = new Timer { Interval = 250 };
        private List<Cliente> _items = new List<Cliente>();

        /// <summary>null con DialogResult.OK = venta sin cliente.</summary>
        public Cliente Elegido { get; private set; }

        public SelectorClienteForm()
        {
            Ui.EstiloDialogo(this, "Cliente de la venta: busque por RUT o nombre", 680, 460);
            _grilla.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "RUT", FillWeight = 90, SortMode = DataGridViewColumnSortMode.NotSortable });
            _grilla.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Nombre", FillWeight = 280, SortMode = DataGridViewColumnSortMode.NotSortable });
            var arriba = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(10) };
            arriba.Controls.Add(_txt);
            var btnElegir = Ui.Boton("Elegir (Enter)", 130);
            var btnNuevo = Ui.Boton("Nuevo (Ins)");
            var btnSin = Ui.Boton("Sin cliente");
            Controls.Add(_grilla);
            Controls.Add(arriba);
            Controls.Add(Ui.BarraBotones(btnElegir, btnNuevo, btnSin));

            btnElegir.Click += (s, e) => Elegir();
            btnNuevo.Click += (s, e) => Nuevo();
            btnSin.Click += (s, e) => { Elegido = null; DialogResult = DialogResult.OK; };
            _timer.Tick += (s, e) => Buscar();
            _txt.TextChanged += (s, e) => { _timer.Stop(); _timer.Start(); };
            _grilla.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) Elegir(); };
            Load += (s, e) => Buscar();
            Shown += (s, e) => _txt.Focus();
            FormClosed += (s, e) => _timer.Dispose();
        }

        private void Buscar()
        {
            _timer.Stop();
            if (!Ui.Intentar(this, () => _items = ClienteRepo.Listar(_txt.Text, max: 100))) return;
            _grilla.Rows.Clear();
            foreach (var c in _items) _grilla.Rows.Add(c.Rut, c.Nombre);
        }

        private void Elegir()
        {
            if (_timer.Enabled) Buscar();
            var fila = _grilla.CurrentRow;
            if (fila == null || fila.Index >= _items.Count) return;
            Elegido = _items[fila.Index];
            DialogResult = DialogResult.OK;
        }

        private void Nuevo()
        {
            // Si lo buscado es un RUT válido, ya queda escrito en la ficha
            using (var f = new ClienteEditForm(new Cliente { Rut = Rut.EsValido(_txt.Text) ? Rut.Formatear(_txt.Text) : null }))
                if (f.ShowDialog(this) == DialogResult.OK) { Elegido = f.Guardado; DialogResult = DialogResult.OK; }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Enter && !(ActiveControl is Button)) { Elegir(); return true; }
            if (tecla == Keys.Escape) { Close(); return true; }
            if (tecla == Keys.Insert) { Nuevo(); return true; }
            if ((tecla == Keys.Down || tecla == Keys.Up) && _txt.Focused && _grilla.CurrentRow != null)
            {
                int i = _grilla.CurrentRow.Index + (tecla == Keys.Down ? 1 : -1);
                if (i >= 0 && i < _grilla.Rows.Count) _grilla.CurrentCell = _grilla.Rows[i].Cells[0];
                return true;
            }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    // ======================= BODEGAS =======================
    internal class BodegasForm : ListaBaseForm<Bodega>
    {
        public BodegasForm() : base("Bodegas", Sesion.Usuario.EsAdmin) { Size = new System.Drawing.Size(820, 520); }

        protected override IEnumerable<Columna<Bodega>> Columnas() => new[]
        {
            new Columna<Bodega>("Nombre", b => b.Nombre, 200),
            new Columna<Bodega>("Principal", b => b.EsPrincipal ? "Sí" : "", 60),
            new Columna<Bodega>("Equipos que venden de aquí", b => b.EsPrincipal ? "Todos los demás" + (string.IsNullOrEmpty(b.Equipos) ? "" : " y " + b.Equipos) : b.Equipos, 240),
            new Columna<Bodega>("Estado", b => b.Activo ? "Activa" : "Inactiva", 70)
        };

        protected override List<Bodega> Cargar(string filtro, bool inactivos) =>
            BodegaRepo.Listar(inactivos).FindAll(b => filtro.Length == 0 || b.Nombre.IndexOf(filtro, System.StringComparison.OrdinalIgnoreCase) >= 0);
        protected override bool Nuevo() => Editar(new Bodega());
        protected override bool Editar(Bodega b)
        {
            using (var f = new BodegaEditForm(b)) return f.ShowDialog(this) == DialogResult.OK;
        }
        protected override bool EsActivo(Bodega b) => b.Activo;
        protected override void CambiarActivo(Bodega b, bool activo) => BodegaRepo.CambiarActivo(b.Id, activo);
        protected override bool MismoItem(Bodega a, Bodega b) => a.Id == b.Id;
    }

    internal class BodegaEditForm : Ventana
    {
        public BodegaEditForm(Bodega b)
        {
            Ui.EstiloDialogo(this, b.Id == 0 ? "Nueva bodega" : "Editar bodega", 460, 370);
            var t = Ui.Tabla(90);
            var nombre = Ui.Campo(t, "Nombre:", Ui.Texto(60));
            nombre.Text = b.Nombre;
            var principal = Ui.Completo(t, new CheckBox { Text = "Es la bodega principal", AutoSize = true, Checked = b.EsPrincipal, Enabled = !b.EsPrincipal });
            Ui.Completo(t, new Label { Text = "Equipos que venden desde esta bodega. Los que no estén en ninguna usan la principal.", ForeColor = Estilo.TextoSuave, AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
            var lista = Ui.Completo(t, new CheckedListBox { Height = 150, CheckOnClick = true, IntegralHeight = false });
            var equipos = new List<(int id, string nombre, int? bodegaId)>();
            Ui.Intentar(this, () => { equipos = BodegaRepo.Equipos(); foreach (var e in equipos) lista.Items.Add(e.nombre, b.Id != 0 && e.bodegaId == b.Id); });

            var btnGuardar = Ui.Boton("Guardar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar));
            AcceptButton = btnGuardar;
            CancelButton = btnCancelar;
            btnGuardar.Click += (s, e) =>
            {
                var elegidos = new List<int>();
                foreach (int i in lista.CheckedIndices) elegidos.Add(equipos[i].id);
                if (Ui.Intentar(this, () => BodegaRepo.Guardar(new Bodega { Id = b.Id, Nombre = nombre.Text, EsPrincipal = principal.Checked }, elegidos))) DialogResult = DialogResult.OK;
            };
        }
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

    internal class UsuarioEditForm : Ventana
    {
        public UsuarioEditForm(Usuario u)
        {
            bool nuevo = u.Id == 0;
            Ui.EstiloDialogo(this, nuevo ? "Nuevo usuario" : "Editar usuario", 480, 540);
            var t = Ui.Tabla(130);
            var usuario = Ui.Campo(t, "Usuario:", Ui.Texto(40));
            var nombre = Ui.Campo(t, "Nombre:", Ui.Texto(100));
            var rol = Ui.Campo(t, "Rol:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            var clave = Ui.Campo(t, nuevo ? "Clave:" : "Clave nueva:", new TextBox { MaxLength = 100, UseSystemPasswordChar = true });
            if (!nuevo) Ui.Completo(t, new Label { Text = "Deje la clave en blanco para no cambiarla.", ForeColor = Estilo.TextoSuave, AutoSize = true });
            var debeCambiar = Ui.Completo(t, new CheckBox { Text = "Pedir que cambie la clave al entrar", AutoSize = true });

            Ui.Completo(t, new Label { Text = "Qué puede hacer:", Font = Estilo.Negrita, AutoSize = true, Margin = new Padding(3, 10, 3, 2) });
            var casillas = new Dictionary<string, CheckBox>();
            System.Linq.ILookup<string, string> porRol = null;
            Ui.Intentar(this, () =>
            {
                foreach (var p in UsuarioRepo.ListarPermisos(out porRol))
                    casillas[p.Codigo] = Ui.Completo(t, new CheckBox { Text = p.Nombre, AutoSize = true, Margin = new Padding(16, 1, 3, 1) });
            });
            Ui.Completo(t, new Label { AutoSize = true }); // la última fila se estira con el espacio que sobra
            void Marcar(System.Func<string, bool> tiene)
            {
                bool admin = rol.SelectedIndex >= 0 && Roles.Todos[rol.SelectedIndex] == Roles.Admin; // el administrador siempre puede todo
                foreach (var c in casillas) { c.Value.Enabled = !admin; c.Value.Checked = admin || tiene(c.Key); }
            }

            foreach (var r in Roles.Todos) rol.Items.Add(Roles.Nombre(r));
            usuario.Text = u.NombreUsuario;
            nombre.Text = u.Nombre;
            rol.SelectedIndex = System.Array.IndexOf(Roles.Todos, u.Rol);
            debeCambiar.Checked = u.DebeCambiarClave;
            if (porRol != null)
            {
                Marcar(p => nuevo ? System.Linq.Enumerable.Contains(porRol[u.Rol], p) : u.Puede(p));
                // Al cambiar el rol se proponen los permisos normales de ese rol
                rol.SelectedIndexChanged += (s, e) => Marcar(p => System.Linq.Enumerable.Contains(porRol[Roles.Todos[rol.SelectedIndex]], p));
            }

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
                    DebeCambiarClave = debeCambiar.Checked, Activo = u.Activo,
                    Permisos = porRol == null ? null : new HashSet<string>(System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(casillas, c => c.Value.Checked), c => c.Key))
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
