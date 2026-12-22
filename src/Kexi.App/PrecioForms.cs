using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Productos con un precio propio, para una lista o una oferta. El precio acepta pesos (850) o porcentaje (-10%).</summary>
    internal class TablaPrecios : Panel
    {
        private const int ColPrecio = 3;
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly TextBox _txt = new TextBox { MaxLength = 150, Width = 240, Margin = new Padding(3, 6, 3, 3) };
        private readonly ComboBox _cboCategoria = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Margin = new Padding(12, 5, 3, 3) };

        public TablaPrecios(string tituloPrecio, List<PrecioProducto> productos)
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(12, 0, 12, 0);
            var fila = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, WrapContents = false, Padding = new Padding(0, 3, 0, 3) };
            var btnBuscar = Ui.Boton("Buscar (F4)");
            var btnQuitar = Ui.Boton("Quitar producto", 140);
            _cboCategoria.Items.Add(new Opcion(null, "Agregar categoría..."));
            fila.Controls.AddRange(new Control[] { new Label { Text = "Escanear:", AutoSize = true, Margin = new Padding(3, 9, 3, 3) }, _txt, btnBuscar, btnQuitar, _cboCategoria });
            _grilla.ReadOnly = false;
            _grilla.SelectionMode = DataGridViewSelectionMode.CellSelect;
            _grilla.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            _grilla.AlternatingRowsDefaultCellStyle.BackColor = Color.Empty;
            foreach (var (titulo, peso) in new[] { ("Código de barras", 110f), ("Producto", 260f), ("Precio normal", 90f), (tituloPrecio, 100f), ("Cambio", 70f) })
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, ReadOnly = titulo != tituloPrecio, SortMode = DataGridViewColumnSortMode.NotSortable, MaxInputLength = 15 };
                if (peso < 105) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                if (titulo == tituloPrecio) c.DefaultCellStyle.BackColor = Estilo.Editable;
                _grilla.Columns.Add(c);
            }
            Controls.Add(_grilla);
            Controls.Add(fila);
            foreach (var p in productos) Pintar(_grilla.Rows[_grilla.Rows.Add()], p);
            Ui.Intentar(this, () => { foreach (var c in CategoriaRepo.Listar()) _cboCategoria.Items.Add(new Opcion(c.Id, c.Nombre)); });
            _cboCategoria.SelectedIndex = 0;
            _cboCategoria.SelectionChangeCommitted += (s, e) => AgregarCategoria();
            btnBuscar.Click += (s, e) => Buscar();
            btnQuitar.Click += (s, e) => { if (_grilla.CurrentRow != null) _grilla.Rows.Remove(_grilla.CurrentRow); };
            _grilla.CellEndEdit += (s, e) => { if (e.RowIndex >= 0) Leer(_grilla.Rows[e.RowIndex]); };
        }

        /// <summary>Precio con que parte un producto recién agregado; 0 = hay que escribirlo.</summary>
        public Func<long, long> Propuesta { get; set; } = normal => 0;

        public List<PrecioProducto> Productos
        {
            get
            {
                _grilla.EndEdit();
                return _grilla.Rows.Cast<DataGridViewRow>().Select(r => (PrecioProducto)r.Tag).ToList();
            }
        }

        /// <summary>F4 y Enter. Devuelve true si la tecla ya se atendió.</summary>
        public bool Tecla(Keys tecla)
        {
            if (tecla == Keys.F4) { Buscar(); return true; }
            if (tecla != Keys.Enter) return false;
            if (_txt.Focused) { Escanear(); return true; }
            if (!_grilla.ContainsFocus) return false;
            _grilla.EndEdit();
            _txt.Focus();
            return true;
        }

        private static void Pintar(DataGridViewRow fila, PrecioProducto p)
        {
            fila.Tag = p;
            fila.SetValues(p.CodigoBarras, p.Nombre, Clp.Formatear(p.Normal), p.Precio > 0 ? Clp.Formatear(p.Precio) : "",
                p.Precio > 0 && p.Normal > 0 ? ((p.Precio - p.Normal) * 100m / p.Normal).ToString("+0.#;-0.#;0") + " %" : "");
            fila.Cells[ColPrecio].ErrorText = p.Precio > 0 ? "" : "Escriba el precio";
        }

        private static void Leer(DataGridViewRow fila)
        {
            var p = (PrecioProducto)fila.Tag;
            var texto = (fila.Cells[ColPrecio].Value?.ToString() ?? "").Trim();
            if (texto.EndsWith("%"))
            {
                bool baja = texto.StartsWith("-");
                p.Precio = Ui.LeerDecimal(texto.TrimEnd('%').TrimStart('-', '+').Trim(), out var pct) && (!baja || pct < 100) ? Precios.Aplicar(p.Normal, baja ? -pct : pct) : 0;
            }
            else p.Precio = Ui.LeerPesos(texto, out var v) && v <= 999_999_999 ? v : 0;
            Pintar(fila, p);
        }

        private void Escanear()
        {
            var texto = _txt.Text.Trim();
            if (texto.Length == 0) return;
            Producto p = null;
            if (!Ui.Intentar(this, () => p = ProductoRepo.BuscarPorCodigo(texto, out decimal _))) return;
            if (p != null) Agregar(p); else Buscar();
        }

        private void Buscar()
        {
            using (var f = new SelectorProductoForm(_txt.Text))
                if (f.ShowDialog(this) == DialogResult.OK) Agregar(f.Elegido);
                else _txt.Focus();
        }

        private DataGridViewRow Fila(Producto p)
        {
            var fila = _grilla.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => ((PrecioProducto)r.Tag).ProductoId == p.Id);
            if (fila != null) return fila;
            fila = _grilla.Rows[_grilla.Rows.Add()];
            Pintar(fila, new PrecioProducto { ProductoId = p.Id, CodigoBarras = p.CodigoBarras, Nombre = p.Nombre, Normal = p.PrecioVenta, Precio = Propuesta(p.PrecioVenta) });
            return fila;
        }

        private void Agregar(Producto p)
        {
            _txt.Clear();
            _grilla.CurrentCell = Fila(p).Cells[ColPrecio];
            _grilla.Focus();
            _grilla.BeginEdit(true);
        }

        private void AgregarCategoria()
        {
            var id = (_cboCategoria.SelectedItem as Opcion)?.Id;
            _cboCategoria.SelectedIndex = 0;
            if (id == null) return;
            var productos = new List<Producto>();
            if (Ui.Intentar(this, () => productos = ProductoRepo.Buscar("", categoriaId: id, max: 5000))) foreach (var p in productos.Where(x => x.PrecioVenta > 0)) Fila(p);
        }
    }

    // ======================= LISTAS DE PRECIOS =======================
    internal class ListasPreciosForm : ListaBaseForm<ListaPrecios>
    {
        public ListasPreciosForm() : base("Listas de precios", Sesion.Usuario.Puede(Permisos.Precio))
        {
            Size = new Size(900, 520);
            if (!Sesion.Usuario.Puede(Permisos.Precio)) return;
            var copiar = Ui.Boton("Copiar precios...", 150);
            copiar.Click += (s, e) => { using (var f = new CopiarListaForm(Seleccionado)) if (f.ShowDialog(this) == DialogResult.OK) Recargar(); };
            AgregarBoton(copiar);
        }

        protected override IEnumerable<Columna<ListaPrecios>> Columnas() => new[]
        {
            new Columna<ListaPrecios>("Nombre", l => l.Nombre, 200),
            new Columna<ListaPrecios>("Sobre el precio normal", l => l.Porcentaje == 0 ? "igual" : l.Porcentaje.ToString("+0.##;-0.##") + " %", 130),
            new Columna<ListaPrecios>("Con precio propio", l => l.Fijos == 0 ? "" : $"{l.Fijos:N0} producto(s)", 120),
            new Columna<ListaPrecios>("Estado", l => l.Activo ? "Activa" : "Inactiva", 70)
        };

        protected override List<ListaPrecios> Cargar(string filtro, bool inactivos) =>
            PrecioRepo.Listas(inactivos).FindAll(l => filtro.Length == 0 || l.Nombre.IndexOf(filtro, StringComparison.OrdinalIgnoreCase) >= 0);
        protected override bool Nuevo() => Editar(new ListaPrecios());
        protected override bool Editar(ListaPrecios l)
        {
            using (var f = new ListaPreciosEditForm(l)) return f.ShowDialog(this) == DialogResult.OK;
        }
        protected override bool EsActivo(ListaPrecios l) => l.Activo;
        protected override void CambiarActivo(ListaPrecios l, bool activo) => PrecioRepo.ActivarLista(l.Id, activo);
        protected override bool MismoItem(ListaPrecios a, ListaPrecios b) => a.Id == b.Id;
    }

    /// <summary>Pasa todos los precios de una lista a otra.</summary>
    internal class CopiarListaForm : Ventana
    {
        public CopiarListaForm(ListaPrecios destino)
        {
            Ui.EstiloDialogo(this, "Copiar precios de una lista a otra", 520, 250);
            var t = Ui.Tabla(150);
            var de = Ui.Campo(t, "Copiar los precios de:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            var a = Ui.Campo(t, "A la lista:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            Ui.Completo(t, new Label
            {
                Text = "La segunda lista queda con los mismos precios que la primera, y los que tenía antes se reemplazan. Después puede cambiar los que quiera con \"Editar\".",
                ForeColor = Estilo.TextoSuave, AutoSize = true, Margin = new Padding(3, 10, 3, 3)
            });
            de.Items.Add(new Opcion(null, "Normal (el precio de cada producto)"));
            Ui.Intentar(this, () =>
            {
                foreach (var l in PrecioRepo.Listas())
                {
                    de.Items.Add(new Opcion(l.Id, l.Nombre));
                    a.Items.Add(new Opcion(l.Id, l.Nombre));
                    if (l.Id == destino?.Id) a.SelectedIndex = a.Items.Count - 1;
                }
            });
            de.SelectedIndex = 0;
            if (a.SelectedIndex < 0 && a.Items.Count > 0) a.SelectedIndex = 0;

            var btnOk = Ui.Boton("Copiar");
            btnOk.Enabled = a.Items.Count > 0;
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnOk, btnCancelar));
            AcceptButton = btnOk;
            CancelButton = btnCancelar;
            btnOk.Click += (s, e) =>
            {
                var (origen, final) = ((Opcion)de.SelectedItem, (Opcion)a.SelectedItem);
                if (origen.Id == final.Id) { Ui.Aviso(this, "Elija dos listas distintas."); return; }
                if (!Ui.Confirmar(this, $"¿Reemplazar todos los precios de \"{final.Texto}\" por los de \"{(origen.Id == null ? "Normal" : origen.Texto)}\"?")) return;
                if (Ui.Intentar(this, () => PrecioRepo.CopiarLista(origen.Id, final.Id.Value))) DialogResult = DialogResult.OK;
            };
        }
    }

    internal class ListaPreciosEditForm : Ventana
    {
        private readonly TablaPrecios _tabla;

        public ListaPreciosEditForm(ListaPrecios l)
        {
            Ui.EstiloDialogo(this, l.Id == 0 ? "Nueva lista de precios" : "Editar lista de precios", 860, 600);
            var t = Ui.Tabla(190);
            t.Dock = DockStyle.Top;
            t.AutoSize = true;
            t.AutoScroll = false;
            var nombre = Ui.Campo(t, "Nombre:", Ui.Texto(60));
            var porcentaje = Ui.Campo(t, "Sobre el precio normal (%):", new NumericUpDown { DecimalPlaces = 1, Minimum = -99, Maximum = 1000, TextAlign = HorizontalAlignment.Right });
            Ui.Completo(t, new Label
            {
                Text = "Ejemplo: -10 deja todo 10 % más barato. Abajo puede poner un precio propio a los productos que quiera; ese vale en vez del porcentaje.",
                ForeColor = Estilo.TextoSuave, AutoSize = true, Margin = new Padding(3, 6, 3, 3)
            });
            nombre.Text = l.Nombre;
            porcentaje.Value = l.Porcentaje;
            var productos = new List<PrecioProducto>();
            if (l.Id != 0) Ui.Intentar(this, () => productos = PrecioRepo.DetalleLista(l.Id));
            _tabla = new TablaPrecios("Precio propio", productos) { Propuesta = n => Precios.Aplicar(n, porcentaje.Value) };

            var btnGuardar = Ui.Boton("Guardar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(_tabla);
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar));
            CancelButton = btnCancelar;
            btnGuardar.Click += (s, e) =>
            {
                var fijos = _tabla.Productos;
                if (Ui.Intentar(this, () => PrecioRepo.GuardarLista(new ListaPrecios { Id = l.Id, Nombre = nombre.Text, Porcentaje = porcentaje.Value }, fijos))) DialogResult = DialogResult.OK;
            };
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla) => _tabla.Tecla(tecla) || base.ProcessCmdKey(ref msg, tecla);
    }

    // ======================= OFERTAS =======================
    internal class OfertasForm : ListaBaseForm<Oferta>
    {
        public OfertasForm() : base("Ofertas", Sesion.Usuario.Puede(Permisos.Precio)) { Size = new Size(860, 540); }

        protected override IEnumerable<Columna<Oferta>> Columnas() => new[]
        {
            new Columna<Oferta>("Nombre", o => o.Nombre, 220),
            new Columna<Oferta>("Desde", o => o.Desde.ToString("dd-MM-yyyy"), 85),
            new Columna<Oferta>("Hasta", o => o.Hasta.ToString("dd-MM-yyyy"), 85),
            new Columna<Oferta>("Productos", o => o.Productos.ToString("N0"), 75, true),
            new Columna<Oferta>("Estado", o => o.Estado, 90)
        };

        protected override List<Oferta> Cargar(string filtro, bool inactivos) =>
            PrecioRepo.Ofertas(inactivos).FindAll(o => filtro.Length == 0 || o.Nombre.IndexOf(filtro, StringComparison.OrdinalIgnoreCase) >= 0);
        protected override bool Nuevo() => Editar(new Oferta());
        protected override bool Editar(Oferta o)
        {
            using (var f = new OfertaEditForm(o)) return f.ShowDialog(this) == DialogResult.OK;
        }
        protected override bool EsActivo(Oferta o) => o.Activo;
        protected override void CambiarActivo(Oferta o, bool activo) => PrecioRepo.ActivarOferta(o.Id, activo);
        protected override bool MismoItem(Oferta a, Oferta b) => a.Id == b.Id;
        protected override void FormatearCelda(Oferta o, DataGridViewCellFormattingEventArgs e)
        {
            if (e.ColumnIndex == 4 && o.Estado == "Vigente") e.CellStyle.ForeColor = Estilo.Ok;
        }
    }

    internal class OfertaEditForm : Ventana
    {
        private readonly TablaPrecios _tabla;

        public OfertaEditForm(Oferta o)
        {
            Ui.EstiloDialogo(this, o.Id == 0 ? "Nueva oferta" : "Editar oferta", 860, 600);
            var t = Ui.Tabla(130);
            t.Dock = DockStyle.Top;
            t.AutoSize = true;
            t.AutoScroll = false;
            var nombre = Ui.Campo(t, "Nombre:", Ui.Texto(80));
            var fechas = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            var desde = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 120, Value = o.Desde };
            var hasta = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 120, Value = o.Hasta };
            fechas.Controls.AddRange(new Control[] { desde, new Label { Text = "hasta el", AutoSize = true, Margin = new Padding(8, 7, 8, 3) }, hasta, new Label { Text = "(ambos días incluidos)", AutoSize = true, ForeColor = Estilo.TextoSuave, Margin = new Padding(8, 7, 3, 3) } });
            Ui.Campo(t, "Vale desde el:", fechas);
            Ui.Completo(t, new Label
            {
                Text = "Escriba el precio de oferta en pesos (850) o como porcentaje (-20%). El precio normal vuelve solo cuando termina la oferta.",
                ForeColor = Estilo.TextoSuave, AutoSize = true, Margin = new Padding(3, 6, 3, 3)
            });
            nombre.Text = o.Nombre;
            var productos = new List<PrecioProducto>();
            if (o.Id != 0) Ui.Intentar(this, () => productos = PrecioRepo.DetalleOferta(o.Id));
            _tabla = new TablaPrecios("Precio oferta", productos);

            var btnGuardar = Ui.Boton("Guardar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(_tabla);
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar));
            CancelButton = btnCancelar;
            btnGuardar.Click += (s, e) =>
            {
                var lista = _tabla.Productos;
                int caros = lista.Count(p => p.Precio > p.Normal);
                if (caros > 0 && !Ui.Confirmar(this, $"{caros} producto(s) tienen un precio de oferta más caro que el normal: se cobrará el normal.\n\n¿Guardar igual?")) return;
                if (Ui.Intentar(this, () => PrecioRepo.GuardarOferta(new Oferta { Id = o.Id, Nombre = nombre.Text, Desde = desde.Value.Date, Hasta = hasta.Value.Date }, lista))) DialogResult = DialogResult.OK;
            };
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla) => _tabla.Tecla(tecla) || base.ProcessCmdKey(ref msg, tecla);
    }

    // ======================= CAMBIAR PRECIOS POR GRUPO =======================
    internal class CambioPreciosForm : Ventana
    {
        private readonly ComboBox _cboCategoria = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Margin = new Padding(3, 5, 12, 3) };
        private readonly ComboBox _cboProveedor = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Margin = new Padding(3, 5, 12, 3) };
        private readonly NumericUpDown _numPorcentaje = new NumericUpDown { DecimalPlaces = 1, Minimum = -90, Maximum = 500, Width = 80, TextAlign = HorizontalAlignment.Right, Margin = new Padding(3, 5, 3, 3) };
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly Label _lblResumen = new Label { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(12, 6, 12, 0), ForeColor = Estilo.TextoSuave };
        private readonly Timer _espera = new Timer { Interval = 350 };
        private readonly BotonKexi _btnAplicar = Ui.Boton("Aplicar a todos", 150);
        private List<CambioPrecio> _cambios = new List<CambioPrecio>();

        public CambioPreciosForm()
        {
            Text = "Cambiar precios por categoría o proveedor";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(920, 620);
            MinimumSize = new Size(820, 420);
            ShowInTaskbar = false;
            var arriba = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(10, 5, 10, 4), WrapContents = false };
            Label Etiqueta(string texto) => new Label { Text = texto, AutoSize = true, Margin = new Padding(3, 9, 3, 3) };
            arriba.Controls.AddRange(new Control[] { Etiqueta("Categoría:"), _cboCategoria, Etiqueta("Proveedor:"), _cboProveedor, Etiqueta("Subir o bajar:"), _numPorcentaje, Etiqueta("%") });
            foreach (var (titulo, peso) in new[] { ("Producto", 280f), ("Costo neto", 80f), ("Precio actual", 90f), ("Precio nuevo", 90f), ("Diferencia", 80f) })
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable };
                if (peso < 100) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                _grilla.Columns.Add(c);
            }
            _grilla.Columns[3].DefaultCellStyle.Font = Estilo.Negrita;
            _grilla.VirtualMode = true;
            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            Controls.Add(_grilla);
            Controls.Add(arriba);
            Controls.Add(_lblResumen);
            Controls.Add(Ui.BarraBotones(btnCerrar, _btnAplicar));

            _cboCategoria.Items.Add(new Opcion(null, "Todas"));
            _cboProveedor.Items.Add(new Opcion(null, "Todos"));
            Ui.Intentar(this, () =>
            {
                foreach (var c in CategoriaRepo.Listar()) _cboCategoria.Items.Add(new Opcion(c.Id, c.Nombre));
                foreach (var p in ProveedorRepo.Listar()) _cboProveedor.Items.Add(new Opcion(p.Id, p.Nombre));
            });
            _cboCategoria.SelectedIndex = _cboProveedor.SelectedIndex = 0;
            _numPorcentaje.Value = 5;
            _cboCategoria.SelectedIndexChanged += (s, e) => Simular();
            _cboProveedor.SelectedIndexChanged += (s, e) => Simular();
            _numPorcentaje.ValueChanged += (s, e) => { _espera.Stop(); _espera.Start(); };
            _espera.Tick += (s, e) => Simular();
            btnCerrar.Click += (s, e) => Close();
            _btnAplicar.Click += (s, e) => Aplicar();
            _grilla.CellValueNeeded += (s, e) => { if (e.RowIndex < _cambios.Count) e.Value = Valor(_cambios[e.RowIndex], e.ColumnIndex); };
            Load += (s, e) => Simular();
            FormClosed += (s, e) => _espera.Dispose();
        }

        private static string Valor(CambioPrecio c, int col) => col == 0 ? c.Nombre : col == 1 ? (c.Costo > 0 ? Clp.Formatear(c.Costo) : "") : col == 2 ? Clp.Formatear(c.Antes)
            : col == 3 ? Clp.Formatear(c.Despues) : (c.Despues > c.Antes ? "+" : "") + Clp.Formatear(c.Despues - c.Antes);

        private void Simular()
        {
            _espera.Stop();
            var nuevos = new List<CambioPrecio>();
            Ui.Intentar(this, () => nuevos = PrecioRepo.Simular((_cboCategoria.SelectedItem as Opcion)?.Id, (_cboProveedor.SelectedItem as Opcion)?.Id, _numPorcentaje.Value));
            _cambios = nuevos;
            _grilla.RowCount = _cambios.Count;
            _grilla.Invalidate();
            int n = _cambios.Count(c => c.Antes != c.Despues);
            _lblResumen.Text = $"{n:N0} producto(s) cambian de precio. Los precios nuevos se redondean a $10 y los packs con precio propio cambian igual.\nTodavía no se guarda nada: revise y presione Aplicar.";
            _btnAplicar.Enabled = n > 0;
        }

        private void Aplicar()
        {
            _btnAplicar.Focus(); // toma lo escrito aunque no se haya salido de la casilla
            if (_espera.Enabled) Simular();
            int n = _cambios.Count(c => c.Antes != c.Despues);
            if (n == 0 || !Ui.Confirmar(this, $"¿Cambiar el precio de {n:N0} producto(s) en {_numPorcentaje.Value:+0.#;-0.#} %?")) return;
            Cursor = Cursors.WaitCursor;
            bool ok = Ui.Intentar(this, () => PrecioRepo.CambiarPrecios(_cambios, _numPorcentaje.Value));
            Cursor = Cursors.Default;
            if (ok) { Ui.Info(this, $"Listo: {n:N0} precios cambiados. Queda anotado en el historial de cada producto."); Close(); }
            else Simular();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    // ======================= PRECIOS DE UN PRODUCTO =======================
    /// <summary>Cuánto vale hoy un producto en cada lista, y cómo ha cambiado su precio.</summary>
    internal class PreciosProductoForm : Ventana
    {
        public PreciosProductoForm(int productoId)
        {
            Ui.EstiloDialogo(this, "Precios del producto", 640, 520);
            var hoy = Ui.Grilla();
            hoy.Dock = DockStyle.Top;
            hoy.Height = 170;
            foreach (var (titulo, peso) in new[] { ("Lista", 260f), ("Precio hoy", 100f) })
                hoy.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable });
            hoy.Columns[1].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            var historial = Ui.Grilla();
            foreach (var (titulo, peso) in new[] { ("Fecha", 110f), ("Quién", 150f), ("Antes", 90f), ("Después", 90f) })
                historial.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable });
            historial.Columns[2].DefaultCellStyle.Alignment = historial.Columns[3].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            var titulo1 = new Label { Dock = DockStyle.Top, Height = 40, Font = Estilo.Seccion, Padding = new Padding(12, 10, 0, 0), UseMnemonic = false, AutoEllipsis = true };
            var btnCerrar = Ui.Boton("Cerrar");
            btnCerrar.DialogResult = DialogResult.Cancel;
            Controls.Add(historial);
            Controls.Add(new Label { Dock = DockStyle.Top, Height = 40, Text = "Historial del precio normal", Font = Estilo.Seccion, Padding = new Padding(12, 10, 0, 0) });
            Controls.Add(hoy);
            Controls.Add(titulo1);
            Controls.Add(Ui.BarraBotones(btnCerrar));
            CancelButton = btnCerrar;

            Ui.Intentar(this, () =>
            {
                var p = ProductoRepo.Obtener(productoId);
                titulo1.Text = p.Nombre;
                foreach (var lista in new ListaPrecios[] { null }.Concat(PrecioRepo.Listas()))
                {
                    PrecioRepo.Cargar(new[] { p }, lista?.Id);
                    long precio = Precios.Calcular(p, null, lista);
                    hoy.Rows.Add((lista?.Nombre ?? "Normal") + (p.PrecioOferta == precio && precio < p.PrecioVenta ? "  (en oferta)" : ""), Clp.Formatear(precio));
                }
                foreach (var h in PrecioRepo.Historial(productoId)) historial.Rows.Add(h.Fecha.ToString("dd-MM-yyyy HH:mm"), h.Quien, h.Antes, h.Despues);
            });
        }
    }
}
