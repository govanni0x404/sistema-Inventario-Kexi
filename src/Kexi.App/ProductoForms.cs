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
        private readonly CheckBox _chkBoton = new CheckBox { Text = "Favorito (botón en el punto de venta)", AutoSize = true };
        private readonly CheckBox _chkVence = new CheckBox { Text = "Tiene vencimiento (la fecha se anota al recibirlo)", AutoSize = true, Margin = new Padding(20, 4, 3, 3) };
        private readonly NumericUpDown _numMinimo = Ui.Cantidad(0);
        private readonly Label _lblPrecio = new Label { AutoSize = true, Margin = new Padding(0, 9, 12, 3) };
        private readonly BotonKexi _btnPacks = Ui.Boton("Cajas o packs", 150);
        private readonly Label _lblStock = new Label { AutoSize = true, ForeColor = Estilo.TextoSuave };
        private decimal _iva = 19;
        // Se cambian en sus propias ventanas y se guardan junto con la ficha
        private long _costo, _precio;
        private bool _afecto;
        private List<ProductoCodigo> _codigos;

        public ProductoEditForm(Producto p)
        {
            _p = p;
            _costo = _p.Costo;
            _precio = _p.PrecioVenta;
            _afecto = _p.AfectoIva;
            _codigos = _p.Codigos;
            Ui.EstiloDialogo(this, p.Id == 0 ? "Nuevo producto" : "Editar producto", 760, p.Id == 0 ? 430 : 480);

            var t = Ui.Tabla(160);
            Ui.Campo(t, "Código de barras:", _txtCodigoBarras);
            Ui.Completo(t, new Label { Text = "Escanee o escriba el código. Si lo deja vacío, se crea un EAN-13 automático.", ForeColor = Estilo.TextoSuave, AutoSize = true, Margin = new Padding(160, 0, 3, 4) });
            Ui.Campo(t, "Nombre:", _txtNombre);
            Ui.Campo(t, "Categoría:", _cboCategoria);
            Ui.Campo(t, "Proveedor:", _cboProveedor);
            Ui.Campo(t, "Se vende:", _cboTipo);
            Ui.Campo(t, "", _chkBoton);
            var minimo = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            _numMinimo.Width = 130;
            _numMinimo.Margin = new Padding(0, 2, 3, 3);
            minimo.Controls.AddRange(new Control[] { _numMinimo, _chkVence });
            Ui.Campo(t, "Stock mínimo:", minimo);
            Ui.Completo(t, _lblStock).Margin = new Padding(160, 0, 3, 6);

            if (p.Id != 0) // al crear, el precio se pide después de "Guardar"
            {
                var precio = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                var btnPrecio = Ui.Boton("Cambiar precio...", 150);
                btnPrecio.Click += (s, e) => PedirPrecio(false);
                precio.Controls.AddRange(new Control[] { _lblPrecio, btnPrecio });
                Ui.Campo(t, "Precio de venta:", precio);
            }
            Ui.Completo(t, new Label { AutoSize = true }); // la última fila se estira

            var btnGuardar = Ui.Boton("Guardar (Ctrl+S)", 150);
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            CancelButton = btnCancelar;

            Controls.Add(t);
            var btnPrecios = Ui.Boton("Listas e historial de precios", 220);
            btnPrecios.Visible = p.Id != 0;
            btnPrecios.Click += (s, e) => { using (var f = new PreciosProductoForm(p.Id)) f.ShowDialog(this); };
            _btnPacks.Visible = p.Id != 0;
            _btnPacks.Click += (s, e) => VerPacks();
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar, btnPrecios, _btnPacks));

            // ---- Eventos ----
            btnGuardar.Click += (s, e) => Guardar();
            // El lector envía Enter al terminar: pasar directo al nombre
            _txtCodigoBarras.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { _txtNombre.Focus(); e.Handled = e.SuppressKeyPress = true; } };
            KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.S) { Guardar(); e.Handled = e.SuppressKeyPress = true; } };
            _cboTipo.SelectedIndexChanged += (s, e) => CambioTipo();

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
            _chkBoton.Checked = _p.BotonVenta;
            _chkVence.Checked = _p.ControlaVencimiento;
            _numMinimo.Value = Math.Min(_p.StockMinimo, _numMinimo.Maximum);
            _lblStock.Text = _p.Id == 0
                ? "El stock se ingresa después de guardar, en Bodega → Entrada de mercadería (F6)."
                : $"Stock actual: {Ui.FormatoCantidad(_p.Stock, _p.EsPeso)} (se modifica con Entrada o Conteo).";

            MostrarPrecio();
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
            MostrarPrecio();
        }

        private void MostrarPrecio()
        {
            _lblPrecio.Text = Clp.Formatear(_precio) + (_cboTipo.SelectedIndex == 1 ? " por kg" : "") + (_afecto ? " (con IVA)" : " (exento de IVA)");
            _btnPacks.Text = _codigos.Count == 0 ? "Cajas o packs" : $"Cajas o packs ({_codigos.Count})";
        }

        /// <summary>Abre la ventana del precio. Al crear, aceptar ahí guarda el producto.</summary>
        private bool PedirPrecio(bool crear)
        {
            using (var f = new PrecioProductoForm(_txtNombre.Text.Trim(), _cboTipo.SelectedIndex == 1, _iva, _costo, _precio, _afecto, crear))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return false;
                _costo = f.Costo;
                _precio = f.Precio;
                _afecto = f.Afecto;
            }
            MostrarPrecio();
            return true;
        }

        private void VerPacks()
        {
            using (var f = new PacksForm(_txtCodigoBarras.Text.Trim(), _codigos))
                if (f.ShowDialog(this) == DialogResult.OK) _codigos = f.Codigos;
            MostrarPrecio();
        }

        private void Guardar()
        {
            if (_p.Id == 0)
            {
                // Lo de esta ventana se revisa antes de pasar al precio
                var codigo = _txtCodigoBarras.Text.Trim();
                if (_txtNombre.Text.Trim().Length == 0) { Ui.Aviso(this, "Ingrese el nombre del producto."); _txtNombre.Focus(); return; }
                Producto otro = null;
                if (codigo.Length > 0 && !Ui.Intentar(this, () => otro = ProductoRepo.BuscarPorCodigo(codigo, out decimal _))) return;
                if (otro != null) { Ui.Aviso(this, $"El código de barras {codigo} ya pertenece a \"{otro.Nombre}\"."); _txtCodigoBarras.Focus(); return; }
                if (!PedirPrecio(true)) return;
            }

            var datos = new Producto
            {
                Id = _p.Id,
                CodigoBarras = _txtCodigoBarras.Text,
                Nombre = _txtNombre.Text,
                CategoriaId = (_cboCategoria.SelectedItem as Opcion)?.Id,
                ProveedorId = (_cboProveedor.SelectedItem as Opcion)?.Id,
                TipoVenta = _cboTipo.SelectedIndex == 1 ? TiposVenta.Peso : TiposVenta.Unidad,
                Costo = _costo,
                PrecioVenta = _precio,
                AfectoIva = _afecto,
                StockMinimo = _numMinimo.Value,
                BotonVenta = _chkBoton.Checked,
                ControlaVencimiento = _chkVence.Checked,
                Activo = _p.Activo,
                Codigos = _codigos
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
