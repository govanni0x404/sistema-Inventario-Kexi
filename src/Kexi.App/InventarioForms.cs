using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    internal enum ModoInventario { Entrada, Salida, Conteo, Traslado }

    // ======================= ENTRADA / SALIDA / CONTEO =======================
    /// <summary>
    /// Registra movimientos de stock. Con el lector: cada escaneo suma 1 (o las unidades del pack).
    /// Enter dentro de la grilla vuelve al recuadro de escaneo.
    /// </summary>
    internal class InventarioForm : Ventana
    {
        private const int ColStock = 2, ColCantidad = 3, ColUltima = 4, ColVence = 5; // última: costo (entrada) o diferencia (conteo)

        private readonly ModoInventario _modo;
        private readonly ComboBox _cboTipo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _cboProveedor = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox _txtNumero = Ui.Texto(30);
        private readonly TextBox _txtObservacion = Ui.Texto(300);
        private readonly TextBox _txtEscanear = new TextBox { MaxLength = 150, Width = 340 };
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly Label _lblResumen = new Label { AutoSize = true, Font = Estilo.Negrita, Margin = new Padding(3, 8, 20, 3) };
        private readonly CheckBox _chkCosto = new CheckBox { Text = "Guardar como nuevo costo del producto", AutoSize = true, Checked = true, Margin = new Padding(3, 7, 3, 3) };
        private readonly ComboBox _cboBodega = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _cboDestino = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private bool _guardado;
        private readonly Pedido _pedido;
        private int? BodegaId => (_cboBodega.SelectedItem as Bodega)?.Id;

        /// <param name="pedido">Entrada: el pedido que llegó; deja listo lo que falta por recibir.</param>
        public InventarioForm(ModoInventario modo, Pedido pedido = null)
        {
            _modo = modo;
            _pedido = pedido;
            Text = pedido != null ? $"Recibir el pedido N° {pedido.Numero} de {pedido.ProveedorNombre}" : modo == ModoInventario.Entrada ? "Entrada de mercadería" : modo == ModoInventario.Salida ? "Salida o merma" : modo == ModoInventario.Traslado ? "Traslado entre bodegas" : "Conteo y ajuste de stock";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(960, 680);
            MinimumSize = new Size(760, 520);
            ShowInTaskbar = false;
            KeyPreview = true;
            BackColor = Estilo.Fondo;

            var t = Ui.Tabla(130);
            t.Dock = DockStyle.Top;
            t.AutoSize = true;
            t.AutoScroll = false;
            CargarBodegas();
            if (modo == ModoInventario.Traslado)
            {
                Ui.Campo(t, "Sale de:", _cboBodega);
                Ui.Campo(t, "Llega a:", _cboDestino);
            }
            else if (_cboBodega.Items.Count > 1) Ui.Campo(t, "Bodega:", _cboBodega);
            if (modo == ModoInventario.Entrada || modo == ModoInventario.Salida)
            {
                Ui.Campo(t, "Motivo:", _cboTipo);
                Ui.Campo(t, "Proveedor:", _cboProveedor);
                Ui.Campo(t, "N° factura o guía:", _txtNumero);
            }
            else if (modo == ModoInventario.Conteo)
            {
                Ui.Completo(t, new Label
                {
                    Text = "Cuente lo que hay en el local y anote la cantidad real. Kexi calcula la diferencia y corrige el stock.",
                    ForeColor = Estilo.TextoSuave, AutoSize = true, Margin = new Padding(3, 3, 3, 6)
                });
            }
            Ui.Campo(t, "Observación:", _txtObservacion);

            var filaEscaneo = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(16, 4, 16, 4), WrapContents = false };
            var btnBuscar = Ui.Boton("Buscar (F4)");
            var btnQuitar = Ui.Boton("Quitar producto", 140);
            filaEscaneo.Controls.Add(new Label { Text = "Escanear o buscar:", AutoSize = true, Margin = new Padding(3, 9, 3, 3) });
            _txtEscanear.Margin = new Padding(3, 6, 3, 3);
            filaEscaneo.Controls.AddRange(new Control[] { _txtEscanear, btnBuscar, btnQuitar });

            CrearColumnas();

            var filaResumen = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(16, 2, 16, 2), WrapContents = false };
            filaResumen.Controls.Add(_lblResumen);
            if (modo == ModoInventario.Entrada) filaResumen.Controls.Add(_chkCosto);

            var btnGuardar = Ui.Boton("Registrar (Ctrl+S)", 160);
            var btnCerrar = Ui.Boton("Cancelar (Esc)", 140);
            var centro = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 16, 0) };
            centro.Controls.Add(_grilla);
            Controls.Add(centro);
            Controls.Add(filaEscaneo);
            Controls.Add(t);
            Controls.Add(filaResumen);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCerrar));

            btnGuardar.Click += (s, e) => Guardar();
            btnCerrar.Click += (s, e) => Close();
            btnBuscar.Click += (s, e) => BuscarEnLista(_txtEscanear.Text);
            btnQuitar.Click += (s, e) =>
            {
                if (_grilla.CurrentRow != null) _grilla.Rows.Remove(_grilla.CurrentRow);
                Resumir();
                _txtEscanear.Focus();
            };
            _cboTipo.SelectedIndexChanged += (s, e) => CambioTipo();
            _cboBodega.SelectedIndexChanged += (s, e) => CambioBodega();
            _grilla.CellEndEdit += (s, e) => CeldaEditada(e.RowIndex, e.ColumnIndex);
            FormClosing += (s, e) =>
            {
                if (!_guardado && _grilla.Rows.Count > 0 && !Ui.Confirmar(this, "Hay productos sin registrar. ¿Salir y perder la lista?")) e.Cancel = true;
            };

            CargarListas();
            if (pedido != null) CargarPedido();
            Resumir();
            Shown += (s, e) => _txtEscanear.Focus();
        }

        private void CargarPedido()
        {
            _cboTipo.SelectedItem = _cboTipo.Items.Cast<TipoInventario>().FirstOrDefault(x => x.Codigo == TipoInventario.Compra);
            var proveedor = _cboProveedor.Items.Cast<Opcion>().FirstOrDefault(o => o.Id == _pedido.ProveedorId);
            if (proveedor == null) _cboProveedor.Items.Add(proveedor = new Opcion(_pedido.ProveedorId, _pedido.ProveedorNombre)); // lo desactivaron después de pedirle
            _cboProveedor.SelectedItem = proveedor;
            _cboTipo.Enabled = _cboProveedor.Enabled = false;
            Ui.Intentar(this, () =>
            {
                foreach (var l in _pedido.Lineas.Where(l => l.PorLlegar > 0))
                {
                    var fila = Fila(ProductoRepo.Obtener(l.ProductoId, BodegaId));
                    fila.Cells[ColCantidad].Value = l.PorLlegar.ToString("0.###");
                    if (l.CostoUnitario.HasValue) fila.Cells[ColUltima].Value = l.CostoUnitario.ToString();
                }
            });
        }

        private DataGridViewRow Fila(Producto p)
        {
            var fila = _grilla.Rows[_grilla.Rows.Add(p.CodigoBarras, p.Nombre, Ui.FormatoCantidad(p.Stock, p.EsPeso), "")];
            fila.Tag = p;
            if (_modo != ModoInventario.Entrada) return fila;
            fila.Cells[ColUltima].Value = p.Costo.ToString();
            if (p.ControlaVencimiento) _grilla.Columns[ColVence].Visible = true;
            else
            {
                fila.Cells[ColVence].ReadOnly = true;
                fila.Cells[ColVence].Style.BackColor = Estilo.Superficie;
            }
            return fila;
        }

        private void CargarBodegas()
        {
            Ui.Intentar(this, () =>
            {
                int mia = BodegaRepo.DeEsteEquipo().Id;
                foreach (var b in BodegaRepo.Listar())
                {
                    _cboBodega.Items.Add(b);
                    _cboDestino.Items.Add(b);
                    if (b.Id == mia) _cboBodega.SelectedItem = b;
                    else if (_cboDestino.SelectedIndex < 0) _cboDestino.SelectedItem = b;
                }
            });
        }

        /// <summary>El stock que se muestra es el de la bodega elegida: se vuelve a leer.</summary>
        private void CambioBodega()
        {
            _grilla.EndEdit();
            Ui.Intentar(this, () =>
            {
                foreach (DataGridViewRow f in _grilla.Rows)
                {
                    var p = ProductoRepo.Obtener(((Producto)f.Tag).Id, BodegaId);
                    f.Tag = p;
                    f.Cells[ColStock].Value = Ui.FormatoCantidad(p.Stock, p.EsPeso);
                    CeldaEditada(f.Index, ColCantidad);
                }
            });
        }

        private void CrearColumnas()
        {
            _grilla.ReadOnly = false;
            _grilla.SelectionMode = DataGridViewSelectionMode.CellSelect;
            _grilla.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            _grilla.AlternatingRowsDefaultCellStyle.BackColor = Color.Empty; // que se vea el amarillo en todas las filas
            Columna("Código de barras", 110, false, false);
            Columna("Producto", 260, false, false);
            Columna("Stock actual", 80, true, false);
            Columna(_modo == ModoInventario.Conteo ? "Contado" : "Cantidad", 80, true, true);
            if (_modo == ModoInventario.Entrada) { Columna("Costo neto", 90, true, true); Columna("Vence", 85, true, true); _grilla.Columns[ColVence].Visible = false; }
            if (_modo == ModoInventario.Conteo) Columna("Diferencia", 80, true, false);
        }

        private void Columna(string titulo, float peso, bool derecha, bool editable)
        {
            var c = new DataGridViewTextBoxColumn
            {
                HeaderText = titulo, FillWeight = peso, ReadOnly = !editable, SortMode = DataGridViewColumnSortMode.NotSortable, MaxInputLength = 20
            };
            if (derecha) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            if (editable) c.DefaultCellStyle.BackColor = Estilo.Editable; // amarillo suave = se puede escribir
            _grilla.Columns.Add(c);
        }

        private void CargarListas()
        {
            Ui.Intentar(this, () =>
            {
                if (_modo == ModoInventario.Traslado) return;
                foreach (var tipo in InventarioRepo.Tipos(_modo == ModoInventario.Entrada ? 1 : _modo == ModoInventario.Salida ? -1 : 0))
                    _cboTipo.Items.Add(tipo);
                _cboProveedor.Items.Add(new Opcion(null, "(Sin proveedor)"));
                foreach (var p in ProveedorRepo.Listar()) _cboProveedor.Items.Add(new Opcion(p.Id, p.Nombre));
                _cboProveedor.SelectedIndex = 0;
                if (_cboTipo.Items.Count > 0 && _modo != ModoInventario.Salida) _cboTipo.SelectedIndex = 0; // en una salida se elige a conciencia: va al reporte de mermas
            });
        }

        private void CambioTipo()
        {
            bool usa = (_cboTipo.SelectedItem as TipoInventario)?.UsaProveedor == true;
            _cboProveedor.Enabled = _txtNumero.Enabled = usa;
            if (!usa)
            {
                if (_cboProveedor.Items.Count > 0) _cboProveedor.SelectedIndex = 0;
                _txtNumero.Clear();
            }
        }

        // Atajos. Se usa ProcessCmdKey porque la grilla se queda con Enter mientras se edita una celda.
        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            switch (tecla)
            {
                case Keys.Control | Keys.S: Guardar(); return true;
                case Keys.F4: BuscarEnLista(_txtEscanear.Text); return true;
                case Keys.Enter when _txtEscanear.Focused: AgregarDesdeTexto(); return true;
                case Keys.Enter when _grilla.ContainsFocus:
                    _grilla.EndEdit();
                    _txtEscanear.Focus();
                    return true;
                case Keys.Escape when !_grilla.IsCurrentCellInEditMode: Close(); return true;
            }
            return base.ProcessCmdKey(ref msg, tecla);
        }

        private void AgregarDesdeTexto()
        {
            var texto = _txtEscanear.Text.Trim();
            if (texto.Length == 0) return;
            Producto p = null;
            decimal factor = 1;
            if (!Ui.Intentar(this, () => p = ProductoRepo.BuscarPorCodigo(texto, out factor, BodegaId))) return;
            if (p != null) Agregar(p, factor);
            else BuscarEnLista(texto);
        }

        private void BuscarEnLista(string texto)
        {
            using (var f = new SelectorProductoForm(texto, BodegaId))
                if (f.ShowDialog(this) == DialogResult.OK) Agregar(f.Elegido, null);
                else { _txtEscanear.Focus(); _txtEscanear.SelectAll(); }
        }

        /// <param name="factor">Unidades del código escaneado, o null si se eligió de la lista (hay que escribir la cantidad).</param>
        private void Agregar(Producto p, decimal? factor)
        {
            _txtEscanear.Clear();
            var fila = _grilla.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => ((Producto)r.Tag).Id == p.Id);
            if (fila == null) fila = Fila(p);

            if (factor.HasValue && !p.EsPeso)
            {
                Ui.LeerDecimal(fila.Cells[ColCantidad].Value as string, out var actual);
                fila.Cells[ColCantidad].Value = (actual + factor.Value).ToString("0.###");
                _grilla.CurrentCell = fila.Cells[ColCantidad];
                CeldaEditada(fila.Index, ColCantidad);
                _txtEscanear.Focus();
            }
            else
            {
                // A granel o elegido de la lista: escribir la cantidad directamente
                _grilla.CurrentCell = fila.Cells[ColCantidad];
                _grilla.Focus();
                _grilla.BeginEdit(true);
                Resumir();
            }
        }

        private void CeldaEditada(int filaIdx, int col)
        {
            if (filaIdx < 0 || filaIdx >= _grilla.Rows.Count) return;
            var fila = _grilla.Rows[filaIdx];
            var p = (Producto)fila.Tag;
            fila.Cells[col].ErrorText = "";
            var error = col == ColCantidad ? ErrorCantidad(fila, p, out _)
                : col == ColUltima && _modo == ModoInventario.Entrada ? ErrorCosto(fila, out _) : col == ColVence ? ErrorVence(fila, out _) : null;
            if (error != null) fila.Cells[col].ErrorText = error;

            if (_modo == ModoInventario.Conteo && col == ColCantidad)
            {
                var celda = fila.Cells[ColUltima];
                if (error == null && ErrorCantidad(fila, p, out var contado) == null)
                {
                    var dif = contado - p.Stock;
                    celda.Value = (dif > 0 ? "+" : "") + Ui.FormatoCantidad(dif, p.EsPeso);
                    celda.Style.ForeColor = dif < 0 ? Estilo.Error : dif > 0 ? Estilo.Ok : Estilo.TextoSuave;
                }
                else celda.Value = "";
            }
            Resumir();
        }

        private string ErrorCantidad(DataGridViewRow fila, Producto p, out decimal cantidad)
        {
            var texto = fila.Cells[ColCantidad].Value?.ToString();
            if (!Ui.LeerDecimal(texto, out cantidad)) return "Ingrese la cantidad";
            if (cantidad == 0 && _modo != ModoInventario.Conteo) return "La cantidad debe ser mayor que 0";
            if (cantidad > InventarioRepo.CantidadMaxima) return "La cantidad es demasiado grande (¿se escaneó un código aquí?)";
            if (_modo == ModoInventario.Traslado && cantidad > p.Stock) return $"En esa bodega solo quedan {Ui.FormatoCantidad(p.Stock, p.EsPeso)}";
            if (!p.EsPeso && cantidad != Math.Floor(cantidad)) return "Se vende por unidad: use un número entero";
            return null;
        }

        private static string ErrorCosto(DataGridViewRow fila, out long costo)
        {
            costo = 0;
            var texto = fila.Cells[ColUltima].Value?.ToString();
            if (string.IsNullOrWhiteSpace(texto)) return null;
            return Ui.LeerPesos(texto, out costo) && costo <= 999_999_999 ? null : "El costo debe ser un monto en pesos, sin decimales";
        }

        private static string ErrorVence(DataGridViewRow fila, out DateTime? vence)
        {
            vence = null;
            var texto = fila.Cells[ColVence].Value?.ToString();
            if (string.IsNullOrWhiteSpace(texto)) return null;
            if (!Fechas.Leer(texto, out var f)) return "Escriba la fecha como día-mes-año (ejemplo: 25-12-2026)";
            if (f < DateTime.Today) return "Esa fecha ya pasó";
            if (f > DateTime.Today.AddYears(20)) return "Esa fecha es demasiado lejana";
            vence = f;
            fila.Cells[ColVence].Value = f.ToString("dd-MM-yyyy");
            return null;
        }

        private void Resumir()
        {
            decimal total = 0;
            foreach (DataGridViewRow f in _grilla.Rows)
                if (_modo == ModoInventario.Entrada && ErrorCantidad(f, (Producto)f.Tag, out var c) == null && ErrorCosto(f, out var costo) == null)
                    total += c * costo;
            _lblResumen.Text = $"{_grilla.Rows.Count} producto(s)" +
                (_modo == ModoInventario.Entrada ? $"  ·  Total neto: {Clp.Formatear((long)Math.Round(total, MidpointRounding.AwayFromZero))}" : "");
        }

        /// <summary>Arma el documento con lo escrito; devuelve null (y marca la celda) si hay un dato malo.</summary>
        private DocumentoInventario ArmarDocumento()
        {
            _grilla.EndEdit();
            var doc = new DocumentoInventario
            {
                Tipo = (_cboTipo.SelectedItem as TipoInventario)?.Codigo,
                BodegaId = BodegaId,
                ProveedorId = (_cboProveedor.SelectedItem as Opcion)?.Id,
                NumeroDocumento = _txtNumero.Text,
                Observacion = _txtObservacion.Text,
                PedidoId = _pedido?.Id,
                ActualizarCosto = _modo == ModoInventario.Entrada && _chkCosto.Checked
            };
            foreach (DataGridViewRow f in _grilla.Rows)
            {
                var p = (Producto)f.Tag;
                long costo = 0;
                int col = ColCantidad;
                var error = ErrorCantidad(f, p, out var cantidad);
                if (error == null && _modo == ModoInventario.Entrada) { error = ErrorCosto(f, out costo); col = ColUltima; }
                DateTime? vence = null;
                if (error == null && _modo == ModoInventario.Entrada) { error = ErrorVence(f, out vence); if (error != null) col = ColVence; }
                if (error != null)
                {
                    _grilla.CurrentCell = f.Cells[col];
                    Ui.Aviso(this, $"{p.Nombre}:\n{error}.");
                    _grilla.Focus();
                    return null;
                }
                doc.Lineas.Add(new LineaInventario
                {
                    ProductoId = p.Id, Cantidad = cantidad, Vence = vence,
                    CostoUnitario = _modo == ModoInventario.Entrada && costo > 0 ? costo : (long?)null
                });
            }
            return doc;
        }

        private void Guardar()
        {
            var doc = ArmarDocumento();
            if (doc == null) return;
            if (_modo == ModoInventario.Salida && doc.Tipo == null) { Ui.Aviso(this, "Elija el motivo de la salida."); _cboTipo.Focus(); _cboTipo.DroppedDown = true; return; }
            if (doc.Lineas.Count == 0) { Ui.Aviso(this, "Agregue al menos un producto."); _txtEscanear.Focus(); return; }
            var sinFecha = _modo != ModoInventario.Entrada ? new List<string>() : _grilla.Rows.Cast<DataGridViewRow>().Select(f => (Producto)f.Tag).Where(p => p.ControlaVencimiento && doc.Lineas.First(l => l.ProductoId == p.Id).Vence == null).Select(p => p.Nombre).ToList();
            var accion = _modo == ModoInventario.Entrada ? "la entrada" : _modo == ModoInventario.Salida ? "la salida" : _modo == ModoInventario.Traslado ? "el traslado" : "el conteo";
            if (!Ui.Confirmar(this, $"¿Registrar {accion} de {doc.Lineas.Count} producto(s)?\n\nEl stock se actualiza de inmediato." + (sinFecha.Count == 0 ? "" : "\n\nSin fecha de vencimiento: " + string.Join(", ", sinFecha.Take(3)) + (sinFecha.Count > 3 ? $" y {sinFecha.Count - 3} más" : "") + "."))) return;
            if (!Ui.Intentar(this, () =>
            {
                if (_modo != ModoInventario.Traslado) InventarioRepo.Registrar(doc, Sesion.Usuario.Id);
                else BodegaRepo.Trasladar(BodegaId ?? 0, (_cboDestino.SelectedItem as Bodega)?.Id ?? 0, doc.Lineas, doc.Observacion, Sesion.Usuario.Id);
            })) return;
            _guardado = true;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    // ======================= ELEGIR UN PRODUCTO =======================
    internal class SelectorProductoForm : Ventana
    {
        private readonly TextBox _txt = new TextBox { MaxLength = 150, Dock = DockStyle.Top };
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly Timer _timer = new Timer { Interval = 250 };
        private List<Producto> _items = new List<Producto>();

        public Producto Elegido { get; private set; }

        private readonly int? _bodegaId;
        private readonly bool _verPrecio;
        private readonly ListaPrecios _lista;

        /// <param name="bodegaId">Muestra el stock de esa bodega; null = el de todas.</param>
        public SelectorProductoForm(string texto, int? bodegaId = null, bool verStock = true, bool verPrecio = false, ListaPrecios lista = null)
        {
            _bodegaId = bodegaId;
            _verPrecio = verPrecio;
            _lista = lista;
            Ui.EstiloDialogo(this, "Elegir producto (Enter = elegir, Esc = cancelar)", 720, 460);
            _txt.Text = texto;
            foreach (var (titulo, peso) in new[] { ("Código de barras", 110f), ("Nombre", 280f), ("Stock", 80f), ("Precio", 80f) })
                _grilla.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable });
            _grilla.Columns[2].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            _grilla.Columns[3].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            _grilla.Columns[2].Visible = verStock;
            _grilla.Columns[3].Visible = verPrecio;

            var arriba = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(10) };
            arriba.Controls.Add(_txt);
            Controls.Add(_grilla);
            Controls.Add(arriba);

            _timer.Tick += (s, e) => Buscar();
            _txt.TextChanged += (s, e) => { _timer.Stop(); _timer.Start(); };
            _grilla.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) Elegir(); };
            Load += (s, e) => Buscar();
            Shown += (s, e) => { _txt.Focus(); _txt.SelectAll(); };
            FormClosed += (s, e) => _timer.Dispose();
        }

        private void Buscar()
        {
            _timer.Stop();
            if (!Ui.Intentar(this, () => { _items = ProductoRepo.Buscar(_txt.Text, max: 100, bodegaId: _bodegaId); if (_verPrecio) PrecioRepo.Cargar(_items, _lista?.Id); })) return;
            _grilla.Rows.Clear();
            foreach (var p in _items) _grilla.Rows.Add(p.CodigoBarras, p.Nombre, Ui.FormatoCantidad(p.Stock, p.EsPeso), _verPrecio ? Clp.Formatear(Precios.Calcular(p, null, _lista)) : "");
        }

        private void Elegir()
        {
            if (_timer.Enabled) Buscar();
            var fila = _grilla.CurrentRow;
            if (fila == null || fila.Index >= _items.Count) return;
            Elegido = _items[fila.Index];
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Enter) { Elegir(); return true; }
            if (tecla == Keys.Escape) { Close(); return true; }
            if ((tecla == Keys.Down || tecla == Keys.Up) && _txt.Focused && _grilla.CurrentRow != null)
            {
                int i = _grilla.CurrentRow.Index + (tecla == Keys.Down ? 1 : -1);
                if (i >= 0 && i < _grilla.Rows.Count) _grilla.CurrentCell = _grilla.Rows[i].Cells[0];
                return true;
            }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    // ======================= HISTORIAL (KARDEX) =======================
    internal class KardexForm : Ventana
    {
        private readonly Label _lblProducto = new Label { AutoSize = true, Font = Estilo.Negrita, Margin = new Padding(12, 9, 3, 3) };
        private readonly DataGridView _grilla = Ui.Grilla();
        private const int Maximo = 500;
        private readonly ComboBox _cboBodega = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Margin = new Padding(12, 6, 3, 3) };
        private Producto _producto;

        public KardexForm(Producto p)
        {
            Text = "Historial de movimientos (kardex)";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1100, 640);
            MinimumSize = new Size(800, 400);
            ShowInTaskbar = false;
            BackColor = Estilo.Fondo;

            var arriba = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(10, 5, 10, 5), WrapContents = false };
            var btnElegir = Ui.Boton("Elegir producto (F4)", 170);
            arriba.Controls.Add(btnElegir);
            _cboBodega.Items.Add(new Opcion(null, "Todas las bodegas"));
            Ui.Intentar(this, () => { foreach (var b in BodegaRepo.Listar()) _cboBodega.Items.Add(new Opcion(b.Id, b.Nombre)); });
            _cboBodega.SelectedIndex = 0;
            _cboBodega.SelectedIndexChanged += (s, e) => { if (_producto != null) Mostrar(_producto); };
            bool varias = _cboBodega.Items.Count > 2;
            if (varias) arriba.Controls.Add(_cboBodega);
            arriba.Controls.Add(_lblProducto);
            btnElegir.Click += (s, e) => Elegir();

            foreach (var (titulo, peso, derecha) in new[]
            {
                ("Fecha", 110f, false), ("Movimiento", 150f, false), ("Documento", 80f, false), ("Entra", 70f, true), ("Sale", 70f, true),
                ("Saldo", 75f, true), ("Costo neto", 75f, true), ("Usuario", 100f, false), ("Detalle", 150f, false), ("Bodega", 130f, false)
            })
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable };
                if (derecha) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                _grilla.Columns.Add(c);
            }
            _grilla.ColumnHeadersHeight = Estilo.Px(44); // caben títulos de dos líneas
            _grilla.Columns[3].DefaultCellStyle.ForeColor = Estilo.Ok;
            _grilla.Columns[4].DefaultCellStyle.ForeColor = Estilo.Error;
            _grilla.Columns[5].DefaultCellStyle.Font = Estilo.Negrita;
            _grilla.Columns[9].Visible = varias;

            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            btnCerrar.Click += (s, e) => Close();
            Controls.Add(_grilla);
            Controls.Add(arriba);
            Controls.Add(Ui.BarraBotones(btnCerrar));

            _lblProducto.Text = "Elija un producto para ver su historial.";
            if (p != null) Mostrar(p);
            else Shown += (s, e) => Elegir();
        }

        private void Elegir()
        {
            using (var f = new SelectorProductoForm(""))
                if (f.ShowDialog(this) == DialogResult.OK) Mostrar(f.Elegido);
        }

        private void Mostrar(Producto p)
        {
            List<MovimientoKardex> movs = null;
            var bodega = (_cboBodega.SelectedItem as Opcion)?.Id;
            if (!Ui.Intentar(this, () => { movs = InventarioRepo.Kardex(p.Id, Maximo, bodega); p = ProductoRepo.Obtener(p.Id, bodega) ?? p; })) return;
            _producto = p;
            _lblProducto.Text = $"{p.Nombre}  ·  Stock actual: {Ui.FormatoCantidad(p.Stock, p.EsPeso)}" +
                (movs.Count == 0 ? "  ·  Sin movimientos todavía" : movs.Count == Maximo ? $"  ·  Últimos {Maximo} movimientos" : "");
            _grilla.Rows.Clear();
            foreach (var m in movs)
                _grilla.Rows.Add(m.Fecha.ToString("dd-MM-yyyy HH:mm"), m.Movimiento, m.Documento,
                    m.Cantidad > 0 ? Ui.FormatoCantidad(m.Cantidad, p.EsPeso) : "",
                    m.Cantidad < 0 ? Ui.FormatoCantidad(-m.Cantidad, p.EsPeso) : "",
                    Ui.FormatoCantidad(m.Saldo, p.EsPeso),
                    m.CostoUnitario.HasValue ? Clp.Formatear(m.CostoUnitario.Value) : "",
                    m.UsuarioNombre, string.Join(" · ", new[] { m.ProveedorNombre, m.Observacion }.Where(x => !string.IsNullOrEmpty(x))), m.BodegaNombre);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Escape) { Close(); return true; }
            if (tecla == Keys.F4) { Elegir(); return true; }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }
}
