using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Elemento de un ComboBox con Id (null = ninguno).</summary>
    internal class Opcion
    {
        public int? Id;
        public string Texto;
        public Opcion(int? id, string texto) { Id = id; Texto = texto; }
        public override string ToString() => Texto;
    }

    // ======================= LISTADO DE PRODUCTOS =======================
    internal class ProductosForm : ListaBaseForm<Producto>
    {
        private readonly ComboBox _cboCategoria = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Margin = new Padding(3, 3, 3, 3) };

        private readonly CheckBox _chkStockBajo = new CheckBox { Text = "Solo stock bajo", AutoSize = true, Margin = new Padding(12, 6, 3, 3) };

        private readonly ComboBox _cboBodega = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, Margin = new Padding(3, 3, 3, 3) };

        public ProductosForm(bool soloStockBajo = false) : base("Productos", Sesion.Usuario.PuedeEditarCatalogo)
        {
            Size = new Size(1180, 680);
            MinimumSize = new Size(1040, 400);
            PanelFiltros.Controls.Add(new Label { Text = "Categoría:", AutoSize = true, Margin = new Padding(16, 7, 3, 3) });
            PanelFiltros.Controls.Add(_cboCategoria);
            _cboBodega.Items.Add(new Opcion(null, "(Todas)"));
            Ui.Intentar(this, () => { foreach (var b in BodegaRepo.Listar()) _cboBodega.Items.Add(new Opcion(b.Id, b.Nombre)); });
            _cboBodega.SelectedIndex = 0;
            if (_cboBodega.Items.Count > 2) // con una sola bodega no hace falta elegir
            {
                PanelFiltros.Controls.Add(new Label { Text = "Stock de:", AutoSize = true, Margin = new Padding(12, 7, 3, 3) });
                PanelFiltros.Controls.Add(_cboBodega);
                _cboCategoria.Width = _cboBodega.Width = 125;
            }
            _cboBodega.SelectedIndexChanged += (s, e) => Recargar();
            PanelFiltros.Controls.Add(_chkStockBajo);
            PanelFiltros.Controls.SetChildIndex(ChkInactivos, PanelFiltros.Controls.Count - 1);
            _chkStockBajo.Checked = soloStockBajo;
            _chkStockBajo.CheckedChanged += (s, e) => Recargar();

            if (Sesion.Usuario.PuedeEditarCatalogo)
            {
                var btnHistorial = Ui.Boton("Historial (F7)", 130);
                btnHistorial.Height = 30;
                btnHistorial.Margin = new Padding(12, 0, 3, 0);
                btnHistorial.Click += (s, e) => VerHistorial();
                PanelFiltros.Controls.Add(btnHistorial);
                KeyDown += (s, e) => { if (e.KeyCode == Keys.F7) { VerHistorial(); e.Handled = true; } };
            }

            _cboCategoria.Items.Add(new Opcion(null, "(Todas)"));
            Ui.Intentar(this, () => { foreach (var c in CategoriaRepo.Listar()) _cboCategoria.Items.Add(new Opcion(c.Id, c.Nombre)); });
            _cboCategoria.SelectedIndex = 0;
            _cboCategoria.SelectedIndexChanged += (s, e) => Recargar();
        }

        protected override IEnumerable<Columna<Producto>> Columnas() => new[]
        {
            new Columna<Producto>("Código de barras", p => p.CodigoBarras, 115),
            new Columna<Producto>("Nombre", p => p.Nombre, 260),
            new Columna<Producto>("Categoría", p => p.CategoriaNombre, 110),
            new Columna<Producto>("Venta", p => p.EsPeso ? "Por kg" : "Unidad", 60),
            new Columna<Producto>("Precio", p => Clp.Formatear(p.PrecioVenta), 80, true),
            new Columna<Producto>("Stock", p => Ui.FormatoCantidad(p.Stock, p.EsPeso), 80, true),
            new Columna<Producto>("Mínimo", p => Ui.FormatoCantidad(p.StockMinimo, p.EsPeso), 70, true)
        };

        protected override List<Producto> Cargar(string filtro, bool inactivos) =>
            ProductoRepo.Buscar(filtro, inactivos, (_cboCategoria.SelectedItem as Opcion)?.Id, soloStockBajo: _chkStockBajo.Checked, bodegaId: (_cboBodega.SelectedItem as Opcion)?.Id);

        private void VerHistorial()
        {
            if (Seleccionado == null) return;
            using (var f = new KardexForm(Seleccionado)) f.PantallaCompleta().ShowDialog(this);
        }

        protected override bool Nuevo() => AbrirFicha(new Producto());

        protected override bool Editar(Producto p)
        {
            Producto completo = null;
            if (!Ui.Intentar(this, () => completo = ProductoRepo.Obtener(p.Id)) || completo == null) return false;
            return AbrirFicha(completo);
        }

        private bool AbrirFicha(Producto p)
        {
            using (var f = new ProductoEditForm(p)) return f.ShowDialog(this) == DialogResult.OK;
        }

        protected override bool EsActivo(Producto p) => p.Activo;
        protected override void CambiarActivo(Producto p, bool activo) => ProductoRepo.CambiarActivo(p.Id, activo);
        protected override bool MismoItem(Producto a, Producto b) => a.Id == b.Id;
        protected override string Descripcion(Producto p) => p.Nombre;

        protected override void FormatearCelda(Producto p, DataGridViewCellFormattingEventArgs e)
        {
            if (e.ColumnIndex == 5 && p.StockBajo && _cboBodega.SelectedIndex <= 0) // el mínimo es para todas las bodegas juntas
            {
                e.CellStyle.ForeColor = Estilo.Error;
                e.CellStyle.Font = Estilo.Negrita;
            }
        }
    }

    // ======================= FICHA DE PRODUCTO =======================
    internal class ProductoEditForm : Ventana
    {
        private readonly Producto _p;
        private readonly TextBox _txtCodigoBarras = Ui.Texto(30);
        private readonly TextBox _txtNombre = Ui.Texto(150);
        private readonly ComboBox _cboCategoria = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _cboProveedor = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _cboTipo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly NumericUpDown _numCosto = Ui.Pesos();
        private readonly NumericUpDown _numPrecio = Ui.Pesos();
        private readonly CheckBox _chkIva = new CheckBox { Text = "Afecto a IVA", AutoSize = true };
        private readonly CheckBox _chkBoton = new CheckBox { Text = "Favorito (botón en el punto de venta)", AutoSize = true, Margin = new Padding(24, 3, 3, 3) };
        private readonly CheckBox _chkVence = new CheckBox { Text = "Tiene vencimiento (la fecha se anota al recibirlo)", AutoSize = true, Margin = new Padding(20, 4, 3, 3) };
        private readonly NumericUpDown _numMinimo = Ui.Cantidad(0);
        private readonly Label _lblCalculo = new Label { AutoSize = true, ForeColor = Estilo.TextoSuave };
        private readonly Label _lblStock = new Label { AutoSize = true, ForeColor = Estilo.TextoSuave };
        private readonly TextBox _txtEscanear = Ui.Texto(30);
        private readonly DataGridView _grilla = Ui.Grilla();
        private decimal _iva = 19;

        public ProductoEditForm(Producto p)
        {
            _p = p;
            Ui.EstiloDialogo(this, p.Id == 0 ? "Nuevo producto" : "Editar producto", 760, 680);

            var t = Ui.Tabla(160);
            t.Dock = DockStyle.Top;
            t.AutoSize = true;
            t.AutoScroll = false;
            Ui.Campo(t, "Código de barras:", _txtCodigoBarras);
            Ui.Completo(t, new Label { Text = "Escanee o escriba el código. Si lo deja vacío, se crea un EAN-13 automático.", ForeColor = Estilo.TextoSuave, AutoSize = true, Margin = new Padding(160, 0, 3, 4) });
            Ui.Campo(t, "Nombre:", _txtNombre);
            Ui.Campo(t, "Categoría:", _cboCategoria);
            Ui.Campo(t, "Proveedor:", _cboProveedor);
            Ui.Campo(t, "Se vende:", _cboTipo);
            Ui.Campo(t, "Costo neto (sin IVA):", _numCosto);
            Ui.Campo(t, "Precio venta (con IVA):", _numPrecio);
            var opciones = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            opciones.Controls.AddRange(new Control[] { _chkIva, _chkBoton });
            Ui.Campo(t, "", opciones);
            Ui.Completo(t, _lblCalculo).Margin = new Padding(160, 0, 3, 6);
            var minimo = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            _numMinimo.Width = 130;
            _numMinimo.Margin = new Padding(0, 2, 3, 3);
            minimo.Controls.AddRange(new Control[] { _numMinimo, _chkVence });
            Ui.Campo(t, "Stock mínimo:", minimo);
            Ui.Completo(t, _lblStock).Margin = new Padding(160, 0, 3, 6);

            // ---- Códigos de barra ----
            var grupo = new GroupBox { Text = "Otros códigos: cajas o packs (opcional; escanee o escriba y presione Enter)", Dock = DockStyle.Fill, Padding = new Padding(10) };
            var filaEscaneo = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, WrapContents = false };
            _txtEscanear.Width = 260;
            var btnAgregar = Ui.Boton("Agregar", 100);
            var btnQuitar = Ui.Boton("Quitar seleccionado", 170);
            filaEscaneo.Controls.AddRange(new Control[] { _txtEscanear, btnAgregar, btnQuitar });

            _grilla.ReadOnly = false;
            _grilla.SelectionMode = DataGridViewSelectionMode.CellSelect;
            _grilla.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Código de barras", FillWeight = 160, MaxInputLength = 30 });
            _grilla.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Descuenta", FillWeight = 110, DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight } });
            _grilla.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Precio pack", FillWeight = 110, DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight } });
            _grilla.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Descripción", FillWeight = 150, MaxInputLength = 60 });
            var ayuda = new Label
            {
                Dock = DockStyle.Bottom, Height = 36, ForeColor = Estilo.TextoSuave,
                Text = "Ejemplo: el código de la caja de 6 descuenta 6 unidades (con su precio pack, si lo tiene). El código de la unidad va arriba."
            };
            grupo.Controls.Add(_grilla);
            grupo.Controls.Add(ayuda);
            grupo.Controls.Add(filaEscaneo);

            var btnGuardar = Ui.Boton("Guardar (Ctrl+S)", 150);
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            CancelButton = btnCancelar;

            var contenedor = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 8, 8) };
            contenedor.Controls.Add(grupo);
            Controls.Add(contenedor);
            Controls.Add(t);
            var btnPrecios = Ui.Boton("Listas e historial de precios", 220);
            btnPrecios.Visible = p.Id != 0;
            btnPrecios.Click += (s, e) => { using (var f = new PreciosProductoForm(p.Id)) f.ShowDialog(this); };
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar, btnPrecios));

            // ---- Eventos ----
            btnGuardar.Click += (s, e) => Guardar();
            btnAgregar.Click += (s, e) => AgregarCodigo();
            btnQuitar.Click += (s, e) => { if (_grilla.CurrentRow != null) _grilla.Rows.Remove(_grilla.CurrentRow); };
            // El lector envía Enter al terminar: pasar directo al nombre
            _txtCodigoBarras.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { _txtNombre.Focus(); e.Handled = e.SuppressKeyPress = true; } };
            _txtEscanear.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { AgregarCodigo(); e.Handled = e.SuppressKeyPress = true; } };
            KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.S) { Guardar(); e.Handled = e.SuppressKeyPress = true; } };
            _numCosto.ValueChanged += (s, e) => Recalcular();
            _numPrecio.ValueChanged += (s, e) => Recalcular();
            _chkIva.CheckedChanged += (s, e) => Recalcular();
            _cboTipo.SelectedIndexChanged += (s, e) => CambioTipo();

            if (!Sesion.Usuario.Puede(Permisos.Precio)) { _numPrecio.Enabled = false; _grilla.ReadOnly = true; btnAgregar.Enabled = btnQuitar.Enabled = _txtEscanear.Enabled = false; }

            CargarDatos();
            Shown += (s, e) => (_p.Id == 0 ? _txtCodigoBarras : _txtNombre).Focus();
        }

        private void CargarDatos()
        {
            Ui.Intentar(this, () =>
            {
                _iva = decimal.Parse(ConfigNegocio.Obtener("IVA_PORCENTAJE", "19"), CultureInfo.InvariantCulture);

                _cboCategoria.Items.Add(new Opcion(null, "(Sin categoría)"));
                foreach (var c in CategoriaRepo.Listar(incluirInactivas: true).Where(c => c.Activo || c.Id == _p.CategoriaId))
                    _cboCategoria.Items.Add(new Opcion(c.Id, c.Nombre));
                _cboProveedor.Items.Add(new Opcion(null, "(Sin proveedor)"));
                foreach (var pr in ProveedorRepo.Listar(incluirInactivos: true).Where(pr => pr.Activo || pr.Id == _p.ProveedorId))
                    _cboProveedor.Items.Add(new Opcion(pr.Id, pr.Nombre));
            });

            // Producto nuevo: proponer la categoría "General" si existe
            int? categoria = _p.Id == 0 && _p.CategoriaId == null
                ? _cboCategoria.Items.Cast<Opcion>().FirstOrDefault(o => o.Texto == "General")?.Id
                : _p.CategoriaId;
            Seleccionar(_cboCategoria, categoria);
            Seleccionar(_cboProveedor, _p.ProveedorId);

            _cboTipo.Items.Add("Por unidad");
            _cboTipo.Items.Add("A granel (por kilo)");
            _cboTipo.SelectedIndex = _p.EsPeso ? 1 : 0;

            _txtCodigoBarras.Text = _p.CodigoBarras;
            _txtNombre.Text = _p.Nombre;
            _numCosto.Value = Math.Min(_p.Costo, (long)_numCosto.Maximum);
            _numPrecio.Value = Math.Min(_p.PrecioVenta, (long)_numPrecio.Maximum);
            _chkIva.Checked = _p.AfectoIva;
            _chkBoton.Checked = _p.BotonVenta;
            _chkVence.Checked = _p.ControlaVencimiento;
            _numMinimo.Value = Math.Min(_p.StockMinimo, _numMinimo.Maximum);
            _lblStock.Text = _p.Id == 0
                ? "El stock se ingresa después de guardar, en Bodega → Entrada de mercadería (F6)."
                : $"Stock actual: {Ui.FormatoCantidad(_p.Stock, _p.EsPeso)} (se modifica con Entrada o Conteo).";

            foreach (var c in _p.Codigos)
                _grilla.Rows.Add(c.CodigoBarras, c.Factor.ToString("0.###", CultureInfo.InvariantCulture),
                    c.PrecioPack.HasValue ? c.PrecioPack.Value.ToString() : "", c.Descripcion);
            Recalcular();
        }

        private static void Seleccionar(ComboBox cbo, int? id)
        {
            for (int i = 0; i < cbo.Items.Count; i++)
                if (((Opcion)cbo.Items[i]).Id == id) { cbo.SelectedIndex = i; return; }
            cbo.SelectedIndex = 0;
        }

        private void CambioTipo()
        {
            bool peso = _cboTipo.SelectedIndex == 1;
            _numMinimo.DecimalPlaces = peso ? 3 : 0;
            Recalcular();
        }

        private void Recalcular()
        {
            long precio = (long)_numPrecio.Value, costo = (long)_numCosto.Value;
            long neto = precio, iva = 0;
            if (_chkIva.Checked) Clp.DesglosarIva(precio, _iva, out neto, out iva);
            var margen = costo > 0 ? $"{(neto - costo) * 100m / costo:0.#}%" : "—";
            var unidad = _cboTipo.SelectedIndex == 1 ? " por kg" : "";
            _lblCalculo.Text = $"Neto: {Clp.Formatear(neto)} · IVA: {Clp.Formatear(iva)} · Ganancia: {Clp.Formatear(neto - costo)} ({margen}){unidad}";
            _lblCalculo.ForeColor = neto < costo ? Estilo.Error : Estilo.TextoSuave;
        }

        private void AgregarCodigo()
        {
            var codigo = _txtEscanear.Text.Trim();
            if (codigo.Length == 0) return;
            if (codigo == _txtCodigoBarras.Text.Trim())
            {
                Ui.Aviso(this, "Ese ya es el código de barras principal del producto.");
                _txtEscanear.SelectAll();
                return;
            }
            foreach (DataGridViewRow r in _grilla.Rows)
                if (string.Equals(r.Cells[0].Value as string, codigo, StringComparison.Ordinal))
                {
                    Ui.Aviso(this, "Ese código ya está en la lista.");
                    _txtEscanear.SelectAll();
                    return;
                }
            _grilla.Rows.Add(codigo, "1", "", "");
            _txtEscanear.Clear();
            _txtEscanear.Focus();
        }

        private void Guardar()
        {
            _grilla.EndEdit();
            var codigos = new List<ProductoCodigo>();
            foreach (DataGridViewRow r in _grilla.Rows)
            {
                if (r.IsNewRow) continue;
                var cb = (r.Cells[0].Value as string ?? "").Trim();
                var factorTxt = r.Cells[1].Value as string;
                var packTxt = new string((r.Cells[2].Value as string ?? "").Where(char.IsDigit).ToArray());
                if (cb.Length == 0 && string.IsNullOrWhiteSpace(factorTxt) && packTxt.Length == 0) continue;
                if (!Ui.LeerDecimal(string.IsNullOrWhiteSpace(factorTxt) ? "1" : factorTxt, out var factor))
                {
                    Ui.Aviso(this, $"La cantidad del código {cb} no es un número válido.");
                    return;
                }
                codigos.Add(new ProductoCodigo
                {
                    CodigoBarras = cb, Factor = factor,
                    PrecioPack = packTxt.Length > 0 && long.TryParse(packTxt, out var pack) ? pack : (long?)null,
                    Descripcion = r.Cells[3].Value as string
                });
            }

            var datos = new Producto
            {
                Id = _p.Id,
                CodigoBarras = _txtCodigoBarras.Text,
                Nombre = _txtNombre.Text,
                CategoriaId = (_cboCategoria.SelectedItem as Opcion)?.Id,
                ProveedorId = (_cboProveedor.SelectedItem as Opcion)?.Id,
                TipoVenta = _cboTipo.SelectedIndex == 1 ? TiposVenta.Peso : TiposVenta.Unidad,
                Costo = (long)_numCosto.Value,
                PrecioVenta = (long)_numPrecio.Value,
                AfectoIva = _chkIva.Checked,
                StockMinimo = _numMinimo.Value,
                BotonVenta = _chkBoton.Checked,
                ControlaVencimiento = _chkVence.Checked,
                Activo = _p.Activo,
                Codigos = codigos
            };

            if (datos.PrecioVenta == 0 && !Ui.Confirmar(this, "El precio de venta es $0. ¿Guardar de todas formas?")) return;

            if (Ui.Intentar(this, () => ProductoRepo.Guardar(datos)))
            {
                _p.Id = datos.Id;
                DialogResult = DialogResult.OK;
                Close();
            }
        }
    }
}
