using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    // ======================= TOMAS DE INVENTARIO =======================
    internal class TomasForm : Ventana
    {
        private readonly DataGridView _grilla = Ui.Grilla();
        private List<Toma> _tomas = new List<Toma>();

        public TomasForm()
        {
            Text = "Tomas de inventario";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(960, 560);
            MinimumSize = new Size(760, 400);
            ShowInTaskbar = false;
            foreach (var (titulo, peso) in new[] { ("N°", 40f), ("Empezó", 105f), ("Bodega", 130f), ("Categoría", 110f), ("Quién", 110f), ("Contados", 65f), ("Estado", 220f), ("Observación", 120f) })
                _grilla.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable });

            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            var btnAbrir = Ui.Boton("Continuar o ver (Enter)", 190);
            var btnNueva = Ui.Boton("Nueva toma (Ins)", 150);
            btnNueva.Visible = Sesion.Usuario.Puede(Permisos.Ajuste);
            btnCerrar.Click += (s, e) => Close();
            btnAbrir.Click += (s, e) => AbrirToma();
            btnNueva.Click += (s, e) => Nueva();
            _grilla.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) AbrirToma(); };
            Controls.Add(_grilla);
            Controls.Add(new Label
            {
                Dock = DockStyle.Top, Height = 48, Padding = new Padding(12, 6, 12, 0), ForeColor = Estilo.TextoSuave,
                Text = "Sirve para contar toda una bodega con calma: varias personas pueden contar a la vez, desde distintos equipos, y seguir otro día."
            });
            Controls.Add(Ui.BarraBotones(btnCerrar, btnAbrir, btnNueva));
            Load += (s, e) => Cargar();
            Shown += (s, e) => _grilla.Focus();
        }

        private void Cargar()
        {
            if (!Ui.Intentar(this, () => _tomas = TomaRepo.Listar())) return;
            _grilla.Rows.Clear();
            foreach (var t in _tomas)
            {
                int i = _grilla.Rows.Add(t.Id, t.Fecha.ToString("dd-MM-yyyy HH:mm"), t.BodegaNombre, t.CategoriaNombre ?? "Todas", t.UsuarioNombre, t.Contados, t.Estado, t.Observacion);
                if (!t.Cerrada) _grilla.Rows[i].Cells[6].Style.ForeColor = Estilo.Ok;
            }
        }

        private void Nueva()
        {
            if (!Sesion.Usuario.Puede(Permisos.Ajuste)) return;
            int id;
            using (var f = new TomaNuevaForm())
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                id = f.TomaId;
            }
            Mostrar(id);
        }

        private void AbrirToma()
        {
            if (_grilla.CurrentRow != null) Mostrar(_tomas[_grilla.CurrentRow.Index].Id);
        }

        private void Mostrar(int id)
        {
            Toma t = null;
            if (!Ui.Intentar(this, () => t = TomaRepo.Obtener(id)) || t == null) return;
            using (var f = new TomaForm(t)) f.PantallaCompleta().ShowDialog(this);
            Cargar();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Escape) { Close(); return true; }
            if (tecla == Keys.Enter) { AbrirToma(); return true; }
            if (tecla == Keys.Insert) { Nueva(); return true; }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    internal class TomaNuevaForm : Ventana
    {
        public int TomaId { get; private set; }

        public TomaNuevaForm()
        {
            Ui.EstiloDialogo(this, "Nueva toma de inventario", 490, 280);
            var t = Ui.Tabla(130);
            var bodega = Ui.Campo(t, "Bodega:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            var categoria = Ui.Campo(t, "Categoría:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            var observacion = Ui.Campo(t, "Observación:", Ui.Texto(200));
            Ui.Completo(t, new Label
            {
                Text = "Se puede vender mientras se cuenta. Solo cuide de contar cada producto de una vez, con todas sus repisas, antes de pasar al siguiente.",
                ForeColor = Estilo.TextoSuave, AutoSize = true, Margin = new Padding(3, 8, 3, 3)
            });
            categoria.Items.Add(new Opcion(null, "Todas"));
            Ui.Intentar(this, () =>
            {
                int mia = BodegaRepo.DeEsteEquipo().Id;
                foreach (var b in BodegaRepo.Listar()) { bodega.Items.Add(b); if (b.Id == mia) bodega.SelectedItem = b; }
                foreach (var c in CategoriaRepo.Listar()) categoria.Items.Add(new Opcion(c.Id, c.Nombre));
            });
            categoria.SelectedIndex = 0;

            var btnCancelar = Ui.Boton("Cancelar");
            var btnEmpezar = Ui.Boton("Continuar", 130);
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnEmpezar, btnCancelar));
            AcceptButton = btnEmpezar;
            CancelButton = btnCancelar;
            btnEmpezar.Click += (s, e) =>
            {
                if (!(bodega.SelectedItem is Bodega b)) { Ui.Aviso(this, "Elija la bodega."); return; }
                if (Ui.Intentar(this, () => TomaId = TomaRepo.Crear(b.Id, (categoria.SelectedItem as Opcion)?.Id, observacion.Text, Sesion.Usuario.Id))) DialogResult = DialogResult.OK;
            };
        }
    }

    // ======================= CONTAR =======================
    /// <summary>Cada conteo se guarda al instante: se puede cerrar la ventana y seguir después, o en otro equipo.</summary>
    internal class TomaForm : Ventana
    {
        private const int VerContados = 0, VerSinContar = 1;
        private readonly Toma _toma;
        private readonly bool _ajusta = Sesion.Usuario.Puede(Permisos.Ajuste); // quien solo cuenta no ve el stock del sistema: así cuenta de verdad
        private readonly TextBox _txtEscanear = new TextBox { MaxLength = 150, Width = 260, Margin = new Padding(3, 6, 3, 3) };
        private readonly TextBox _txtCantidad = new TextBox { MaxLength = 20, Width = 80, Margin = new Padding(3, 6, 3, 3), TextAlign = HorizontalAlignment.Right };
        private readonly CheckBox _chkUno = new CheckBox { Text = "Sumar de a 1 al escanear", AutoSize = true, Margin = new Padding(12, 9, 3, 3) };
        private readonly ComboBox _cboVer = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Margin = new Padding(3, 4, 12, 3) };
        private readonly Label _lblMensaje = new Label { Dock = DockStyle.Top, Height = 34, Font = Estilo.Negrita, Padding = new Padding(14, 7, 12, 0), AutoEllipsis = true, UseMnemonic = false };
        private readonly Label _lblResumen = new Label { AutoSize = true, Margin = new Padding(3, 8, 3, 3), ForeColor = Estilo.TextoSuave };
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly Timer _timer = new Timer { Interval = 8000 };
        private List<LineaToma> _lineas = new List<LineaToma>(), _vista = new List<LineaToma>();
        private string _huella;
        private bool _leyendo;
        private Producto _producto; // esperando su cantidad
        private decimal _factor = 1;

        public TomaForm(Toma toma)
        {
            _toma = toma;
            Text = $"Toma de inventario N° {toma.Id} · {toma.BodegaNombre} · {toma.CategoriaNombre ?? "Todas las categorías"}" + (toma.Cerrada ? " · " + toma.Estado : "");
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1080, 680);
            MinimumSize = new Size(880, 460);
            ShowInTaskbar = false;

            var filaEscaneo = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(10, 5, 10, 4), WrapContents = false, Visible = !toma.Cerrada };
            var btnAgregar = Ui.Boton("Agregar (Enter)", 130);
            var btnBuscar = Ui.Boton("Buscar (F4)");
            filaEscaneo.Controls.AddRange(new Control[]
            {
                new Label { Text = "Escanear o buscar:", AutoSize = true, Margin = new Padding(3, 9, 3, 3) }, _txtEscanear, btnBuscar,
                new Label { Text = "Cantidad:", AutoSize = true, Margin = new Padding(12, 9, 3, 3) }, _txtCantidad, btnAgregar, _chkUno
            });

            var filaVer = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(10, 3, 10, 3), WrapContents = false };
            _cboVer.Items.AddRange(new object[] { "Contados", "Sin contar" });
            if (_ajusta) _cboVer.Items.Add("Con diferencia");
            _cboVer.SelectedIndex = toma.Cerrada && !toma.Anulada && _ajusta ? 2 : 0;
            filaVer.Controls.AddRange(new Control[] { new Label { Text = "Ver:", AutoSize = true, Margin = new Padding(3, 8, 3, 3) }, _cboVer, _lblResumen });

            _grilla.VirtualMode = true;
            Columna("Código de barras", 105, false);
            Columna("Producto", 250, false);
            Columna("Contado", 75, true);
            Columna(toma.Cerrada ? "Había" : "Sistema", 75, true);
            Columna("Diferencia", 80, true);
            Columna("Costo diferencia", 100, true);
            Columna("Contó", 130, false);
            Columna("Hora", 90, false);
            if (!_ajusta) for (int c = 3; c <= 5; c++) _grilla.Columns[c].Visible = false;
            if (!Sesion.Usuario.Puede(Permisos.Reportes)) _grilla.Columns[5].Visible = false; // muestra costos

            var btnCerrar = Ui.Boton(toma.Cerrada ? "Cerrar (Esc)" : "Salir y seguir después (Esc)", 200);
            var btnQuitar = Ui.Boton("Quitar conteo (Supr)", 170);
            var btnAnular = Ui.Boton("Anular toma", 130);
            var btnAplicar = Ui.Boton("Aplicar (F12)", 140);
            btnQuitar.Visible = !toma.Cerrada;
            btnAnular.Visible = btnAplicar.Visible = !toma.Cerrada && _ajusta;
            Controls.Add(_grilla);
            Controls.Add(filaVer);
            Controls.Add(_lblMensaje);
            Controls.Add(filaEscaneo);
            Controls.Add(Ui.BarraBotones(btnCerrar, btnAplicar, btnAnular, btnQuitar));

            btnCerrar.Click += (s, e) => Close();
            btnAgregar.Click += (s, e) => { if (_producto == null) Buscar(_txtEscanear.Text); else GuardarCantidad(); };
            btnBuscar.Click += (s, e) => BuscarEnLista(_txtEscanear.Text);
            btnQuitar.Click += (s, e) => Quitar();
            btnAnular.Click += (s, e) => Anular();
            btnAplicar.Click += (s, e) => Aplicar();
            _cboVer.SelectedIndexChanged += (s, e) => Filtrar();
            _txtEscanear.TextChanged += (s, e) => { if (_txtEscanear.Text.Length > 0) _producto = null; };
            _grilla.CellValueNeeded += (s, e) => { if (e.RowIndex < _vista.Count) e.Value = Valor(_vista[e.RowIndex], e.ColumnIndex); };
            _grilla.CellFormatting += (s, e) =>
            {
                if (e.RowIndex >= _vista.Count || e.ColumnIndex < 4 || e.ColumnIndex > 5) return;
                var d = _vista[e.RowIndex].Diferencia ?? 0;
                if (d != 0) e.CellStyle.ForeColor = d < 0 ? Estilo.Error : Estilo.Ok;
            };
            _timer.Tick += (s, e) => Actualizar(false);
            Load += (s, e) =>
            {
                Ui.Intentar(this, () => { _huella = TomaRepo.Huella(_toma.Id); _lineas = TomaRepo.Lineas(_toma.Id); });
                Filtrar();
                if (!_toma.Cerrada) _timer.Start();
            };
            Shown += (s, e) => { if (_toma.Cerrada) _grilla.Focus(); else _txtEscanear.Focus(); };
            FormClosed += (s, e) => _timer.Dispose();
            if (toma.Cerrada) _lblMensaje.Text = toma.Observacion;
            else Avisar("Escanee un producto y escriba cuántos hay.");
        }

        private void Columna(string titulo, float peso, bool derecha)
        {
            var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable };
            if (derecha) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            _grilla.Columns.Add(c);
        }

        private static string Valor(LineaToma l, int col)
        {
            switch (col)
            {
                case 0: return l.CodigoBarras;
                case 1: return l.Nombre;
                case 2: return l.Contado.HasValue ? Ui.FormatoCantidad(l.Contado.Value, l.EsPeso) : "";
                case 3: return Ui.FormatoCantidad(l.Sistema ?? l.Stock, l.EsPeso);
                case 4: return l.YaCorregido ? "ya corregido" : !l.Diferencia.HasValue ? "" : (l.Diferencia > 0 ? "+" : "") + Ui.FormatoCantidad(l.Diferencia.Value, l.EsPeso);
                case 5: return l.ValorDiferencia == 0 ? "" : Clp.Formatear(l.ValorDiferencia);
                case 6: return l.Quien;
                default: return l.Ultimo?.ToString("dd-MM HH:mm");
            }
        }

        private void Filtrar()
        {
            var elegido = _grilla.CurrentRow != null && _grilla.CurrentRow.Index < _vista.Count ? _vista[_grilla.CurrentRow.Index].ProductoId : 0;
            _vista = _cboVer.SelectedIndex == VerSinContar ? _lineas.Where(l => !l.Contado.HasValue).ToList()
                : _cboVer.SelectedIndex == VerContados ? _lineas.Where(l => l.Contado.HasValue).OrderByDescending(l => l.Ultimo).ToList() // lo último, arriba
                : _lineas.Where(l => l.Diferencia.HasValue && l.Diferencia != 0).OrderBy(l => l.ValorDiferencia).ThenBy(l => l.Nombre).ToList();
            _grilla.RowCount = _vista.Count;
            _grilla.Invalidate();
            int i = _vista.FindIndex(l => l.ProductoId == elegido);
            if (i >= 0) _grilla.CurrentCell = _grilla.Rows[i].Cells[1];
            int contados = _lineas.Count(l => l.Contado.HasValue), distintos = _lineas.Count(l => l.Diferencia.HasValue && l.Diferencia != 0);
            _lblResumen.Text = $"{contados:N0} contados  ·  {_lineas.Count - contados:N0} sin contar" + (_ajusta ? $"  ·  {distintos:N0} con diferencia" : "");
        }

        /// <summary>Trae lo que contaron los demás, sin detener a quien está contando.</summary>
        private async void Actualizar(bool siempre)
        {
            if (_leyendo || IsDisposed) return;
            _leyendo = true;
            try
            {
                var antes = _huella;
                var (huella, lineas) = await Task.Run(() =>
                {
                    var h = TomaRepo.Huella(_toma.Id);
                    return (h, siempre || h != antes ? TomaRepo.Lineas(_toma.Id) : null);
                });
                if (IsDisposed) return;
                _huella = huella;
                if (lineas != null) { _lineas = lineas; Filtrar(); }
                if (huella.EndsWith("cerrada"))
                {
                    _timer.Stop();
                    Ui.Aviso(this, "Otra persona cerró esta toma.");
                    Close();
                }
            }
            catch (Exception ex) { if (!IsDisposed) Avisar(Db.EsRed(ex) ? "Sin conexión con la Caja: no se puede guardar por ahora." : "No se pudo actualizar la lista.", true); }
            finally { _leyendo = false; }
        }

        private void Avisar(string texto, bool error = false)
        {
            _lblMensaje.ForeColor = error ? Estilo.Error : Estilo.Texto;
            _lblMensaje.Text = texto;
        }

        // ---------------- Contar ----------------
        private void Buscar(string texto)
        {
            texto = texto.Trim();
            if (texto.Length == 0) return;
            decimal veces = 1;
            var m = Regex.Match(texto, @"^(\d{1,6}(?:[.,]\d{1,3})?)\s*\*\s*(.+)$"); // 24*código
            if (m.Success && Ui.LeerDecimal(m.Groups[1].Value, out var v)) { veces = v; texto = m.Groups[2].Value; }
            Producto p = null;
            decimal factor = 1;
            if (!Ui.Intentar(this, () => p = ProductoRepo.BuscarPorCodigo(texto, out factor))) return;
            if (p == null) { BuscarEnLista(texto); return; }
            if (m.Success || (_chkUno.Checked && !p.EsPeso)) Contar(p, veces * factor);
            else PedirCantidad(p, factor);
        }

        private void BuscarEnLista(string texto)
        {
            using (var f = new SelectorProductoForm(texto, _toma.BodegaId, verStock: _ajusta))
                if (f.ShowDialog(this) == DialogResult.OK) PedirCantidad(f.Elegido, 1);
                else { _txtEscanear.Focus(); _txtEscanear.SelectAll(); }
        }

        private void PedirCantidad(Producto p, decimal factor)
        {
            _txtEscanear.Clear();
            _producto = p;
            _factor = factor;
            var ya = _lineas.FirstOrDefault(l => l.ProductoId == p.Id)?.Contado;
            Avisar($"{p.Nombre}: ¿cuánt{(p.EsPeso ? "os kilos" : factor == 1 ? "as unidades" : $"os packs de {factor:0.###}")} hay?" +
                (ya.HasValue ? $"   (ya van {Ui.FormatoCantidad(ya.Value, p.EsPeso)}: se suman)" : ""));
            _txtCantidad.Clear();
            _txtCantidad.Focus();
        }

        private void GuardarCantidad()
        {
            if (_producto == null) { _txtEscanear.Focus(); return; }
            if (!Ui.LeerDecimal(_txtCantidad.Text, out var cantidad)) { Avisar($"Escriba cuántos hay de {_producto.Nombre} (0 si no queda).", true); return; }
            if (cantidad > InventarioRepo.CantidadMaxima)
            {
                Avisar($"Falta la cantidad de {_producto.Nombre}: parece que se escaneó otro producto.", true);
                _txtCantidad.SelectAll();
                return;
            }
            Contar(_producto, cantidad * _factor);
        }

        private void Contar(Producto p, decimal cantidad)
        {
            LineaToma linea = null;
            if (!Ui.Intentar(this, () => { TomaRepo.Contar(_toma.Id, p.Id, cantidad, Sesion.Usuario.Id); linea = TomaRepo.Lineas(_toma.Id, p.Id).FirstOrDefault(); })) return;
            _producto = null;
            _txtCantidad.Clear();
            _txtEscanear.Clear();
            _txtEscanear.Focus();
            Reemplazar(linea);
            if (_cboVer.SelectedIndex != VerContados) _cboVer.SelectedIndex = VerContados;
            if (_vista.Count > 0) _grilla.CurrentCell = _grilla.Rows[0].Cells[1];
            Avisar($"✔ {p.Nombre}: +{Ui.FormatoCantidad(cantidad, p.EsPeso)}" + (linea != null && linea.Contado != cantidad ? $"   (van {Ui.FormatoCantidad(linea.Contado ?? 0, p.EsPeso)})" : ""));
        }

        private void Reemplazar(LineaToma linea)
        {
            if (linea == null) return;
            int i = _lineas.FindIndex(l => l.ProductoId == linea.ProductoId);
            if (i >= 0) _lineas[i] = linea; else _lineas.Add(linea);
            Filtrar();
        }

        private void Quitar()
        {
            if (_toma.Cerrada || _grilla.CurrentRow == null || _grilla.CurrentRow.Index >= _vista.Count) return;
            var l = _vista[_grilla.CurrentRow.Index];
            if (!l.Contado.HasValue) return;
            if (!Ui.Confirmar(this, $"¿Borrar lo contado de \"{l.Nombre}\" ({Ui.FormatoCantidad(l.Contado.Value, l.EsPeso)}) para contarlo de nuevo?")) return;
            LineaToma linea = null;
            if (Ui.Intentar(this, () => { TomaRepo.QuitarConteo(_toma.Id, l.ProductoId); linea = TomaRepo.Lineas(_toma.Id, l.ProductoId).FirstOrDefault(); })) Reemplazar(linea);
            _txtEscanear.Focus();
        }

        // ---------------- Terminar ----------------
        private void Anular()
        {
            if (!Ui.Confirmar(this, "¿Anular esta toma?\n\nEl stock queda como está. Lo contado se guarda solo para consultarlo.")) return;
            _timer.Stop();
            if (Ui.Intentar(this, () => TomaRepo.Anular(_toma.Id, Sesion.Usuario.Id))) Close();
            else _timer.Start();
        }

        private void Aplicar()
        {
            if (_toma.Cerrada || !_ajusta) return;
            if (!Ui.Intentar(this, () => _lineas = TomaRepo.Lineas(_toma.Id))) return; // con lo último que contaron todos
            Filtrar();
            if (_lineas.All(l => !l.Contado.HasValue)) { Ui.Aviso(this, "Todavía no se ha contado ningún producto."); return; }
            _timer.Stop();
            using (var f = new TomaAplicarForm(_lineas))
            {
                int cambiados = 0;
                if (f.ShowDialog(this) == DialogResult.OK && Ui.Intentar(this, () => cambiados = TomaRepo.Aplicar(_toma.Id, f.CeroSinContar, Sesion.Usuario.Id)))
                {
                    Ui.Info(this, cambiados == 0 ? "Toma cerrada: todo calzó, no hubo nada que corregir." : $"Toma aplicada: se corrigió el stock de {cambiados:N0} producto(s).");
                    Close();
                    return;
                }
            }
            _timer.Start();
        }

        // Se usa ProcessCmdKey porque la grilla se queda con Enter
        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Escape) { Close(); return true; }
            if (!_toma.Cerrada)
                switch (tecla)
                {
                    case Keys.Enter when _txtEscanear.Focused: Buscar(_txtEscanear.Text); return true;
                    case Keys.Enter when _txtCantidad.Focused: GuardarCantidad(); return true;
                    case Keys.F4: BuscarEnLista(_txtEscanear.Text); return true;
                    case Keys.F12: Aplicar(); return true;
                    case Keys.Delete when _grilla.Focused: Quitar(); return true;
                }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    /// <summary>Resumen de las diferencias antes de corregir el stock.</summary>
    internal class TomaAplicarForm : Ventana
    {
        private readonly CheckBox _chkCero = new CheckBox { AutoSize = true, Margin = new Padding(3, 12, 3, 3) };
        public bool CeroSinContar => _chkCero.Checked;

        public TomaAplicarForm(List<LineaToma> lineas)
        {
            Ui.EstiloDialogo(this, "Aplicar la toma de inventario", 500, 330);
            var t = Ui.Tabla(190);
            var contados = lineas.Where(l => l.Contado.HasValue).ToList();
            var faltan = contados.Where(l => l.Diferencia < 0).ToList();
            var sobran = contados.Where(l => l.Diferencia > 0).ToList();
            var sinContar = lineas.Where(l => !l.Contado.HasValue && l.Stock != 0).ToList();
            bool costos = Sesion.Usuario.Puede(Permisos.Reportes);
            string Detalle(List<LineaToma> g) => $"{g.Count:N0} producto(s)" + (costos && g.Count > 0 ? $"  ·  {Clp.Formatear(Math.Abs(g.Sum(l => l.ValorDiferencia)))} al costo" : "");
            void Dato(string nombre, string valor, Color color) => Ui.Campo(t, nombre, new Label { Text = valor, AutoSize = true, Font = Estilo.Negrita, ForeColor = color, Margin = new Padding(3, 7, 3, 3) });
            Dato("Contados:", $"{contados.Count:N0} producto(s)", Estilo.Texto);
            Dato("Calzaron justo:", $"{contados.Count - faltan.Count - sobran.Count:N0} producto(s)", Estilo.Texto);
            Dato("Faltan:", Detalle(faltan), faltan.Count > 0 ? Estilo.Error : Estilo.Texto);
            Dato("Sobran:", Detalle(sobran), sobran.Count > 0 ? Estilo.Ok : Estilo.Texto);
            _chkCero.Text = $"Dejar en 0 los {sinContar.Count:N0} productos con stock que nadie contó";
            _chkCero.Enabled = sinContar.Count > 0;
            Ui.Completo(t, _chkCero);
            Ui.Completo(t, new Label { Text = "Si no lo marca, esos productos quedan con el stock que tienen.", ForeColor = Estilo.TextoSuave, AutoSize = true });

            var btnCancelar = Ui.Boton("Cancelar");
            var btnAplicar = Ui.Boton("Aplicar", 130);
            btnCancelar.DialogResult = DialogResult.Cancel;
            btnAplicar.Click += (s, e) =>
            {
                if (_chkCero.Checked && !Ui.Confirmar(this, $"{sinContar.Count:N0} producto(s) que nadie contó van a quedar en 0.\n\n¿Está seguro?")) return;
                DialogResult = DialogResult.OK;
            };
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnAplicar, btnCancelar));
            CancelButton = btnCancelar;
        }
    }

    // ======================= PONER INVENTARIO EN 0 =======================
    internal class InventarioCeroForm : Ventana
    {
        private const string Frase = "PONER EN 0";
        private readonly ComboBox _cboBodega = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _cboCategoria = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox _txtFrase = Ui.Texto(20);
        private readonly Label _lblCuantos = new Label { AutoSize = true, Font = Estilo.Negrita, ForeColor = Estilo.Error, Margin = new Padding(3, 7, 3, 3) };
        private readonly BotonKexi _btnAplicar = Ui.Boton("Poner en 0", 140);
        private readonly string _carpeta;
        private int _cuantos;
        private bool _ocupado;

        public InventarioCeroForm(string carpetaRespaldos)
        {
            _carpeta = carpetaRespaldos;
            Ui.EstiloDialogo(this, "Poner el inventario en 0", 540, 340);
            var t = Ui.Tabla(170);
            Ui.Completo(t, new Label
            {
                Text = "Deja sin stock los productos que elija, por ejemplo para empezar de nuevo. Los productos, precios y ventas no se tocan. " +
                       "Antes se guarda un respaldo, y el cambio queda en el historial de cada producto.",
                AutoSize = true, ForeColor = Estilo.TextoSuave, Margin = new Padding(3, 3, 3, 8)
            });
            Ui.Campo(t, "Bodega:", _cboBodega);
            Ui.Campo(t, "Categoría:", _cboCategoria);
            Ui.Campo(t, "Se pondrán en 0:", _lblCuantos);
            Ui.Campo(t, $"Escriba {Frase}:", _txtFrase);
            Ui.Completo(t, new Label { AutoSize = true }); // la última fila se estira con el espacio que sobra
            _cboCategoria.Items.Add(new Opcion(null, "Todas"));
            Ui.Intentar(this, () =>
            {
                int mia = BodegaRepo.DeEsteEquipo().Id;
                foreach (var b in BodegaRepo.Listar()) { _cboBodega.Items.Add(new Opcion(b.Id, b.Nombre)); if (b.Id == mia) _cboBodega.SelectedIndex = _cboBodega.Items.Count - 1; }
                if (_cboBodega.Items.Count > 1) _cboBodega.Items.Add(new Opcion(null, "Todas las bodegas"));
                foreach (var c in CategoriaRepo.Listar()) _cboCategoria.Items.Add(new Opcion(c.Id, c.Nombre));
            });
            _cboCategoria.SelectedIndex = 0;

            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(_btnAplicar, btnCancelar));
            CancelButton = btnCancelar;
            _cboBodega.SelectedIndexChanged += (s, e) => Contar();
            _cboCategoria.SelectedIndexChanged += (s, e) => Contar();
            _txtFrase.TextChanged += (s, e) => Habilitar();
            _btnAplicar.Click += (s, e) => Aplicar();
            FormClosing += (s, e) => { if (_ocupado) e.Cancel = true; };
            Contar();
        }

        private int? BodegaId => (_cboBodega.SelectedItem as Opcion)?.Id;
        private int? CategoriaId => (_cboCategoria.SelectedItem as Opcion)?.Id;

        private void Contar()
        {
            _cuantos = 0;
            if (_cboBodega.SelectedItem != null) Ui.Intentar(this, () => _cuantos = TomaRepo.ContarConStock(BodegaId, CategoriaId));
            _lblCuantos.Text = $"{_cuantos:N0} producto(s)";
            Habilitar();
        }

        private void Habilitar() => _btnAplicar.Enabled = !_ocupado && _cuantos > 0 && _txtFrase.Text.Trim().Equals(Frase, StringComparison.OrdinalIgnoreCase);

        private async void Aplicar()
        {
            if (_cboBodega.SelectedItem == null) return;
            int? bodega = BodegaId, categoria = CategoriaId;
            int usuario = Sesion.Usuario.Id, cambiados = 0;
            _ocupado = true;
            Enabled = false;
            _lblCuantos.Text = "Guardando un respaldo...";
            Exception error = null;
            try
            {
                await Task.Run(() =>
                {
                    RespaldoRepo.Crear(_carpeta, TipoRespaldo.AntesDePonerEnCero); // sin respaldo no se sigue
                    cambiados = TomaRepo.PonerEnCero(bodega, categoria, usuario);
                });
            }
            catch (Exception ex) { error = ex; }
            _ocupado = false;
            Enabled = true;
            if (error != null)
            {
                Ui.Intentar(this, () => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw());
                Contar();
                return;
            }
            Ui.Info(this, $"Listo: {cambiados:N0} producto(s) quedaron en 0.\n\nSi se arrepiente, el respaldo está en Herramientas > Respaldos.");
            DialogResult = DialogResult.OK;
        }
    }
}
