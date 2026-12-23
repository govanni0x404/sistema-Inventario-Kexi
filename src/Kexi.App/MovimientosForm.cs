using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Movimientos de stock: a la izquierda se elige el producto, a la derecha se ve todo lo que le entró y le salió.</summary>
    internal class MovimientosForm : Ventana
    {
        private const int Maximo = 500, MaxProductos = 300;
        private static readonly string[] Tipos = { "Todos", "Solo entradas", "Solo salidas" };

        private readonly TextBox _txtBuscar = new TextBox { MaxLength = 150, Dock = DockStyle.Top };
        private readonly DataGridView _productos = Ui.Grilla(), _grilla = Ui.Grilla();
        private readonly ComboBox _cboTipo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Margin = new Padding(3, 5, 3, 3) };
        private readonly ComboBox _cboBodega = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Margin = new Padding(3, 5, 3, 3) };
        private readonly Label _lblProducto = new Label { Dock = DockStyle.Top, Height = 34, Font = Estilo.Seccion, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
        private readonly Label _lblResumen = new Label { Dock = DockStyle.Bottom, Height = 34, ForeColor = Estilo.TextoSuave, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private readonly Timer _timerBuscar = new Timer { Interval = 250 }, _timerElegir = new Timer { Interval = 120 };
        private List<Producto> _items = new List<Producto>();
        private bool _llenando;

        public MovimientosForm()
        {
            Text = "Movimientos de productos";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1240, 680);
            MinimumSize = new Size(960, 460);
            ShowInTaskbar = false;
            BackColor = Estilo.Fondo;

            // ---- Izquierda: elegir el producto ----
            foreach (var (titulo, peso) in new[] { ("Producto", 200f), ("Stock", 80f) })
                _productos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable });
            _productos.Columns[1].HeaderCell.Style.Alignment = _productos.Columns[1].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            Minimo(_productos.Columns[1], "0.000,000 kg");
            var izquierda = new Panel { Dock = DockStyle.Left, Width = 370, Padding = new Padding(12, 6, 0, 10) };
            var lista = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 10, 0, 0) };
            lista.Controls.Add(_productos);
            izquierda.Controls.Add(lista);
            izquierda.Controls.Add(_txtBuscar);
            izquierda.Controls.Add(new Label { Text = "Buscar por nombre o código:", Dock = DockStyle.Top, Height = 26, TextAlign = ContentAlignment.MiddleLeft });

            // ---- Derecha: sus movimientos ----
            _cboTipo.Items.AddRange(Tipos);
            _cboTipo.SelectedIndex = 0;
            _cboBodega.Items.Add(new Opcion(null, "Todas las bodegas"));
            Ui.Intentar(this, () => { foreach (var b in BodegaRepo.Listar()) _cboBodega.Items.Add(new Opcion(b.Id, b.Nombre)); });
            _cboBodega.SelectedIndex = 0;
            bool varias = _cboBodega.Items.Count > 2;
            var filtros = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, WrapContents = false };
            filtros.Controls.Add(new Label { Text = "Mostrar:", AutoSize = true, Margin = new Padding(0, 9, 3, 3) });
            filtros.Controls.Add(_cboTipo);
            if (varias)
            {
                filtros.Controls.Add(new Label { Text = "Bodega:", AutoSize = true, Margin = new Padding(16, 9, 3, 3) });
                filtros.Controls.Add(_cboBodega);
            }
            foreach (var (titulo, peso, derecha) in new[]
            {
                ("Fecha", 120f, false), ("Movimiento", 130f, false), ("Documento", 80f, false), ("Entra", 65f, true), ("Sale", 65f, true),
                ("Saldo", 70f, true), ("Costo neto", 75f, true), ("Usuario", 95f, false), ("Detalle", 130f, false), ("Bodega", 110f, false)
            })
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable };
                if (derecha) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                _grilla.Columns.Add(c);
            }
            // Con letra grande nada se corta: si no cabe todo, aparece la barra de desplazamiento
            var muestras = new[] { "00-00-0000 00:00", "Nota de crédito", "", "00.000", "00.000", "00.000", "$000.000", "Usuario largo", "Detalle largo", "Bodega larga" };
            for (int i = 0; i < muestras.Length; i++) Minimo(_grilla.Columns[i], muestras[i], i == 6 ? "Costo" : null); // "Costo neto" va en dos líneas
            _grilla.Columns[0].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            _grilla.Columns[0].Width = _grilla.Columns[0].MinimumWidth;
            _grilla.ColumnHeadersHeight = Estilo.Px(44); // caben títulos de dos líneas
            _grilla.Columns[3].DefaultCellStyle.ForeColor = Estilo.Ok;
            _grilla.Columns[4].DefaultCellStyle.ForeColor = Estilo.Error;
            _grilla.Columns[5].DefaultCellStyle.Font = Estilo.Negrita;
            _grilla.Columns[9].Visible = varias;
            var derechaPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 6, 12, 0) };
            var tabla = new Panel { Dock = DockStyle.Fill };
            tabla.Controls.Add(_grilla);
            derechaPanel.Controls.Add(tabla);
            derechaPanel.Controls.Add(_lblResumen);
            derechaPanel.Controls.Add(filtros);
            derechaPanel.Controls.Add(_lblProducto);

            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            btnCerrar.Click += (s, e) => Close();
            Controls.Add(derechaPanel);
            Controls.Add(izquierda);
            Controls.Add(Ui.BarraBotones(btnCerrar));

            _txtBuscar.TextChanged += (s, e) => { _timerBuscar.Stop(); _timerBuscar.Start(); };
            _timerBuscar.Tick += (s, e) => Buscar();
            // Al bajar rápido con las flechas se lee solo el último
            _productos.SelectionChanged += (s, e) => { if (_llenando) return; _timerElegir.Stop(); _timerElegir.Start(); };
            _timerElegir.Tick += (s, e) => Mostrar();
            _cboTipo.SelectedIndexChanged += (s, e) => Mostrar();
            _cboBodega.SelectedIndexChanged += (s, e) => Buscar(); // también cambia el stock de la lista
            Load += (s, e) => Buscar();
            Shown += (s, e) => _txtBuscar.Focus();
            FormClosed += (s, e) => { _timerBuscar.Dispose(); _timerElegir.Dispose(); };
        }

        private static void Minimo(DataGridViewColumn c, string muestra, string titulo = null) =>
            c.MinimumWidth = Math.Max(TextRenderer.MeasureText(muestra, Estilo.Negrita).Width, TextRenderer.MeasureText(titulo ?? c.HeaderText, Estilo.Negrita).Width) + Estilo.Px(12);

        private int? Bodega => (_cboBodega.SelectedItem as Opcion)?.Id;
        private Producto Elegido => _productos.CurrentRow != null && _productos.CurrentRow.Index < _items.Count ? _items[_productos.CurrentRow.Index] : null;

        /// <summary>Llena la lista de productos, también los inactivos, y deja elegido el mismo si sigue ahí.</summary>
        private void Buscar()
        {
            _timerBuscar.Stop();
            int? antes = Elegido?.Id;
            List<Producto> items = null;
            if (!Ui.Intentar(this, () => items = ProductoRepo.Buscar(_txtBuscar.Text, incluirInactivos: true, max: MaxProductos, bodegaId: Bodega))) return;
            _llenando = true;
            _productos.Rows.Clear();
            _items = items;
            foreach (var p in _items)
            {
                int i = _productos.Rows.Add(p.Nombre + (p.Activo ? "" : " (inactivo)"), Ui.FormatoCantidad(p.Stock, p.EsPeso));
                if (!p.Activo) _productos.Rows[i].DefaultCellStyle.ForeColor = Estilo.Apagado;
            }
            int fila = _items.FindIndex(p => p.Id == antes);
            if (_items.Count > 0) _productos.CurrentCell = _productos.Rows[Math.Max(0, fila)].Cells[0];
            _llenando = false;
            Mostrar();
        }

        private void Mostrar()
        {
            _timerElegir.Stop();
            var p = Elegido;
            _grilla.Rows.Clear();
            _lblResumen.Text = "";
            if (p == null)
            {
                _lblProducto.Text = _txtBuscar.Text.Trim().Length > 0 ? "Ningún producto coincide con la búsqueda" : "Todavía no hay productos";
                return;
            }
            _lblProducto.Text = p.Nombre;
            List<MovimientoKardex> movs = null;
            bool? entradas = _cboTipo.SelectedIndex == 0 ? (bool?)null : _cboTipo.SelectedIndex == 1;
            if (!Ui.Intentar(this, () => { movs = InventarioRepo.Kardex(p.Id, Maximo, Bodega, entradas); p = ProductoRepo.Obtener(p.Id, Bodega) ?? p; })) return;
            _lblProducto.Text = $"{p.Nombre}  ·  Stock actual: {Ui.FormatoCantidad(p.Stock, p.EsPeso)}";
            foreach (var m in movs)
                _grilla.Rows.Add(m.Fecha.ToString("dd-MM-yyyy HH:mm"), m.Movimiento, m.Documento,
                    m.Cantidad > 0 ? Ui.FormatoCantidad(m.Cantidad, p.EsPeso) : "",
                    m.Cantidad < 0 ? Ui.FormatoCantidad(-m.Cantidad, p.EsPeso) : "",
                    Ui.FormatoCantidad(m.Saldo, p.EsPeso),
                    m.CostoUnitario.HasValue ? Clp.Formatear(m.CostoUnitario.Value) : "",
                    m.UsuarioNombre, string.Join(" · ", new[] { m.ProveedorNombre, m.Observacion }.Where(x => !string.IsNullOrEmpty(x))), m.BodegaNombre);
            if (movs.Count == 0) { _lblResumen.Text = entradas == null ? "Sin movimientos todavía" : entradas.Value ? "No tiene entradas" : "No tiene salidas"; return; }
            var partes = new List<string> { movs.Count == Maximo ? $"Últimos {Maximo} movimientos" : movs.Count == 1 ? "1 movimiento" : $"{movs.Count} movimientos" };
            if (entradas != false) partes.Add("Entró: " + Ui.FormatoCantidad(movs.Where(m => m.Cantidad > 0).Sum(m => m.Cantidad), p.EsPeso));
            if (entradas != true) partes.Add("Salió: " + Ui.FormatoCantidad(-movs.Where(m => m.Cantidad < 0).Sum(m => m.Cantidad), p.EsPeso));
            _lblResumen.Text = string.Join("  ·  ", partes);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Escape) { Close(); return true; }
            if ((tecla == Keys.Down || tecla == Keys.Up) && _txtBuscar.Focused && _productos.CurrentRow != null)
            {
                int i = _productos.CurrentRow.Index + (tecla == Keys.Down ? 1 : -1);
                if (i >= 0 && i < _productos.Rows.Count) _productos.CurrentCell = _productos.Rows[i].Cells[0];
                return true;
            }
            if (tecla == Keys.Enter && _txtBuscar.Focused) { Buscar(); _txtBuscar.SelectAll(); return true; } // el lector de códigos termina con Enter
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }
}
