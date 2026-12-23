using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;

namespace Kexi.App
{
    /// <summary>
    /// Precio de un producto. Arriba, una ayuda: con el costo bruto y la ganancia que se quiere, sugiere el precio.
    /// Abajo, el precio total; el neto y el IVA salen solos.
    /// </summary>
    internal class PrecioProductoForm : Ventana
    {
        private static decimal? _ultimoMargen; // el que se usó en el producto anterior
        private readonly TextBox _txtCosto = Ui.TextoPesos(), _txtPrecio = Ui.TextoPesos();
        private readonly TextBox _txtMargen = new TextBox { MaxLength = 7, TextAlign = HorizontalAlignment.Right };
        private readonly CheckBox _chkIva = new CheckBox { Text = "El producto paga IVA", AutoSize = true };
        // De tamaño fijo: si crecieran con el texto, toda la ventana se movería al escribir
        private readonly Label _lblSugerido = new Label { AutoSize = false, Height = 38, Font = Estilo.Seccion, ForeColor = Estilo.Acento, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Label _lblNeto = Monto(), _lblIva = Monto(), _lblGanancia = Monto();
        private readonly BotonKexi _btnUsar = Ui.Boton("Usar este precio", 160);
        private readonly bool _peso;
        private readonly decimal _iva;
        private long _costoNeto, _sugerido;
        private bool _cargando = true;

        public long Costo => _costoNeto;
        public long Precio { get; private set; }
        public bool Afecto => _chkIva.Checked;

        /// <param name="costo">Neto, como se guarda.</param>
        /// <param name="crear">El producto se guarda al aceptar.</param>
        public PrecioProductoForm(string nombre, bool peso, decimal iva, long costo, long precio, bool afecto, bool crear)
        {
            _peso = peso;
            _iva = iva;
            _costoNeto = costo;
            Ui.EstiloDialogo(this, "Precio del producto", 560, 490);
            var porKilo = peso ? " por kilo" : "";

            var t = Ui.Tabla(210);
            Ui.Completo(t, new Label { Text = nombre, Font = Estilo.Seccion, AutoSize = false, Height = 30, AutoEllipsis = true, UseMnemonic = false });
            Ui.Completo(t, _chkIva);

            Ui.Completo(t, Titulo("Sugerir el precio (opcional)"));
            Ui.Campo(t, $"Costo bruto{porKilo} (con IVA):", _txtCosto);
            Ui.Campo(t, "Ganancia que desea (%):", _txtMargen);
            var fila = new TableLayoutPanel { Height = 42, ColumnCount = 2, RowCount = 1 };
            fila.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            fila.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _lblSugerido.Dock = DockStyle.Fill;
            _lblSugerido.Margin = Padding.Empty;
            fila.Controls.Add(_lblSugerido, 0, 0);
            fila.Controls.Add(_btnUsar, 1, 0);
            Ui.Campo(t, "Precio sugerido:", fila);

            Ui.Completo(t, Titulo("Precio de venta"));
            _txtPrecio.Font = Estilo.Fuente(16f, FontStyle.Bold);
            Ui.Campo(t, $"Precio total{porKilo}:", _txtPrecio);
            Ui.Campo(t, "Neto:", _lblNeto);
            Ui.Campo(t, $"IVA ({iva:0.##} %):", _lblIva);
            Ui.Campo(t, "Su ganancia:", _lblGanancia);
            Ui.Completo(t, new Label { AutoSize = true }); // la última fila se estira

            var btnOk = Ui.Boton(crear ? "Guardar (Ctrl+S)" : "Aceptar", 150);
            var btnVolver = Ui.Boton(crear ? "Volver" : "Cancelar");
            btnVolver.DialogResult = DialogResult.Cancel;
            CancelButton = btnVolver;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnOk, btnVolver));

            _chkIva.Checked = afecto;
            if (costo > 0) _txtCosto.Text = Miles(Bruto(costo));
            if (precio > 0) _txtPrecio.Text = Miles(precio);
            if (_ultimoMargen.HasValue && precio == 0) _txtMargen.Text = _ultimoMargen.Value.ToString("0.##", CultureInfo.GetCultureInfo("es-CL"));
            _cargando = false;
            Recalcular();

            _txtMargen.KeyPress += (s, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar) && e.KeyChar != ',' && e.KeyChar != '.') e.Handled = true; };
            _txtCosto.TextChanged += (s, e) => { LeerCosto(); Recalcular(); };
            _chkIva.CheckedChanged += (s, e) => { LeerCosto(); Recalcular(); };
            _txtMargen.TextChanged += (s, e) => Recalcular();
            _txtPrecio.TextChanged += (s, e) => Recalcular();
            foreach (var c in new[] { _txtCosto, _txtPrecio }) c.Leave += (s, e) => { if (Ui.LeerPesos(c.Text, out var v) && c.Text.Trim().Length > 0) Poner(c, Miles(v)); };
            foreach (var c in new[] { _txtCosto, _txtMargen, _txtPrecio }) c.Enter += (s, e) => BeginInvoke((Action)c.SelectAll);
            _btnUsar.Click += (s, e) => Usar();
            btnOk.Click += (s, e) => Aceptar();
            KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.S) { Aceptar(); e.Handled = e.SuppressKeyPress = true; } };

            if (!Sesion.Usuario.Puede(Permisos.Precio)) _txtPrecio.Enabled = _btnUsar.Enabled = false; // el costo sí lo puede anotar
            Shown += (s, e) => _txtCosto.Focus();
        }

        private static Label Titulo(string texto) => new Label { Text = texto, AutoSize = true, Font = Estilo.Negrita, ForeColor = Estilo.Acento, Margin = new Padding(3, 12, 3, 4) };
        private static Label Monto() => new Label { AutoSize = false, Height = 24, TextAlign = ContentAlignment.MiddleRight };
        private static string Miles(long v) => v.ToString("N0", CultureInfo.GetCultureInfo("es-CL"));
        private static long Leer(TextBox t) => Ui.LeerPesos(t.Text, out var v) ? v : 0;

        private long Bruto(long neto) => Afecto ? (long)Math.Round(neto * (1 + _iva / 100m), MidpointRounding.AwayFromZero) : neto;

        private long Neto(long bruto)
        {
            if (!Afecto) return bruto;
            Clp.DesglosarIva(bruto, _iva, out var neto, out _);
            return neto;
        }

        private void Poner(TextBox t, string texto)
        {
            _cargando = true; // es el mismo número con puntos: no hay nada que calcular
            t.Text = texto;
            _cargando = false;
        }

        /// <summary>Solo cuando el usuario lo cambia: así, abrir y aceptar no mueve el costo guardado ni en un peso.</summary>
        private void LeerCosto()
        {
            if (!_cargando) _costoNeto = Neto(Leer(_txtCosto));
        }

        private void Recalcular()
        {
            if (_cargando) return;
            long bruto = Leer(_txtCosto), precio = Leer(_txtPrecio);
            bool hayMargen = Ui.LeerDecimal(_txtMargen.Text, out var margen);
            _sugerido = bruto > 0 && hayMargen && margen <= 10000 ? Clp.SugerirPrecio(bruto, margen) : 0;
            _lblSugerido.Text = _sugerido > 0 ? Clp.Formatear(_sugerido) : "—";
            _btnUsar.Enabled = _sugerido > 0 && _sugerido != precio && Sesion.Usuario.Puede(Permisos.Precio);

            long neto = Neto(precio), ganancia = neto - _costoNeto;
            _lblNeto.Text = Clp.Formatear(neto);
            _lblIva.Text = Clp.Formatear(precio - neto);
            _lblGanancia.Text = precio == 0 || _costoNeto == 0 ? "—" : $"{Clp.Formatear(ganancia)}  ({(ganancia * 100m / _costoNeto).ToString("0.#", CultureInfo.GetCultureInfo("es-CL"))} %)" + (_peso ? " por kilo" : "");
            _lblGanancia.ForeColor = precio > 0 && ganancia < 0 ? Estilo.Error : Estilo.Texto;
        }

        private void Usar()
        {
            if (_sugerido == 0) return;
            _txtPrecio.Text = Miles(_sugerido);
            _txtPrecio.Focus();
        }

        private void Aceptar()
        {
            if (_txtPrecio.Text.Trim().Length > 0 && !Ui.LeerPesos(_txtPrecio.Text, out _)) { Ui.Aviso(this, "El precio no es un número válido."); _txtPrecio.Focus(); return; }
            if (_txtCosto.Text.Trim().Length > 0 && !Ui.LeerPesos(_txtCosto.Text, out _)) { Ui.Aviso(this, "El costo no es un número válido."); _txtCosto.Focus(); return; }
            Precio = Leer(_txtPrecio);
            if (Ui.LeerDecimal(_txtMargen.Text, out var margen)) _ultimoMargen = margen;
            DialogResult = DialogResult.OK;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            // Enter avanza: costo → ganancia → pone el precio sugerido → guardar
            if (tecla == Keys.Enter)
            {
                if (_txtCosto.Focused) { _txtMargen.Focus(); return true; }
                if (_txtMargen.Focused) { if (_btnUsar.Enabled) Usar(); else _txtPrecio.Focus(); return true; }
                if (_txtPrecio.Focused) { Aceptar(); return true; }
            }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    /// <summary>Otros códigos de un producto: el de la caja o el pack, que descuentan varias unidades.</summary>
    internal class PacksForm : Ventana
    {
        private readonly TextBox _txtEscanear = Ui.Texto(30);
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly string _principal;

        public List<ProductoCodigo> Codigos { get; private set; }

        public PacksForm(string principal, List<ProductoCodigo> codigos)
        {
            _principal = principal;
            Ui.EstiloDialogo(this, "Cajas o packs del producto", 720, 440);
            var arriba = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, WrapContents = false, Padding = new Padding(12, 6, 12, 0) };
            _txtEscanear.Width = 260;
            _txtEscanear.Margin = new Padding(3, 7, 3, 3);
            var btnAgregar = Ui.Boton("Agregar", 100);
            var btnQuitar = Ui.Boton("Quitar seleccionado", 170);
            arriba.Controls.AddRange(new Control[] { _txtEscanear, btnAgregar, btnQuitar });

            _grilla.ReadOnly = false;
            _grilla.SelectionMode = DataGridViewSelectionMode.CellSelect;
            foreach (var (titulo, peso, maximo, derecha) in new[] { ("Código de barras", 160f, 30, false), ("Descuenta", 110f, 15, true), ("Precio pack", 110f, 15, true), ("Descripción", 150f, 60, false) })
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, MaxInputLength = maximo };
                if (derecha) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                _grilla.Columns.Add(c);
            }
            foreach (var c in codigos)
                _grilla.Rows.Add(c.CodigoBarras, c.Factor.ToString("0.###", CultureInfo.InvariantCulture), c.PrecioPack.HasValue ? c.PrecioPack.Value.ToString() : "", c.Descripcion);

            var btnOk = Ui.Boton("Aceptar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            CancelButton = btnCancelar;
            Controls.Add(_grilla);
            Controls.Add(arriba);
            Controls.Add(new Label
            {
                Dock = DockStyle.Top, Height = 46, ForeColor = Estilo.TextoSuave, Padding = new Padding(14, 8, 14, 0),
                Text = "Ejemplo: el código de la caja de 6 descuenta 6 unidades, con su precio si lo tiene. Escanee o escriba el código y presione Enter."
            });
            Controls.Add(Ui.BarraBotones(btnOk, btnCancelar));

            btnOk.Click += (s, e) => Aceptar();
            btnAgregar.Click += (s, e) => Agregar();
            btnQuitar.Click += (s, e) => { if (_grilla.CurrentRow != null) _grilla.Rows.Remove(_grilla.CurrentRow); };
            _txtEscanear.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { Agregar(); e.Handled = e.SuppressKeyPress = true; } };
            if (!Sesion.Usuario.Puede(Permisos.Precio)) { _grilla.ReadOnly = true; btnAgregar.Enabled = btnQuitar.Enabled = btnOk.Enabled = _txtEscanear.Enabled = false; }
            Shown += (s, e) => _txtEscanear.Focus();
        }

        private void Agregar()
        {
            var codigo = _txtEscanear.Text.Trim();
            if (codigo.Length == 0) return;
            var problema = codigo == _principal ? "Ese ya es el código de barras principal del producto."
                : _grilla.Rows.Cast<DataGridViewRow>().Any(r => string.Equals(r.Cells[0].Value as string, codigo, StringComparison.Ordinal)) ? "Ese código ya está en la lista." : null;
            if (problema != null) { Ui.Aviso(this, problema); _txtEscanear.SelectAll(); return; }
            _grilla.Rows.Add(codigo, "1", "", "");
            _txtEscanear.Clear();
            _txtEscanear.Focus();
        }

        private void Aceptar()
        {
            _grilla.EndEdit();
            var codigos = new List<ProductoCodigo>();
            foreach (DataGridViewRow r in _grilla.Rows)
            {
                var cb = (r.Cells[0].Value as string ?? "").Trim();
                var factorTxt = r.Cells[1].Value as string;
                var packTxt = new string((r.Cells[2].Value as string ?? "").Where(char.IsDigit).ToArray());
                if (cb.Length == 0 && string.IsNullOrWhiteSpace(factorTxt) && packTxt.Length == 0) continue;
                if (!Ui.LeerDecimal(string.IsNullOrWhiteSpace(factorTxt) ? "1" : factorTxt, out var factor)) { Ui.Aviso(this, $"La cantidad del código {cb} no es un número válido."); return; }
                codigos.Add(new ProductoCodigo
                {
                    CodigoBarras = cb, Factor = factor, Descripcion = r.Cells[3].Value as string,
                    PrecioPack = packTxt.Length > 0 && long.TryParse(packTxt, out var pack) ? pack : (long?)null
                });
            }
            Codigos = codigos;
            DialogResult = DialogResult.OK;
        }
    }
}
