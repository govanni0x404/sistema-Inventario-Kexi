using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Elige productos y cuántas etiquetas de cada uno. No guarda nada: solo arma la hoja para imprimir o guardar en PDF.</summary>
    internal class EtiquetasForm : Ventana
    {
        private const int ColPrecio = 2, ColCantidad = 3;
        private readonly TextBox _txtEscanear = new TextBox { MaxLength = 150, Width = 230, Margin = new Padding(3, 6, 3, 3) };
        private readonly ComboBox _cboCategoria = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, Margin = new Padding(3, 7, 3, 3) };
        private readonly ComboBox _cboFormato = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210, Margin = new Padding(3, 5, 12, 3) };
        private readonly ComboBox _cboPrecio = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Margin = new Padding(3, 5, 12, 3) };
        private readonly TextBox _txtDesde = new TextBox { MaxLength = 2, Width = 40, Text = "1", TextAlign = HorizontalAlignment.Right, Margin = new Padding(3, 6, 12, 3) };
        private readonly CheckBox _chkOferta = Casilla("Con la oferta de hoy", false), _chkCodigo = Casilla("Código de barras", true), _chkGuias = Casilla("Líneas para recortar", false);
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly Label _resumen = new Label { Dock = DockStyle.Bottom, Height = 34, ForeColor = Estilo.TextoSuave, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(16, 0, 0, 0) };
        private List<ListaPrecios> _listas = new List<ListaPrecios>();

        public EtiquetasForm()
        {
            Text = "Etiquetas de precio";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(960, 620);
            MinimumSize = new Size(900, 440);
            ShowInTaskbar = false;
            _cboFormato.Items.AddRange(FormatoEtiqueta.Todos);
            _cboPrecio.Items.AddRange(new object[] { "Precio normal", "Sin precio" });
            Ui.Intentar(this, () =>
            {
                _listas = PrecioRepo.Listas();
                foreach (var c in CategoriaRepo.Listar()) _cboCategoria.Items.Add(new Opcion(c.Id, c.Nombre));
            });
            _cboPrecio.Items.AddRange(_listas.ToArray());
            _cboFormato.SelectedIndex = _cboPrecio.SelectedIndex = 0;
            if (_cboCategoria.Items.Count > 0) _cboCategoria.SelectedIndex = 0;

            var fila1 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(13, 4, 13, 0), WrapContents = false };
            var btnBuscar = Ui.Boton("Buscar (F4)");
            var btnCategoria = Ui.Boton("Agregar todos", 130);
            var btnQuitar = Ui.Boton("Quitar", 90);
            btnCategoria.Enabled = _cboCategoria.Items.Count > 0;
            fila1.Controls.AddRange(new Control[] { Etiqueta("Escanear:"), _txtEscanear, btnBuscar, Etiqueta("Categoría:"), _cboCategoria, btnCategoria, btnQuitar });
            var fila2 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(13, 0, 13, 0), WrapContents = false };
            fila2.Controls.AddRange(new Control[] { Etiqueta("Hoja:"), _cboFormato, Etiqueta("Empezar en la etiqueta N°:"), _txtDesde, Etiqueta("Precio:"), _cboPrecio });
            var fila3 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(13, 0, 13, 0), WrapContents = false };
            fila3.Controls.AddRange(new Control[] { _chkCodigo, _chkOferta, _chkGuias });

            _grilla.ReadOnly = false;
            _grilla.SelectionMode = DataGridViewSelectionMode.CellSelect;
            _grilla.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            _grilla.AlternatingRowsDefaultCellStyle.BackColor = Color.Empty;
            foreach (var (titulo, peso, editable) in new[] { ("Código de barras", 120f, false), ("Producto", 300f, false), ("Precio", 90f, false), ("Etiquetas", 80f, true) })
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, ReadOnly = !editable, SortMode = DataGridViewColumnSortMode.NotSortable, MaxInputLength = 4 };
                if (peso < 100) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                if (editable) c.DefaultCellStyle.BackColor = Estilo.Editable;
                _grilla.Columns.Add(c);
            }
            var centro = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 6, 16, 0) };
            centro.Controls.Add(_grilla);
            var btnVer = Ui.Boton("Ver etiquetas (F5)", 170);
            btnVer.Aspecto = Aspecto.Principal;
            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            Controls.Add(centro);
            Controls.Add(fila3);
            Controls.Add(fila2);
            Controls.Add(fila1);
            Controls.Add(_resumen);
            Controls.Add(Ui.BarraBotones(btnCerrar, btnVer));

            btnBuscar.Click += (s, e) => Buscar(_txtEscanear.Text);
            btnCategoria.Click += (s, e) => AgregarCategoria();
            btnQuitar.Click += (s, e) => { if (_grilla.CurrentRow != null) _grilla.Rows.Remove(_grilla.CurrentRow); Sumar(); };
            btnVer.Click += (s, e) => VerHoja();
            btnCerrar.Click += (s, e) => Close();
            _cboFormato.SelectedIndexChanged += (s, e) => Sumar();
            _chkCodigo.CheckedChanged += (s, e) => Sumar();
            _txtDesde.TextChanged += (s, e) => Sumar();
            _cboPrecio.SelectedIndexChanged += (s, e) => { _chkOferta.Enabled = _cboPrecio.SelectedIndex != 1; Precios(Filas); };
            _chkOferta.CheckedChanged += (s, e) => Precios(Filas);
            _grilla.CellEndEdit += (s, e) => Sumar();
            Sumar();
            Shown += (s, e) => _txtEscanear.Focus();
        }

        private static Label Etiqueta(string t) => new Label { Text = t, AutoSize = true, Margin = new Padding(3, 9, 3, 3) };
        private static CheckBox Casilla(string t, bool marcada) => new CheckBox { Text = t, Checked = marcada, AutoSize = true, Margin = new Padding(3, 5, 16, 3) };

        private List<DataGridViewRow> Filas => _grilla.Rows.Cast<DataGridViewRow>().ToList();
        private FormatoEtiqueta Formato => (FormatoEtiqueta)_cboFormato.SelectedItem;

        /// <summary>El precio que lleva cada etiqueta, según la lista elegida.</summary>
        private void Precios(List<DataGridViewRow> filas)
        {
            var lista = _cboPrecio.SelectedItem as ListaPrecios;
            if (!Ui.Intentar(this, () => PrecioRepo.Cargar(filas.Select(f => (Producto)f.Tag).ToList(), lista?.Id))) return;
            foreach (var f in filas)
            {
                var p = (Producto)f.Tag;
                if (!_chkOferta.Checked) p.PrecioOferta = null;
                f.Cells[ColPrecio].Tag = _cboPrecio.SelectedIndex == 1 ? null : (object)Core.Precios.Calcular(p, null, lista);
                f.Cells[ColPrecio].Value = f.Cells[ColPrecio].Tag is long precio ? Clp.Formatear(precio) + (p.EsPeso ? " /kg" : "") : "";
            }
        }

        private static int? Cantidad(DataGridViewRow f) => int.TryParse(f.Cells[ColCantidad].Value?.ToString().Trim(), out var n) && n > 0 ? n : (int?)null;

        private void Sumar()
        {
            int total = 0, sinBarras = 0;
            foreach (var f in Filas)
            {
                var n = Cantidad(f);
                f.Cells[ColCantidad].ErrorText = n == null ? "Escriba cuántas etiquetas" : "";
                bool cabe = !_chkCodigo.Checked || HojaEtiquetas.CabeCodigo(((Producto)f.Tag).CodigoBarras, Formato);
                f.Cells[0].ErrorText = cabe ? "" : "Este código es muy largo o tiene letras que un lector no lee: sale sin barras";
                if (!cabe) sinBarras++;
                total += n ?? 0;
            }
            if (total == 0) { _resumen.Text = "Escanee o busque los productos. Imprima al 100 % (tamaño real), sin \"ajustar a la página\"."; return; }
            int desde = int.TryParse(_txtDesde.Text, out var d) && d >= 1 && d <= Formato.PorHoja ? d : 1, hojas = (total + desde - 2) / Formato.PorHoja + 1;
            _resumen.Text = $"{total} etiqueta(s) en {hojas} hoja(s)" + (sinBarras > 0 ? $"  ·  {sinBarras} producto(s) salen sin barras" : "") + "  ·  Imprima al 100 % (tamaño real), sin \"ajustar a la página\".";
        }

        private void Agregar(IEnumerable<Producto> productos, bool sumar)
        {
            var ya = Filas.ToDictionary(f => ((Producto)f.Tag).Id);
            var nuevas = new List<DataGridViewRow>();
            DataGridViewRow ultima = null;
            foreach (var p in productos)
            {
                if (ya.TryGetValue(p.Id, out ultima))
                {
                    if (sumar) ultima.Cells[ColCantidad].Value = ((Cantidad(ultima) ?? 0) + 1).ToString();
                    continue;
                }
                ultima = _grilla.Rows[_grilla.Rows.Add(p.CodigoBarras, p.Nombre, "", "1")];
                ultima.Tag = p;
                nuevas.Add(ultima);
            }
            if (nuevas.Count > 0) Precios(nuevas);
            if (ultima != null) _grilla.CurrentCell = ultima.Cells[ColCantidad];
            Sumar();
        }

        private void AgregarCategoria()
        {
            if (!(_cboCategoria.SelectedItem is Opcion c)) return;
            List<Producto> ps = null;
            if (!Ui.Intentar(this, () => ps = ProductoRepo.Buscar("", categoriaId: c.Id, max: HojaEtiquetas.Maximo))) return;
            if (ps.Count == 0) { Ui.Info(this, "Esa categoría no tiene productos."); return; }
            Agregar(ps, false);
        }

        private void Buscar(string texto)
        {
            using (var f = new SelectorProductoForm(texto))
                if (f.ShowDialog(this) == DialogResult.OK) { _txtEscanear.Clear(); Agregar(new[] { f.Elegido }, true); }
            _txtEscanear.Focus();
            _txtEscanear.SelectAll();
        }

        private Hoja Armar()
        {
            var mal = Filas.FirstOrDefault(f => Cantidad(f) == null);
            if (mal != null)
            {
                _grilla.CurrentCell = mal.Cells[ColCantidad];
                throw new ValidacionException($"{((Producto)mal.Tag).Nombre}:\nescriba cuántas etiquetas, o quítelo de la lista.");
            }
            int.TryParse(_txtDesde.Text, out var desde);
            return HojaEtiquetas.Crear(Filas.Select(f => new Etiqueta
            {
                Nombre = ((Producto)f.Tag).Nombre, Codigo = ((Producto)f.Tag).CodigoBarras, EsPeso = ((Producto)f.Tag).EsPeso, Precio = f.Cells[ColPrecio].Tag as long?, Cantidad = Cantidad(f).Value
            }), Formato, desde, _chkCodigo.Checked, _chkGuias.Checked);
        }

        private void VerHoja()
        {
            _grilla.EndEdit();
            Hoja h = null;
            if (!Ui.Intentar(this, () => h = Armar())) return;
            using (var f = new HojaForm("Etiquetas de precio", $"Etiquetas {DateTime.Now:yyyy-MM-dd}", h)) f.ShowDialog(this);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            switch (tecla)
            {
                case Keys.F4: Buscar(_txtEscanear.Text); return true;
                case Keys.F5: VerHoja(); return true;
                case Keys.Enter when _txtEscanear.Focused:
                    var texto = _txtEscanear.Text.Trim();
                    Producto p = null;
                    if (texto.Length == 0 || !Ui.Intentar(this, () => p = ProductoRepo.BuscarPorCodigo(texto, out decimal _))) return true;
                    if (p == null) { Buscar(texto); return true; }
                    _txtEscanear.Clear();
                    Agregar(new[] { p }, true);
                    _txtEscanear.Focus();
                    return true;
                case Keys.Enter when _grilla.ContainsFocus: _grilla.EndEdit(); _txtEscanear.Focus(); return true;
                case Keys.Escape when !_grilla.IsCurrentCellInEditMode: Close(); return true;
            }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }
}
