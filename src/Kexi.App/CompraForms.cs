using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Base de las ventanas de compras: una lista con botones abajo.</summary>
    internal abstract class ListaComprasForm : Ventana
    {
        protected readonly DataGridView Grilla = Ui.Grilla();
        protected readonly FlowLayoutPanel Arriba = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, MinimumSize = new Size(0, 46), Padding = new Padding(10, 4, 10, 4) };
        protected readonly Label Resumen = new Label { AutoSize = true, Font = Estilo.Negrita, Margin = new Padding(8, 9, 3, 3), UseMnemonic = false };

        protected void Armar(string titulo, (string titulo, float peso, bool derecha)[] columnas, params Button[] botones)
        {
            Text = titulo;
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1000, 600);
            MinimumSize = new Size(820, 400);
            ShowInTaskbar = false;
            foreach (var (t, peso, derecha) in columnas)
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = t, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable };
                if (derecha) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                Grilla.Columns.Add(c);
            }
            Grilla.ColumnHeadersHeight = Estilo.Px(44); // caben títulos de dos líneas
            Arriba.Controls.Add(Resumen);
            Controls.Add(Grilla);
            Controls.Add(Arriba);
            Controls.Add(Ui.BarraBotones(botones));
            Grilla.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) Abrir(); };
            Load += (s, e) => Cargar();
            Shown += (s, e) => Grilla.Focus();
        }

        protected abstract void Cargar();
        protected abstract void Abrir();

        protected void MostrarPedido(int id)
        {
            Hoja hoja = null;
            Pedido p = null;
            if (!Ui.Intentar(this, () =>
            {
                p = PedidoRepo.Obtener(id);
                hoja = Hoja.DePedido(p, ProveedorRepo.Listar(incluirInactivos: true).First(x => x.Id == p.ProveedorId), ConfigNegocio.Datos());
            })) return;
            using (var f = new HojaForm($"Pedido N° {p.Numero} a {p.ProveedorNombre}", $"Pedido-{p.Numero:000000}.pdf", hoja)) f.ShowDialog(this);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Escape) { Close(); return true; }
            if (tecla == Keys.Enter && Grilla.Focused) { Abrir(); return true; }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    /// <summary>Productos en su stock mínimo, ordenados por proveedor.</summary>
    internal class FaltantesForm : ListaComprasForm
    {
        private List<Faltante> _items = new List<Faltante>();

        public FaltantesForm()
        {
            var btnPedir = Ui.Boton("Hacer pedido (F5)", 160);
            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            Armar("Lo que falta comprar", new[] { ("Proveedor", 150f, false), ("Producto", 230f, false), ("Stock", 70f, true), ("Mínimo", 70f, true), ("Ya pedido", 75f, true), ("Conviene pedir", 95f, true), ("Costo neto", 85f, true) }, btnCerrar, btnPedir);
            btnPedir.Aspecto = Aspecto.Principal;
            btnPedir.Click += (s, e) => Abrir();
            btnCerrar.Click += (s, e) => Close();
        }

        protected override void Cargar()
        {
            if (!Ui.Intentar(this, () => _items = PedidoRepo.Faltantes())) return;
            Grilla.Rows.Clear();
            foreach (var f in _items)
                Grilla.Rows.Add(f.ProveedorNombre ?? "(Sin proveedor)", f.Nombre, Ui.FormatoCantidad(f.Stock, f.EsPeso), Ui.FormatoCantidad(f.StockMinimo, f.EsPeso), f.YaPedido > 0 ? Ui.FormatoCantidad(f.YaPedido, f.EsPeso) : "",
                    f.Sugerido > 0 ? Ui.FormatoCantidad(f.Sugerido, f.EsPeso) : "", f.Costo > 0 ? Clp.Formatear(f.Costo) : "");
            Resumen.Text = _items.Count == 0 ? "No falta nada. Aquí salen los productos que llegan a su stock mínimo (se pone en su ficha)."
                : $"{_items.Count} producto(s) en su stock mínimo. Elija uno y haga el pedido a su proveedor.";
        }

        protected override void Abrir()
        {
            if (Grilla.CurrentRow == null || Grilla.CurrentRow.Index >= _items.Count) return;
            var elegido = _items[Grilla.CurrentRow.Index];
            var p = new Pedido { ProveedorId = elegido.ProveedorId ?? 0 };
            // Sin proveedor se pide solo el elegido: los demás pueden ser de otro
            foreach (var f in _items.Where(f => elegido.ProveedorId == null ? f == elegido : f.ProveedorId == elegido.ProveedorId).Where(f => f.Sugerido > 0)) p.Lineas.Add(Linea(f));
            if (p.Lineas.Count == 0) { Ui.Info(this, "Ya se pidió todo lo que le falta de ese proveedor. Lo puede ver en Pedidos a proveedores."); return; }
            using (var f = new PedidoEditForm(p))
                if (f.PantallaCompleta().ShowDialog(this) == DialogResult.OK) MostrarPedido(p.Id);
            Cargar();
        }

        internal static LineaPedido Linea(Faltante f) => new LineaPedido { ProductoId = f.ProductoId, CodigoBarras = f.CodigoBarras, Nombre = f.Nombre, EsPeso = f.EsPeso, Cantidad = f.Sugerido, CostoUnitario = f.Costo > 0 ? f.Costo : (long?)null };

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.F5) { Abrir(); return true; }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    internal class PedidosForm : ListaComprasForm
    {
        private readonly CheckBox _chkTodos = new CheckBox { Text = "Ver también los que ya terminaron", AutoSize = true, Margin = new Padding(3, 8, 12, 3) };
        private readonly BotonKexi _btnRecibir = Ui.Boton("Recibir (F6)", 130), _btnCambiar = Ui.Boton("Cambiar", 100), _btnTerminar = Ui.Boton("No esperar más", 140);
        private List<Pedido> _items = new List<Pedido>();

        public PedidosForm()
        {
            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            var btnVer = Ui.Boton("Ver (Enter)");
            var btnNuevo = Ui.Boton("Nuevo (F5)");
            Arriba.Controls.Add(_chkTodos);
            Armar("Pedidos a proveedores", new[] { ("N°", 50f, false), ("Fecha", 85f, false), ("Proveedor", 190f, false), ("Productos", 70f, true), ("Total neto", 90f, true), ("Estado", 140f, false), ("Lo hizo", 110f, false) },
                btnCerrar, _btnTerminar, _btnCambiar, btnVer, btnNuevo, _btnRecibir);
            btnNuevo.Aspecto = Aspecto.Normal; // el paso que sigue es recibir
            _btnRecibir.Aspecto = Aspecto.Principal;
            _chkTodos.CheckedChanged += (s, e) => Cargar();
            Grilla.SelectionChanged += (s, e) => Botones();
            btnCerrar.Click += (s, e) => Close();
            btnVer.Click += (s, e) => Abrir();
            btnNuevo.Click += (s, e) => Editar(new Pedido());
            _btnCambiar.Click += (s, e) => Cambiar();
            _btnRecibir.Click += (s, e) => Recibir();
            _btnTerminar.Click += (s, e) => Terminar();
        }

        private Pedido Actual => Grilla.CurrentRow != null && Grilla.CurrentRow.Index < _items.Count ? _items[Grilla.CurrentRow.Index] : null;

        private void Botones()
        {
            _btnRecibir.Enabled = _btnTerminar.Enabled = Actual?.Pendiente == true;
            _btnCambiar.Enabled = Actual?.Pendiente == true && !Actual.AlgoRecibido;
        }

        protected override void Cargar()
        {
            int? antes = Actual?.Id;
            if (!Ui.Intentar(this, () => _items = PedidoRepo.Listar(!_chkTodos.Checked))) return;
            Grilla.Rows.Clear();
            foreach (var p in _items) Grilla.Rows.Add(p.Numero, p.Fecha.ToString("dd-MM-yyyy"), p.ProveedorNombre, p.Productos, Clp.Formatear((long)Math.Round(p.TotalNeto, MidpointRounding.AwayFromZero)), p.Estado, p.UsuarioNombre);
            int i = _items.FindIndex(p => p.Id == antes);
            if (i >= 0) Grilla.CurrentCell = Grilla.Rows[i].Cells[0];
            Resumen.Text = _items.Count == 0 ? "No hay pedidos esperando." : "";
            Botones();
        }

        protected override void Abrir() { if (Actual != null) MostrarPedido(Actual.Id); }

        private void Editar(Pedido p)
        {
            using (var f = new PedidoEditForm(p))
                if (f.PantallaCompleta().ShowDialog(this) == DialogResult.OK) MostrarPedido(p.Id);
            Cargar();
        }

        private void Cambiar()
        {
            Pedido p = null;
            if (_btnCambiar.Enabled && Ui.Intentar(this, () => p = PedidoRepo.Obtener(Actual.Id))) Editar(p);
        }

        private void Recibir()
        {
            Pedido p = null;
            if (!_btnRecibir.Enabled || !Ui.Intentar(this, () => p = PedidoRepo.Obtener(Actual.Id))) return;
            using (var f = new InventarioForm(ModoInventario.Entrada, p)) f.ShowDialog(this);
            Cargar();
        }

        private void Terminar()
        {
            var p = Actual;
            if (p == null || !Ui.Confirmar(this, p.AlgoRecibido ? $"¿Dejar de esperar lo que falta del pedido N° {p.Numero}?" : $"¿Anular el pedido N° {p.Numero} a {p.ProveedorNombre}?")) return;
            if (Ui.Intentar(this, () => PedidoRepo.Cerrar(p.Id, Sesion.Usuario.Id))) Cargar();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.F5) { Editar(new Pedido()); return true; }
            if (tecla == Keys.F6) { Recibir(); return true; }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    internal class PedidoEditForm : Ventana
    {
        private const int ColCantidad = 2, ColCosto = 3, ColTotal = 4;
        private readonly Pedido _p;
        private readonly ComboBox _proveedor = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox _nota = Ui.Texto(300);
        private readonly TextBox _txtEscanear = new TextBox { MaxLength = 150, Width = 260, Margin = new Padding(3, 6, 3, 3) };
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly Label _total = new Label { Dock = DockStyle.Bottom, Height = 36, Font = Estilo.Negrita, TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(0, 0, 16, 0) };
        private bool _guardado;

        public PedidoEditForm(Pedido p)
        {
            _p = p;
            Text = p.Id == 0 ? "Nuevo pedido" : $"Cambiar el pedido N° {p.Numero}";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(860, 600);
            MinimumSize = new Size(760, 440);
            ShowInTaskbar = false;
            var t = Ui.Tabla(120);
            t.Dock = DockStyle.Top;
            t.AutoSize = true;
            t.AutoScroll = false;
            Ui.Campo(t, "Proveedor:", _proveedor);
            Ui.Campo(t, "Nota:", _nota);
            _nota.Text = p.Nota;
            Ui.Intentar(this, () =>
            {
                foreach (var x in ProveedorRepo.Listar(incluirInactivos: true).Where(x => x.Activo || x.Id == p.ProveedorId))
                {
                    int i = _proveedor.Items.Add(new Opcion(x.Id, x.Nombre));
                    if (x.Id == p.ProveedorId) _proveedor.SelectedIndex = i;
                }
            });
            var fila = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(16, 4, 16, 4), WrapContents = false };
            var btnBuscar = Ui.Boton("Buscar (F4)");
            var btnFalta = Ui.Boton("Agregar lo que falta (F6)", 200);
            var btnQuitar = Ui.Boton("Quitar");
            fila.Controls.AddRange(new Control[] { new Label { Text = "Escanear:", AutoSize = true, Margin = new Padding(3, 9, 3, 3) }, _txtEscanear, btnBuscar, btnFalta, btnQuitar });

            _grilla.ReadOnly = false;
            _grilla.SelectionMode = DataGridViewSelectionMode.CellSelect;
            _grilla.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            _grilla.AlternatingRowsDefaultCellStyle.BackColor = Color.Empty;
            foreach (var (titulo, peso, editable) in new[] { ("Código de barras", 110f, false), ("Producto", 260f, false), ("Cantidad", 80f, true), ("Costo neto", 90f, true), ("Total", 90f, false) })
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, ReadOnly = !editable, SortMode = DataGridViewColumnSortMode.NotSortable, MaxInputLength = 20 };
                if (peso < 100) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                if (editable) c.DefaultCellStyle.BackColor = Estilo.Editable;
                _grilla.Columns.Add(c);
            }
            var btnGuardar = Ui.Boton("Guardar (Ctrl+S)", 150);
            var btnCerrar = Ui.Boton("Cancelar (Esc)", 140);
            var centro = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 16, 0) };
            centro.Controls.Add(_grilla);
            Controls.Add(centro);
            Controls.Add(fila);
            Controls.Add(t);
            Controls.Add(_total);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCerrar));
            btnBuscar.Click += (s, e) => Buscar(_txtEscanear.Text);
            btnFalta.Click += (s, e) => AgregarFaltantes();
            btnQuitar.Click += (s, e) => { if (_grilla.CurrentRow != null) _grilla.Rows.Remove(_grilla.CurrentRow); Sumar(); };
            btnGuardar.Click += (s, e) => Guardar();
            btnCerrar.Click += (s, e) => Close();
            _grilla.CellEndEdit += (s, e) => { Leer(_grilla.Rows[e.RowIndex]); Sumar(); };
            FormClosing += (s, e) => { if (!_guardado && _grilla.Rows.Count > 0 && !Ui.Confirmar(this, "¿Salir sin guardar el pedido?")) e.Cancel = true; };
            foreach (var l in p.Lineas) Poner(l);
            Sumar();
            Shown += (s, e) => { if (_proveedor.SelectedIndex < 0) _proveedor.Focus(); else _txtEscanear.Focus(); };
        }

        private DataGridViewRow Poner(LineaPedido l)
        {
            var f = _grilla.Rows[_grilla.Rows.Add(l.CodigoBarras, l.Nombre, l.Cantidad > 0 ? l.Cantidad.ToString("0.###") : "", l.CostoUnitario?.ToString())];
            f.Tag = l;
            return f;
        }

        /// <summary>Pasa lo escrito a la línea; devuelve el error, o null.</summary>
        private static string Leer(DataGridViewRow f)
        {
            var l = (LineaPedido)f.Tag;
            string error = null, costo = f.Cells[ColCosto].Value?.ToString();
            int col = ColCantidad;
            if (!Ui.LeerDecimal(f.Cells[ColCantidad].Value?.ToString(), out var c) || c <= 0) error = "Escriba la cantidad";
            else if (c > InventarioRepo.CantidadMaxima) error = "La cantidad es demasiado grande";
            else if (!l.EsPeso && c != Math.Floor(c)) error = "Se compra por unidad: use un número entero";
            long pesos = 0;
            if (error == null && !string.IsNullOrWhiteSpace(costo) && (!Ui.LeerPesos(costo, out pesos) || pesos > 999_999_999)) { error = "El costo debe ser un monto en pesos, sin decimales"; col = ColCosto; }
            f.Cells[ColCantidad].ErrorText = f.Cells[ColCosto].ErrorText = "";
            if (error != null) { f.Cells[col].ErrorText = error; f.Cells[ColTotal].Value = ""; return error; }
            l.Cantidad = c;
            l.CostoUnitario = pesos > 0 ? pesos : (long?)null;
            f.Cells[ColTotal].Value = pesos > 0 ? Clp.Formatear(l.Total) : "";
            return null;
        }

        private void Sumar() => _total.Text = $"{_grilla.Rows.Count} producto(s)  ·  Total neto (sin IVA): " + Clp.Formatear(_grilla.Rows.Cast<DataGridViewRow>().Sum(f => Leer(f) == null ? ((LineaPedido)f.Tag).Total : 0));

        private void Buscar(string texto)
        {
            using (var f = new SelectorProductoForm(texto))
                if (f.ShowDialog(this) == DialogResult.OK) Agregar(f.Elegido, 0);
                else { _txtEscanear.Focus(); _txtEscanear.SelectAll(); }
        }

        private void Agregar(Producto p, decimal cantidad)
        {
            _txtEscanear.Clear();
            var fila = _grilla.Rows.Cast<DataGridViewRow>().FirstOrDefault(f => ((LineaPedido)f.Tag).ProductoId == p.Id)
                ?? Poner(new LineaPedido { ProductoId = p.Id, CodigoBarras = p.CodigoBarras, Nombre = p.Nombre, EsPeso = p.EsPeso, CostoUnitario = p.Costo > 0 ? p.Costo : (long?)null });
            if (cantidad > 0 && !p.EsPeso)
            {
                Ui.LeerDecimal(fila.Cells[ColCantidad].Value?.ToString(), out var hay);
                fila.Cells[ColCantidad].Value = (hay + cantidad).ToString("0.###");
                _grilla.CurrentCell = fila.Cells[ColCantidad];
                _txtEscanear.Focus();
            }
            else
            {
                _grilla.CurrentCell = fila.Cells[ColCantidad];
                _grilla.Focus();
                _grilla.BeginEdit(true);
            }
            Sumar();
        }

        private void AgregarFaltantes()
        {
            if (!(_proveedor.SelectedItem is Opcion pr)) { Ui.Aviso(this, "Elija primero el proveedor."); _proveedor.Focus(); return; }
            List<Faltante> faltan = null;
            if (!Ui.Intentar(this, () => faltan = PedidoRepo.Faltantes(pr.Id))) return;
            var ya = new HashSet<int>(_grilla.Rows.Cast<DataGridViewRow>().Select(f => ((LineaPedido)f.Tag).ProductoId));
            var nuevos = faltan.Where(f => f.Sugerido > 0 && !ya.Contains(f.ProductoId)).ToList();
            foreach (var f in nuevos) Poner(FaltantesForm.Linea(f));
            Sumar();
            if (nuevos.Count == 0) Ui.Info(this, "No falta nada más de ese proveedor.");
        }

        private void Guardar()
        {
            _grilla.EndEdit();
            if (!(_proveedor.SelectedItem is Opcion pr)) { Ui.Aviso(this, "Elija el proveedor."); _proveedor.Focus(); return; }
            foreach (DataGridViewRow f in _grilla.Rows)
            {
                var error = Leer(f);
                if (error == null) continue;
                Ui.Aviso(this, $"{((LineaPedido)f.Tag).Nombre}:\n{error}.");
                _grilla.CurrentCell = f.Cells[f.Cells[ColCosto].ErrorText.Length > 0 ? ColCosto : ColCantidad];
                _grilla.Focus();
                return;
            }
            _p.ProveedorId = pr.Id.Value;
            _p.Nota = _nota.Text;
            _p.Lineas = _grilla.Rows.Cast<DataGridViewRow>().Select(f => (LineaPedido)f.Tag).ToList();
            if (!Ui.Intentar(this, () => PedidoRepo.Guardar(_p, Sesion.Usuario.Id))) return;
            _guardado = true;
            DialogResult = DialogResult.OK;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            switch (tecla)
            {
                case Keys.Control | Keys.S: Guardar(); return true;
                case Keys.F4: Buscar(_txtEscanear.Text); return true;
                case Keys.F6: AgregarFaltantes(); return true;
                case Keys.Enter when _txtEscanear.Focused:
                    var texto = _txtEscanear.Text.Trim();
                    Producto p = null;
                    decimal factor = 1;
                    if (texto.Length == 0 || !Ui.Intentar(this, () => p = ProductoRepo.BuscarPorCodigo(texto, out factor))) return true;
                    if (p != null) Agregar(p, factor); else Buscar(texto);
                    return true;
                case Keys.Enter when _grilla.ContainsFocus: _grilla.EndEdit(); _txtEscanear.Focus(); return true;
                case Keys.Escape when !_grilla.IsCurrentCellInEditMode: Close(); return true;
            }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    /// <summary>Lo que vence pronto, solo de los productos que llevan vencimiento.</summary>
    internal class VencimientosForm : ListaComprasForm
    {
        private readonly ComboBox _cboDias = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Margin = new Padding(3, 5, 12, 3) };
        private List<PorVencer> _items = new List<PorVencer>();

        public VencimientosForm()
        {
            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            foreach (var d in new[] { 7, 15, 30, 60, 90 }) _cboDias.Items.Add(new Opcion(d, $"Próximos {d} días"));
            _cboDias.SelectedIndex = 2;
            Arriba.Controls.Add(_cboDias);
            Armar("Productos por vencer", new[] { ("Vence", 85f, false), ("Faltan", 110f, false), ("Código de barras", 110f, false), ("Producto", 240f, false), ("Quedan (aprox.)", 95f, true), ("Costo", 85f, true) }, btnCerrar);
            _cboDias.SelectedIndexChanged += (s, e) => Cargar();
            btnCerrar.Click += (s, e) => Close();
        }

        protected override void Cargar()
        {
            if (!Ui.Intentar(this, () => _items = PedidoRepo.PorVencer(((Opcion)_cboDias.SelectedItem).Id.Value))) return;
            Grilla.Rows.Clear();
            foreach (var v in _items)
            {
                var f = Grilla.Rows[Grilla.Rows.Add(v.Vence.ToString("dd-MM-yyyy"), v.Dias < 0 ? "Ya venció" : v.Dias == 0 ? "Vence hoy" : v.Dias == 1 ? "Mañana" : v.Dias + " días", v.CodigoBarras, v.Nombre,
                    Ui.FormatoCantidad(v.Quedan, v.EsPeso), Clp.Formatear((long)Math.Round(v.Quedan * v.Costo, MidpointRounding.AwayFromZero)))];
                if (v.Dias <= 0) f.DefaultCellStyle.ForeColor = Estilo.Error;
            }
            Resumen.Text = _items.Count == 0 ? "Nada por vencer. Se avisa solo de los productos con \"Tiene vencimiento\" en su ficha." : "Lo vencido se saca en Bodega → Salida o merma, motivo Vencido.";
        }

        protected override void Abrir() { }
    }
}
