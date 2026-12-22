using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>
    /// Punto de venta. Escanear = agregar; "3*código" = agregar 3. Todo se puede hacer con el teclado.
    /// </summary>
    internal class VentaForm : Ventana
    {
        private const int ColCantidad = 1, ColDescuento = 3, ColTotal = 4;
        private static Font FuenteTotal => Estilo.Fuente(36f, FontStyle.Bold);

        private readonly SesionCaja _sesion;
        private readonly TextBox _txtEscanear = new TextBox { MaxLength = 150, Font = Estilo.Fuente(15f) };
        // Lista que se abre debajo de la casilla al escribir
        private readonly DataGridView _sugeridos = Ui.Grilla();
        private readonly Panel _marco = new Panel { Visible = false, Padding = new Padding(1), BackColor = Estilo.Primario };
        private readonly Timer _timerLista = new Timer { Interval = 250 };
        private List<Producto> _coincidencias = new List<Producto>();
        private string _textoLista; // lo que se buscó para llenar la lista
        private bool _conFlechas; // se movió por la lista: Enter elige esa fila
        private int _letras = 3;
        private static bool _verFavoritos = true; // se recuerda mientras Kexi esté abierto
        private readonly BotonKexi _btnFavoritos = new BotonKexi("Favoritos (F3)") { TabStop = false };
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly Label _lblAviso = new Label { Dock = DockStyle.Bottom, Height = 34, TextAlign = ContentAlignment.MiddleLeft, Font = Estilo.Negrita, Padding = new Padding(8, 0, 0, 0) };
        private readonly Label _lblTotal = new Label { Dock = DockStyle.Fill, Font = FuenteTotal, ForeColor = Color.White, TextAlign = ContentAlignment.MiddleRight };
        private readonly Label _lblDetalle = new Label { Dock = DockStyle.Top, Height = 110, ForeColor = Estilo.TextoSuave, TextAlign = ContentAlignment.TopRight, Padding = new Padding(0, 8, 0, 0), UseMnemonic = false };
        private readonly FlowLayoutPanel _botones = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoScroll = true, Visible = false, Padding = new Padding(0, 6, 0, 0) };
        private readonly Dictionary<int, decimal> _stock = new Dictionary<int, decimal>();

        // Descuento general: en pesos, o en porcentaje (se recalcula si cambia la venta)
        private long _descuentoMonto;
        private decimal _descuentoPorcentaje;
        private int? _bodegaId; // de donde vende este equipo
        private Cliente _cliente;
        private List<ListaPrecios> _listas = new List<ListaPrecios>();
        private ListaPrecios _lista; // null = precio normal
        private bool _listaAMano; // la eligió quien vende; si no, es la del cliente
        private readonly Dictionary<LineaVenta, (Producto producto, ProductoCodigo pack)> _origen = new Dictionary<LineaVenta, (Producto, ProductoCodigo)>(); // para recalcular al cambiar de lista
        private readonly BotonKexi _btnLista = BotonLateral("Precios: Normal (F7)", 40);
        private Preventa _preventa; // la que se abrió para seguir o cobrar
        private readonly BotonKexi _btnPendientes = BotonLateral("Pendientes (F9)", 40);
        private readonly Timer _timerPendientes = new Timer { Interval = 15_000 };
        private bool _contando;
        private Usuario _autoriza; // quien permitió los descuentos de esta venta

        private bool SoloPreventa => _sesion == null;

        /// <param name="sesion">Caja abierta; null = este equipo solo arma preventas.</param>
        public VentaForm(SesionCaja sesion)
        {
            _sesion = sesion;
            Text = SoloPreventa ? $"Preventa - {Sesion.Usuario.Nombre}" : $"Punto de venta - {sesion.CajaNombre} - {sesion.UsuarioNombre}";
            Font = Estilo.Normal;
            WindowState = FormWindowState.Maximized;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1100, 700);
            MinimumSize = new Size(900, 560);
            ShowInTaskbar = false;
            BackColor = Estilo.Fondo;

            // ---- Derecha: total y botones ----
            var derecha = new Panel { Dock = DockStyle.Right, Width = 350, Padding = new Padding(14), BackColor = Estilo.Superficie };
            var btnCobrar = BotonLateral(SoloPreventa ? "GUARDAR (F12)" : "COBRAR (F12)", 64);
            btnCobrar.Aspecto = Aspecto.Cobrar;
            btnCobrar.Font = Estilo.Fuente(15f, FontStyle.Bold);
            var btnGuardar = BotonLateral("Guardar (F8)", 40);
            var btnDescuento = BotonLateral("Descuento (F5)", 40);
            var btnCliente = BotonLateral("Cliente (F6)", 40);
            var btnBuscar = new BotonKexi("F4", 18, Icono.Lupa) { TabStop = false, AccessibleName = "Buscar en todos los productos" };
            var btnQuitar = BotonLateral("Quitar (Supr)", 40);
            var btnSalir = BotonLateral("Salir (Esc)", 40);
            // Dock.Top apila al revés: el último agregado queda arriba
            var total = new Panel { Dock = DockStyle.Top, Height = 118, BackColor = Estilo.Actual.Lateral, Padding = new Padding(8, 8, 8, 4) };
            total.Controls.Add(_lblTotal);
            total.Controls.Add(new Label { Text = "TOTAL", Dock = DockStyle.Top, Height = 24, ForeColor = Estilo.Actual.LateralSuave, TextAlign = ContentAlignment.MiddleRight });
            // Los botones secundarios van de a dos por fila
            var secundarios = new[] { btnCliente, btnDescuento, btnGuardar, _btnPendientes, btnQuitar, btnSalir, _btnLista };
            var tabla = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, RowCount = (secundarios.Length + 1) / 2, Height = (secundarios.Length + 1) / 2 * 46 };
            for (int i = 0; i < 2; i++) tabla.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            for (int i = 0; i < tabla.RowCount; i++) tabla.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / tabla.RowCount));
            for (int i = 0; i < secundarios.Length; i++)
            {
                secundarios[i].Dock = DockStyle.Fill;
                secundarios[i].Margin = new Padding(i % 2 == 0 ? 0 : 3, 3, i % 2 == 0 ? 3 : 0, 3);
                tabla.Controls.Add(secundarios[i], i % 2, i / 2);
            }
            _btnLista.Margin = new Padding(0, 3, 0, 3);
            _btnLista.AutoEllipsis = true;
            tabla.SetColumnSpan(_btnLista, 2);
            foreach (var c in new Control[] { tabla, btnCobrar, _lblDetalle, total })
            {
                derecha.Controls.Add(c);
                if (c is Button) derecha.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
            }
            // Versión en la esquina inferior derecha
            derecha.Controls.Add(new Label { Text = VersionApp.Texto, Dock = DockStyle.Bottom, Height = 22, ForeColor = Estilo.TextoSuave, TextAlign = ContentAlignment.BottomRight });

            // ---- Izquierda: escaneo y lista ----
            var arriba = new Panel { Dock = DockStyle.Top, Height = 78, Padding = new Padding(12, 8, 12, 6) };
            var fila = new Panel { Dock = DockStyle.Fill };
            fila.Controls.AddRange(new Control[] { _txtEscanear, btnBuscar, _btnFavoritos });
            fila.Layout += (s, e) =>
            {
                int alto = _txtEscanear.Height, junto = Estilo.Px(8), lupa = Estilo.Px(70), favoritos = Estilo.Px(140);
                _btnFavoritos.SetBounds(fila.Width - favoritos, 0, favoritos, alto);
                btnBuscar.SetBounds(_btnFavoritos.Left - junto - lupa, 0, lupa, alto);
                _txtEscanear.SetBounds(0, 0, btnBuscar.Left - junto, alto);
            };
            arriba.Controls.Add(fila);
            var ayuda = new ToolTip();
            ayuda.SetToolTip(btnBuscar, "Buscar en todos los productos (F4)");
            ayuda.SetToolTip(_btnFavoritos, "Mostrar u ocultar los productos favoritos (F3)");
            FormClosed += (s, e) => ayuda.Dispose();
            arriba.Controls.Add(new Label
            {
                Dock = DockStyle.Top, Height = 24, ForeColor = Estilo.TextoSuave,
                Text = "Escanee, o escriba el nombre y elija de la lista.  Para llevar varios: 3*código"
            });

            _grilla.ReadOnly = false;
            _grilla.SelectionMode = DataGridViewSelectionMode.CellSelect;
            _grilla.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            _grilla.AlternatingRowsDefaultCellStyle.BackColor = Color.Empty; // que se vea el amarillo en todas las filas
            _grilla.RowTemplate.Height = Estilo.Px(34);
            _grilla.DefaultCellStyle.Font = Estilo.Subtitulo;
            foreach (var (titulo, peso, editable) in new[] { ("Producto", 300f, false), ("Cantidad", 80f, true), ("Precio", 90f, false), ("Descuento", 90f, true), ("Total", 100f, false) })
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, ReadOnly = !editable, SortMode = DataGridViewColumnSortMode.NotSortable, MaxInputLength = 20 };
                if (titulo != "Producto") c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                if (editable) c.DefaultCellStyle.BackColor = Estilo.Editable;
                _grilla.Columns.Add(c);
            }
            var centro = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 12, 0) };
            centro.Controls.Add(_grilla);
            centro.Controls.Add(_botones);
            centro.Controls.Add(_lblAviso);
            PrepararLista(fila);
            Controls.Add(_marco); // primero: queda encima de lo demás
            Controls.Add(centro);
            Controls.Add(arriba);
            Controls.Add(derecha);

            btnCobrar.Click += (s, e) => { if (SoloPreventa) Guardar(); else Cobrar(); };
            btnGuardar.Click += (s, e) => Guardar();
            _btnPendientes.Click += (s, e) => VerPendientes();
            _timerPendientes.Tick += (s, e) => ContarPendientes();
            _timerPendientes.Start();
            FormClosed += (s, e) => _timerPendientes.Dispose();
            btnDescuento.Click += (s, e) => PedirDescuento();
            _btnLista.Visible = false; // aparece solo si hay listas
            _btnLista.Click += (s, e) => ElegirLista();
            btnCliente.Click += (s, e) => ElegirCliente();
            btnBuscar.Click += (s, e) => BuscarEnVentana();
            _btnFavoritos.Click += (s, e) => AlternarFavoritos();
            btnQuitar.Click += (s, e) => Quitar();
            btnSalir.Click += (s, e) => Close();
            _grilla.CellEndEdit += (s, e) => CeldaEditada(e.RowIndex, e.ColumnIndex);
            FormClosing += (s, e) =>
            {
                if (_grilla.Rows.Count > 0 && !Ui.Confirmar(this, _preventa != null ? $"{Nombre(_preventa)} sigue pendiente, sin los cambios que le haya hecho ahora. ¿Salir?"
                    : SoloPreventa ? "Hay una preventa sin guardar. ¿Salir y perderla?" : "Hay una venta sin cobrar. ¿Salir y perderla?")) e.Cancel = true;
            };
            Load += (s, e) => { Ui.Intentar(this, () => { _bodegaId = SoloPreventa ? BodegaRepo.DeEsteEquipo().Id : BodegaRepo.DeCaja(_sesion.Id); _listas = PrecioRepo.Listas(); _letras = ConfigNegocio.LetrasBuscar(); }); _lista = ListaAutomatica(); Refrescar(); _btnLista.Visible = _listas.Count > 0; CargarBotones(); ContarPendientes(); };
            Shown += (s, e) => _txtEscanear.Focus();
            Refrescar();
        }

        /// <summary>Botones de los productos sin código a mano. Se marcan en la ficha del producto.</summary>
        private void CargarBotones()
        {
            List<Producto> productos;
            try { productos = ProductoRepo.Botones(); PrecioRepo.Cargar(productos, _lista?.Id); }
            catch (Exception) { return; } // sin conexión: quedan los que había, y al vender se avisa
            var nuevos = productos.Select(p =>
            {
                var b = new BotonKexi($"{p.Nombre}\n{Clp.Formatear(Precios.Calcular(p, null, _lista))}{(p.EsPeso ? " el kilo" : "")}", 0)
                {
                    Size = new Size(Estilo.Px(150), Estilo.Px(56)), Margin = new Padding(0, 0, Estilo.Px(6), Estilo.Px(6)),
                    TabStop = false, AutoEllipsis = true, Font = Estilo.Chica
                };
                b.Click += (s, e) =>
                {
                    _grilla.EndEdit();
                    Producto actual = null; // se lee de nuevo: el precio o el stock pueden haber cambiado
                    if (!Ui.Intentar(this, () => actual = ProductoRepo.Obtener(p.Id, _bodegaId))) return;
                    if (actual == null || !actual.Activo) Avisar($"\"{p.Nombre}\" ya no está disponible.", true);
                    else Agregar(actual, null, 1, pesoIndicado: false);
                };
                return (Control)b;
            }).ToArray();

            _botones.SuspendLayout();
            foreach (var viejo in _botones.Controls.Cast<Control>().ToList()) viejo.Dispose();
            _botones.Controls.AddRange(nuevos);
            _botones.Height = Estilo.Px(nuevos.Length > 5 ? 134 : 72); // hasta dos filas a la vista; el resto, con la barra
            _botones.ResumeLayout();
            MostrarFavoritos();
        }

        private void MostrarFavoritos()
        {
            bool ver = _verFavoritos && _botones.Controls.Count > 0;
            _botones.Visible = ver;
            _btnFavoritos.Aspecto = ver ? Aspecto.Principal : Aspecto.Normal; // encendido mientras se ven
        }

        private void AlternarFavoritos()
        {
            OcultarLista();
            if (_botones.Controls.Count == 0) Avisar("Aún no hay favoritos. Márquelos en la ficha de cada producto: \"Favorito\".", true);
            else { _verFavoritos = !_verFavoritos; MostrarFavoritos(); }
            _txtEscanear.Focus();
        }

        private static BotonKexi BotonLateral(string texto, int alto) =>
            new BotonKexi(texto, alto > 50 ? 22 : 16) { Dock = DockStyle.Top, Height = alto, TabStop = false };

        private IEnumerable<LineaVenta> Lineas => _grilla.Rows.Cast<DataGridViewRow>().Select(r => (LineaVenta)r.Tag);

        // ---------------- Teclado ----------------
        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (_marco.Visible)
            {
                if (tecla == Keys.Escape) { OcultarLista(); _txtEscanear.Focus(); return true; }
                if (tecla == Keys.Down || tecla == Keys.Up) { MoverLista(tecla == Keys.Down ? 1 : -1); return true; }
                if (tecla == Keys.Enter) { AgregarDesdeTexto(); return true; }
                if (tecla >= Keys.F1 && tecla <= Keys.F12) OcultarLista();
            }
            switch (tecla)
            {
                case Keys.F12: if (SoloPreventa) Guardar(); else Cobrar(); return true;
                case Keys.F8: Guardar(); return true;
                case Keys.F9: VerPendientes(); return true;
                case Keys.F3: AlternarFavoritos(); return true;
                case Keys.F4: BuscarEnVentana(); return true;
                case Keys.F5: PedirDescuento(); return true;
                case Keys.F6: ElegirCliente(); return true;
                case Keys.F7: ElegirLista(); return true;
                case Keys.F10: Regalar(); return true;
                case Keys.Enter when _txtEscanear.Focused: AgregarDesdeTexto(); return true;
                case Keys.Enter when _grilla.ContainsFocus:
                    _grilla.EndEdit();
                    _txtEscanear.Focus();
                    return true;
                case Keys.Down when _txtEscanear.Focused && _grilla.Rows.Count > 0:
                    _grilla.CurrentCell = _grilla.Rows[_grilla.Rows.Count - 1].Cells[ColCantidad];
                    _grilla.Focus();
                    return true;
                case Keys.Delete when _grilla.Focused && !_grilla.IsCurrentCellInEditMode: Quitar(); return true;
                case Keys.Escape when !_grilla.IsCurrentCellInEditMode: Close(); return true;
            }
            return base.ProcessCmdKey(ref msg, tecla);
        }

        // ---------------- Agregar productos ----------------
        private void AgregarDesdeTexto()
        {
            var texto = _txtEscanear.Text.Trim();
            if (texto.Length == 0) return;
            _timerLista.Stop();
            bool conCantidad = Separar(ref texto, out decimal veces);
            if (veces <= 0) { Avisar("La cantidad debe ser mayor que 0.", true); return; }
            bool alDia = _marco.Visible && _textoLista == texto;
            if (alDia && _conFlechas) { ElegirDeLista(veces); return; }

            Producto p = null;
            ProductoCodigo c = null;
            if (!Ui.Intentar(this, () => p = ProductoRepo.BuscarPorCodigo(texto, out c, _bodegaId))) return;
            if (p != null) Agregar(p, c, veces, pesoIndicado: conCantidad);
            else if (!conCantidad && NumeroPreventa.Match(texto) is var numero && numero.Success) AbrirNumero(int.Parse(numero.Groups[1].Value));
            else if (alDia) ElegirDeLista(veces);
            else if (Ui.Intentar(this, () => LlenarLista(texto)) && _coincidencias.Count == 0)
            {
                // Se deja marcado: al escanear otro, lo reemplaza
                Avisar($"No se encontró \"{texto}\".", true);
                _txtEscanear.SelectAll();
            }
        }

        private static readonly Regex NumeroPreventa = new Regex(@"^[pP]0*(\d{1,9})$");

        /// <summary>"3*coca" → veces 3 y texto "coca". Devuelve si traía cantidad.</summary>
        private static bool Separar(ref string texto, out decimal veces)
        {
            veces = 1;
            texto = texto.Trim();
            var m = Regex.Match(texto, @"^(\d{1,6}(?:[.,]\d{1,3})?)\s*\*\s*(.+)$");
            if (!m.Success) return false;
            Ui.LeerDecimal(m.Groups[1].Value, out veces);
            texto = m.Groups[2].Value;
            return true;
        }

        // ---------------- Lista que se abre al escribir ----------------
        private void PrepararLista(Control fila)
        {
            foreach (var (titulo, peso) in new[] { ("Producto", 300f), ("Stock", 80f), ("Precio", 80f) })
                _sugeridos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable });
            _sugeridos.Columns[1].DefaultCellStyle.Alignment = _sugeridos.Columns[2].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            _sugeridos.ColumnHeadersVisible = false;
            _sugeridos.TabStop = false;
            _sugeridos.DefaultCellStyle.Font = Estilo.Subtitulo;
            _sugeridos.RowTemplate.Height = Estilo.Px(34);
            _marco.Controls.Add(_sugeridos);

            _sugeridos.CellClick += (s, e) =>
            {
                if (e.RowIndex < 0) return;
                var texto = _txtEscanear.Text;
                Separar(ref texto, out decimal veces);
                if (veces > 0) ElegirDeLista(veces);
            };
            _txtEscanear.TextChanged += (s, e) =>
            {
                _timerLista.Stop();
                var texto = _txtEscanear.Text;
                Separar(ref texto, out _);
                if (texto.Length < _letras || NumeroPreventa.IsMatch(texto)) OcultarLista();
                else _timerLista.Start(); // espera una pausa: así el lector no la abre
            };
            _timerLista.Tick += (s, e) =>
            {
                _timerLista.Stop();
                if (!_txtEscanear.Focused) return;
                var texto = _txtEscanear.Text;
                Separar(ref texto, out _);
                try { LlenarLista(texto); }
                catch (Exception) { OcultarLista(); } // sin conexión: no interrumpe al escribir; con Enter se avisa
            };
            _txtEscanear.Leave += (s, e) => { if (IsHandleCreated) BeginInvoke((Action)(() => { if (!IsDisposed && !_txtEscanear.Focused && !_marco.ContainsFocus) OcultarLista(); })); };
            Resize += (s, e) => { if (_marco.Visible) UbicarLista(); };
            FormClosed += (s, e) => _timerLista.Dispose();
        }

        private void LlenarLista(string texto)
        {
            var items = ProductoRepo.Buscar(texto, max: 30, bodegaId: _bodegaId);
            PrecioRepo.Cargar(items, _lista?.Id);
            _coincidencias = items;
            _textoLista = texto;
            _conFlechas = false;
            _sugeridos.Rows.Clear();
            if (items.Count == 0) { _marco.Visible = false; return; }
            foreach (var p in items)
                _sugeridos.Rows.Add(p.Nombre, Ui.FormatoCantidad(p.Stock, p.EsPeso), Clp.Formatear(Precios.Calcular(p, null, _lista)));
            _sugeridos.CurrentCell = _sugeridos.Rows[0].Cells[0];
            UbicarLista();
            _marco.Visible = true;
            _marco.BringToFront();
        }

        /// <summary>Justo debajo de la casilla y de su mismo ancho; hasta 8 productos a la vista.</summary>
        private void UbicarLista()
        {
            var p = PointToClient(_txtEscanear.PointToScreen(new Point(-1, _txtEscanear.Height - 1)));
            int alto = Math.Min(_sugeridos.Rows.Count, 8) * _sugeridos.RowTemplate.Height + 3;
            _marco.SetBounds(p.X, p.Y, _txtEscanear.Width, Math.Min(alto, ClientSize.Height - p.Y));
        }

        private void OcultarLista()
        {
            _timerLista.Stop();
            _textoLista = null;
            _marco.Visible = false;
        }

        private void MoverLista(int paso)
        {
            int i = (_sugeridos.CurrentRow?.Index ?? -1) + paso;
            if (i >= 0 && i < _sugeridos.Rows.Count) _sugeridos.CurrentCell = _sugeridos.Rows[i].Cells[0];
            _conFlechas = true;
        }

        private void ElegirDeLista(decimal veces)
        {
            int i = _sugeridos.CurrentRow?.Index ?? -1;
            if (i < 0 || i >= _coincidencias.Count) return;
            var p = _coincidencias[i];
            OcultarLista();
            Agregar(p, null, veces, pesoIndicado: false);
        }

        /// <summary>La ventana con todos los productos (F4).</summary>
        private void BuscarEnVentana()
        {
            OcultarLista();
            var texto = _txtEscanear.Text;
            Separar(ref texto, out decimal veces);
            if (veces <= 0) veces = 1;
            using (var f = new SelectorProductoForm(texto, _bodegaId, verPrecio: true, lista: _lista))
                if (f.ShowDialog(this) == DialogResult.OK) Agregar(f.Elegido, null, veces, pesoIndicado: false);
                else { _txtEscanear.Focus(); _txtEscanear.SelectAll(); }
        }

        /// <param name="codigo">Código escaneado (puede ser de un pack); null si se eligió de la lista.</param>
        private void Agregar(Producto p, ProductoCodigo codigo, decimal veces, bool pesoIndicado)
        {
            _txtEscanear.Clear();
            _txtEscanear.Focus();
            decimal factor = p.EsPeso ? 1 : codigo?.Factor ?? 1;
            if (!Ui.Intentar(this, () => PrecioRepo.Cargar(new[] { p }, _lista?.Id))) return;
            long precio = Precios.Calcular(p, codigo, _lista);
            if (precio <= 0) { Avisar($"\"{p.Nombre}\" no tiene precio de venta. Pida que lo agreguen en Productos.", true); return; }
            if (!p.EsPeso && veces != Math.Floor(veces)) { Avisar($"\"{p.Nombre}\" se vende por unidad: use un número entero.", true); return; }
            _stock[p.Id] = p.Stock;

            // Lo mismo otra vez suma a la línea; a granel, cada pesada va en su propia línea
            var fila = p.EsPeso ? null : _grilla.Rows.Cast<DataGridViewRow>().FirstOrDefault(r =>
            {
                var x = (LineaVenta)r.Tag;
                return x.ProductoId == p.Id && x.Factor == factor && x.PrecioUnitario == precio;
            });
            if (fila == null)
            {
                var nombre = p.Nombre;
                if (factor != 1)
                {
                    var pack = $" ({(string.IsNullOrWhiteSpace(codigo.Descripcion) ? "pack" : codigo.Descripcion)} x{factor:0.###})";
                    if (pack.Length > 80) pack = $" (pack x{factor:0.###})";
                    nombre = (nombre.Length + pack.Length > 150 ? nombre.Substring(0, 150 - pack.Length) : nombre) + pack;
                }
                fila = _grilla.Rows[_grilla.Rows.Add()];
                fila.Tag = new LineaVenta { ProductoId = p.Id, Descripcion = nombre, Factor = factor, PrecioUnitario = precio, AfectoIva = p.AfectoIva, EsPeso = p.EsPeso };
                _origen[(LineaVenta)fila.Tag] = (p, factor != 1 ? codigo : null);
            }

            var l = (LineaVenta)fila.Tag;
            bool pedirPeso = p.EsPeso && !pesoIndicado;
            if (!pedirPeso)
            {
                if (l.Cantidad + veces > InventarioRepo.CantidadMaxima) { Avisar("La cantidad es demasiado grande.", true); return; }
                l.Cantidad += veces;
            }
            PintarFila(fila);
            _grilla.CurrentCell = fila.Cells[ColCantidad];
            Refrescar();
            if (pedirPeso)
            {
                Avisar($"Escriba los kilos de \"{p.Nombre}\" y presione Enter (ejemplo: 0,350).", false);
                _grilla.Focus();
                _grilla.BeginEdit(true);
            }
            else AvisarStock(l);
        }

        // ---------------- Editar ----------------
        private void CeldaEditada(int filaIdx, int col)
        {
            if (filaIdx < 0 || filaIdx >= _grilla.Rows.Count) return;
            var fila = _grilla.Rows[filaIdx];
            var l = (LineaVenta)fila.Tag;
            var texto = (fila.Cells[col].Value?.ToString() ?? "").Trim();
            Avisar("", false);

            if (col == ColCantidad)
            {
                texto = texto.Replace("kg", "").Trim();
                if (!Ui.LeerDecimal(texto, out var c) || c <= 0) Avisar("Escriba una cantidad mayor que 0. Para sacar el producto use Supr.", true);
                else if (c > InventarioRepo.CantidadMaxima) Avisar("La cantidad es demasiado grande. ¿Se escaneó un código en esa casilla?", true);
                else if (!l.EsPeso && c != Math.Floor(c)) Avisar("Este producto se vende por unidad: use un número entero.", true);
                else if (c != Math.Round(c, 3)) Avisar("Use como máximo 3 decimales (gramos).", true);
                else
                {
                    l.Cantidad = c;
                    if (l.Descuento > l.Bruto) l.Descuento = 0;
                    AvisarStock(l);
                }
            }
            else if (col == ColDescuento)
            {
                if (texto.Length == 0) l.Descuento = 0;
                else if (LeerDescuento(texto, l.Bruto, out var monto, out _)) { if (PuedeDescontar()) l.Descuento = monto; }
                else Avisar("Descuento no válido. Use pesos (500) o porcentaje (10%), sin superar el total de la línea.", true);
            }
            PintarFila(fila);
            Refrescar();
        }

        /// <summary>Lee "500" (pesos) o "10%" y lo convierte a pesos. Falla si supera la base.</summary>
        private static bool LeerDescuento(string texto, long sobre, out long monto, out decimal porcentaje)
        {
            monto = 0;
            porcentaje = 0;
            texto = (texto ?? "").Trim();
            if (texto.EndsWith("%"))
            {
                if (!Ui.LeerDecimal(texto.TrimEnd('%'), out porcentaje) || porcentaje > 100) return false;
                monto = (long)Math.Round(sobre * porcentaje / 100m, 0, MidpointRounding.AwayFromZero);
                return true;
            }
            return Ui.LeerPesos(texto, out monto) && monto <= sobre;
        }

        /// <summary>Si el cajero no tiene el permiso, alguien que sí lo tenga autoriza una vez por venta.</summary>
        private bool PuedeDescontar()
        {
            if (Sesion.Usuario.Puede(Permisos.Descuento) || _autoriza != null) return true;
            using (var f = new AutorizarForm(Permisos.Descuento, "Los descuentos los debe autorizar un administrador."))
                if (f.ShowDialog(this) == DialogResult.OK) _autoriza = f.Autoriza;
            return _autoriza != null;
        }

        private void PedirDescuento()
        {
            _grilla.EndEdit();
            if (_grilla.Rows.Count == 0) { Avisar("Primero agregue productos.", true); return; }
            if (!PuedeDescontar()) return;
            long subtotal = Lineas.Sum(l => l.Total);
            using (var f = new Ventana())
            {
                Ui.EstiloDialogo(f, "Descuento general", 420, 170);
                var t = Ui.Tabla(120);
                var txt = Ui.Campo(t, "Descuento:", Ui.Texto(12));
                txt.Text = _descuentoPorcentaje > 0 ? _descuentoPorcentaje.ToString("0.##") + "%" : _descuentoMonto > 0 ? _descuentoMonto.ToString() : "";
                Ui.Completo(t, new Label { Text = "En pesos (500) o en porcentaje (10%). Vacío = sin descuento.", ForeColor = Estilo.TextoSuave, AutoSize = true });
                var ok = Ui.Boton("Aceptar");
                var cancelar = Ui.Boton("Cancelar");
                cancelar.DialogResult = DialogResult.Cancel;
                f.Controls.Add(t);
                f.Controls.Add(Ui.BarraBotones(ok, cancelar));
                f.AcceptButton = ok;
                f.CancelButton = cancelar;
                ok.Click += (s, e) =>
                {
                    long monto = 0;
                    decimal pct = 0;
                    if (txt.Text.Trim().Length > 0 && !LeerDescuento(txt.Text, subtotal, out monto, out pct))
                    {
                        Ui.Aviso(f, "Descuento no válido. Escriba pesos (500) o porcentaje (10%), sin superar el total.");
                        return;
                    }
                    _descuentoPorcentaje = pct;
                    _descuentoMonto = pct > 0 ? 0 : monto;
                    f.DialogResult = DialogResult.OK;
                };
                f.ShowDialog(this);
            }
            Refrescar();
            _txtEscanear.Focus();
        }

        private void ElegirCliente()
        {
            _grilla.EndEdit();
            using (var f = new SelectorClienteForm())
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    _cliente = f.Elegido; // null = venta sin cliente
                    if (!_listaAMano) UsarLista(ListaAutomatica());
                }
            Refrescar();
            _txtEscanear.Focus();
        }

        /// <summary>La que corresponde si nadie elige otra: la del cliente y, si no tiene, la de esta caja.</summary>
        private ListaPrecios ListaAutomatica() => _listas.FirstOrDefault(l => l.Id == _cliente?.ListaId) ?? _listas.FirstOrDefault(l => l.Id == _sesion?.ListaId);

        private void ElegirLista()
        {
            _grilla.EndEdit();
            if (_listas.Count == 0 || !PuedeDescontar()) return;
            var menu = new ContextMenuStrip { Font = Estilo.Subtitulo, ShowImageMargin = false };
            if (Estilo.Oscuro) menu.Renderer = new MenuOscuro();
            foreach (var l in new ListaPrecios[] { null }.Concat(_listas))
            {
                var i = menu.Items.Add((l?.Nombre ?? "Normal").Replace("&", "&&") + (l == _lista ? "  ✔" : ""));
                i.Click += (s, e) =>
                {
                    _listaAMano = l != ListaAutomatica();
                    UsarLista(l);
                    Refrescar();
                    _txtEscanear.Focus();
                };
            }
            menu.Closed += (s, e) => BeginInvoke((Action)menu.Dispose);
            menu.Show(_btnLista, new Point(0, _btnLista.Height));
            menu.Items[0].Select();
        }

        /// <summary>Cambia todos los precios de la venta. Si no se pueden leer los nuevos, todo queda como estaba.</summary>
        private void UsarLista(ListaPrecios lista)
        {
            if (lista == _lista) return;
            var productos = Lineas.Select(l => _origen[l].producto).GroupBy(p => p.Id).Select(g => g.First()).ToDictionary(p => p.Id);
            if (!Ui.Intentar(this, () => PrecioRepo.Cargar(productos.Values, lista?.Id))) return;
            _lista = lista;
            foreach (DataGridViewRow fila in _grilla.Rows)
            {
                var l = (LineaVenta)fila.Tag;
                l.PrecioUnitario = Precios.Calcular(productos[l.ProductoId], _origen[l].pack, lista);
                if (l.Descuento > l.Bruto) l.Descuento = 0;
                PintarFila(fila);
            }
            CargarBotones();
            Avisar(lista == null ? "Se está usando el precio normal." : $"Se está usando la lista \"{lista.Nombre}\".", false);
        }

        private void Quitar()
        {
            if (_grilla.CurrentRow != null) { _origen.Remove((LineaVenta)_grilla.CurrentRow.Tag); _grilla.Rows.Remove(_grilla.CurrentRow); }
            Avisar("", false);
            Refrescar();
            _txtEscanear.Focus();
        }

        // ---------------- Mostrar ----------------
        private void PintarFila(DataGridViewRow fila)
        {
            var l = (LineaVenta)fila.Tag;
            fila.SetValues(l.Descripcion, l.Cantidad == 0 ? "" : l.EsPeso ? l.Cantidad.ToString("0.000") + " kg" : l.Cantidad.ToString("0"),
                Clp.Formatear(l.PrecioUnitario), l.Descuento > 0 ? Clp.Formatear(l.Descuento) : "", Clp.Formatear(l.Total));
            // Verde: se está cobrando menos que el precio normal (oferta o lista)
            fila.Cells[2].Style.ForeColor = _origen.TryGetValue(l, out var o) && l.PrecioUnitario < Precios.Calcular(new Producto { PrecioVenta = o.producto.PrecioVenta, TipoVenta = o.producto.TipoVenta }, o.pack, null) ? Estilo.Ok : Color.Empty;
        }

        private long DescuentoGeneral(long subtotal) => _descuentoPorcentaje > 0
            ? (long)Math.Round(subtotal * _descuentoPorcentaje / 100m, 0, MidpointRounding.AwayFromZero)
            : Math.Min(_descuentoMonto, subtotal);

        private void Refrescar()
        {
            long subtotal = Lineas.Sum(l => l.Total), desc = DescuentoGeneral(subtotal);
            _lblTotal.Text = Clp.Formatear(subtotal - desc);
            _btnLista.Text = $"Precios: {_lista?.Nombre ?? "Normal"} (F7)";
            _lblDetalle.Text = (_preventa != null ? Nombre(_preventa) + "\n" : "") + (_cliente != null ? $"Cliente: {_cliente.Nombre}\n" : "") + (_lista != null ? $"Lista: {_lista.Nombre}\n" : "") + $"{_grilla.Rows.Count} producto(s)" +
                (desc > 0 ? $"\nSubtotal: {Clp.Formatear(subtotal)}\nDescuento{(_descuentoPorcentaje > 0 ? $" {_descuentoPorcentaje:0.##}%" : "")}: {Clp.Formatear(-desc)}" : "");
        }

        private void Avisar(string texto, bool error)
        {
            _lblAviso.Text = texto;
            _lblAviso.ForeColor = error ? Estilo.Error : Estilo.Acento;
            if (error) System.Media.SystemSounds.Exclamation.Play();
        }

        private void AvisarStock(LineaVenta l)
        {
            var pedido = Lineas.Where(x => x.ProductoId == l.ProductoId).Sum(x => x.UnidadesStock);
            if (_stock.TryGetValue(l.ProductoId, out var hay) && pedido > hay)
                Avisar($"Stock insuficiente de \"{l.Descripcion}\": quedan {hay:0.###}.", true);
            else Avisar("", false);
        }

        // ---------------- Preventas, en espera y cotizaciones ----------------
        private static string Nombre(Preventa p) => $"{TiposPreventa.Nombre(p.Tipo)} N° {p.Numero}";

        /// <summary>Quién respalda los descuentos: quien autorizó ahora, el mismo usuario, o quien ya los autorizó en la preventa.</summary>
        private int? AutorizaId => _autoriza?.Id ?? (Sesion.Usuario.Puede(Permisos.Descuento) ? null : _preventa?.DescuentoAutorizaId);

        private void Guardar()
        {
            if (!Completa()) return;
            decimal iva = 19;
            try { iva = decimal.Parse(ConfigNegocio.Obtener("IVA_PORCENTAJE", "19"), System.Globalization.CultureInfo.InvariantCulture); }
            catch (Exception) { } // solo sirve para mostrar; al guardar se avisa si no hay conexión
            var lineas = Lineas.ToList();
            var p = new Preventa
            {
                Id = _preventa?.Id ?? 0, Numero = _preventa?.Numero ?? 0, Version = _preventa?.Version ?? 0, Nota = _preventa?.Nota, IvaPorcentaje = iva,
                Tipo = _preventa?.Tipo ?? (SoloPreventa ? TiposPreventa.Preventa : TiposPreventa.Espera), ValidaHasta = _preventa?.ValidaHasta ?? DateTime.Today,
                ClienteId = _cliente?.Id, ListaId = _lista?.Id, Lineas = lineas, Descuento = DescuentoGeneral(lineas.Sum(l => l.Total)), DescuentoAutorizaId = AutorizaId,
                SesionCajaId = _sesion?.Id
            };
            using (var f = new GuardarPreventaForm(p))
                if (f.ShowDialog(this) != DialogResult.OK) { _txtEscanear.Focus(); return; }
            Limpiar();
            CargarBotones();
            if (p.Tipo == TiposPreventa.Espera) Avisar($"Quedó en espera con el N° {p.Numero}. Para seguirla: Pendientes (F9).", false);
            else GuardarPreventaForm.Mostrar(this, p.Id, recien: true);
            ContarPendientes();
            _txtEscanear.Focus();
        }

        private void VerPendientes()
        {
            _grilla.EndEdit();
            using (var f = new PreventasForm())
                if (f.ShowDialog(this) == DialogResult.OK && PuedeAbrirOtra())
                {
                    Preventa p = null;
                    if (Ui.Intentar(this, () => p = PreventaRepo.Obtener(f.ElegidaId)) && p != null) AbrirPreventa(p);
                }
            ContarPendientes();
            _txtEscanear.Focus();
        }

        private void AbrirNumero(int numero)
        {
            Preventa p = null;
            if (!Ui.Intentar(this, () => p = PreventaRepo.PorNumero(numero))) return;
            _txtEscanear.SelectAll();
            if (p == null) Avisar($"No existe la preventa N° {numero}.", true);
            else if (!p.Pendiente) Avisar($"{Nombre(p)}: {p.Estado.ToLower()}.", true);
            else if (PuedeAbrirOtra()) AbrirPreventa(p);
        }

        private bool PuedeAbrirOtra()
        {
            if (_grilla.Rows.Count == 0) return true;
            if (_preventa != null) return Ui.Confirmar(this, $"¿Dejar {Nombre(_preventa)} y abrir la otra?\n\nSigue pendiente, sin los cambios que le haya hecho ahora.");
            Avisar("Primero cobre la venta actual o guárdela (F8).", true);
            return false;
        }

        /// <summary>Pasa una preventa a la venta. Se respetan sus precios mientras esté vigente; si venció, se usan los de hoy.</summary>
        private void AbrirPreventa(Preventa p)
        {
            var productos = new Dictionary<int, Producto>();
            Cliente cliente = null;
            if (!Ui.Intentar(this, () =>
            {
                foreach (var id in p.Lineas.Select(l => l.ProductoId).Distinct()) productos[id] = ProductoRepo.Obtener(id, _bodegaId);
                PrecioRepo.Cargar(productos.Values, p.ListaId);
                if (p.ClienteId.HasValue) cliente = ClienteRepo.Obtener(p.ClienteId.Value);
                _listas = PrecioRepo.Listas();
            })) return;

            Limpiar();
            _preventa = p;
            _cliente = cliente;
            _lista = _listas.FirstOrDefault(l => l.Id == p.ListaId);
            _listaAMano = _lista != ListaAutomatica();
            _descuentoMonto = p.Descuento;
            var fuera = new List<string>();
            bool cambio = false;
            foreach (var l in p.Lineas)
            {
                var prod = productos[l.ProductoId];
                if (!prod.Activo) { fuera.Add(l.Descripcion); continue; }
                var pack = l.Factor == 1 ? null : prod.Codigos?.FirstOrDefault(c => c.Factor == l.Factor) ?? new ProductoCodigo { Factor = l.Factor };
                if (p.Vencida)
                {
                    long hoy = Precios.Calcular(prod, pack, _lista);
                    if (hoy > 0 && hoy != l.PrecioUnitario) { l.PrecioUnitario = hoy; cambio = true; }
                    if (l.Descuento > l.Bruto) l.Descuento = 0;
                }
                _stock[prod.Id] = prod.Stock;
                _origen[l] = (prod, pack);
                var fila = _grilla.Rows[_grilla.Rows.Add()];
                fila.Tag = l;
                PintarFila(fila);
            }
            CargarBotones();
            Refrescar();
            var falta = Lineas.GroupBy(l => l.ProductoId).FirstOrDefault(g => g.Sum(l => l.UnidadesStock) > _stock[g.Key]);
            if (fuera.Count > 0) Avisar("Se quitó, porque ya no se vende: " + string.Join(", ", fuera), true);
            else if (falta != null) AvisarStock(falta.First());
            else if (cambio) Avisar($"{Nombre(p)} venció el {p.ValidaHasta:dd-MM-yyyy}: se usan los precios de hoy.", true);
            else Avisar(p.Nota == null ? "" : "Nota: " + p.Nota, false);
        }

        /// <summary>Cuántas esperan en la caja, en segundo plano: así aparecen solas las de otros equipos.</summary>
        private async void ContarPendientes()
        {
            if (_contando) return;
            _contando = true;
            int n = -1;
            try { n = await System.Threading.Tasks.Task.Run(() => PreventaRepo.ContarPendientes()); }
            catch (Exception) { } // sin conexión: se avisa al vender
            _contando = false;
            if (n < 0 || IsDisposed) return;
            _btnPendientes.Text = n == 0 ? "Pendientes (F9)" : $"Pendientes: {n} (F9)";
        }

        private void Limpiar()
        {
            _grilla.Rows.Clear();
            _stock.Clear();
            _origen.Clear();
            _preventa = null;
            _cliente = null;
            _lista = ListaAutomatica();
            _listaAMano = false;
            _autoriza = null;
            _descuentoMonto = 0;
            _descuentoPorcentaje = 0;
            Avisar("", false);
            Refrescar();
        }

        // ---------------- Cobrar ----------------
        /// <summary>Que haya productos y todos tengan cantidad.</summary>
        private bool Completa()
        {
            _grilla.EndEdit();
            if (_grilla.Rows.Count == 0) { Avisar("Primero agregue productos.", true); _txtEscanear.Focus(); return false; }
            var sinCantidad = _grilla.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => ((LineaVenta)r.Tag).Cantidad <= 0);
            if (sinCantidad != null)
            {
                _grilla.CurrentCell = sinCantidad.Cells[ColCantidad];
                _grilla.Focus();
                Avisar($"Falta la cantidad de \"{((LineaVenta)sinCantidad.Tag).Descripcion}\".", true);
                return false;
            }
            return true;
        }

        /// <summary>Cortesía: sale del stock, no se cobra y no es una venta.</summary>
        private void Regalar()
        {
            if (SoloPreventa || !Completa()) return;
            var c = new Cortesia
            {
                BodegaId = _bodegaId ?? 0, ClienteId = _cliente?.Id, ClienteNombre = _cliente?.Nombre, PreventaId = _preventa?.Id, PreventaVersion = _preventa?.Version ?? 0,
                Lineas = Lineas.Select(l => new LineaCortesia { ProductoId = l.ProductoId, Descripcion = l.Descripcion, Cantidad = l.UnidadesStock, ValorVenta = l.Bruto }).ToList()
            };
            using (var f = new CortesiaForm(c))
                if (f.ShowDialog(this) != DialogResult.OK) { _txtEscanear.Focus(); return; }
            Limpiar();
            Avisar($"Cortesía N° {c.Folio:000000} guardada.", false);
            Cortesia completa = null;
            DatosNegocio negocio = null;
            if (Ui.Intentar(this, () => { completa = CortesiaRepo.Obtener(c.Id); negocio = ConfigNegocio.Datos(); }))
                using (var f = ComprobanteForm.DeCortesia(completa, negocio)) f.ShowDialog(this);
            CargarBotones();
            ContarPendientes();
            _txtEscanear.Focus();
        }

        private void Cobrar()
        {
            if (!Completa()) return;
            var lineas = Lineas.ToList();
            long subtotal = lineas.Sum(l => l.Total);
            var venta = new Venta { SesionCajaId = _sesion.Id, ClienteId = _cliente?.Id, ListaId = _lista?.Id, Lineas = lineas, Descuento = DescuentoGeneral(subtotal), DescuentoAutorizaId = AutorizaId, PreventaId = _preventa?.Id, PreventaVersion = _preventa?.Version ?? 0 };
            if (subtotal - venta.Descuento <= 0) { Avisar("El total debe ser mayor que $0.", true); return; }

            using (var f = new CobroForm(venta))
                if (f.ShowDialog(this) != DialogResult.OK) { if (f.EsRegalo) Regalar(); _txtEscanear.Focus(); return; }

            // La venta ya quedó guardada: limpiar antes de mostrar el comprobante
            Limpiar();

            Venta completa = null;
            DatosNegocio negocio = null;
            if (Ui.Intentar(this, () => { completa = VentaRepo.Obtener(venta.Id); negocio = ConfigNegocio.Datos(); }) && completa != null)
                using (var f = ComprobanteForm.DeVenta(completa, negocio, recienVendida: true)) f.ShowDialog(this);
            else // se cortó la red después de guardar: que nadie la cobre de nuevo ni se quede sin saber el vuelto
                Ui.Info(this, $"La venta N° {venta.Folio:000000} SÍ quedó guardada.\n\nVuelto: {Clp.Formatear(venta.Vuelto)}\n\nEl comprobante lo puede ver después en Ventas y devoluciones (F4).");
            CargarBotones();
            ContarPendientes();
            _txtEscanear.Focus();
        }
    }

    /// <summary>Cobro con una o varias formas de pago. Calcula el redondeo del efectivo y el vuelto.</summary>
    internal class CobroForm : Ventana
    {
        private readonly Venta _venta;
        private readonly long _total;
        private readonly TextBox _efectivo = Ui.TextoPesos(), _aCredito = Ui.TextoPesos();
        private readonly List<(MedioPago medio, TextBox txt)> _medios = new List<(MedioPago, TextBox)>(); // en el orden de sus teclas: F1, F2...
        private EstadoCredito _cuenta; // del cliente de la venta
        private readonly Label _lblResultado = new Label { Height = 76, Font = Estilo.Fuente(18f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter };
        private readonly Button _btnOk = Ui.Boton("Confirmar (Enter)", 160);
        private bool _sumandoBilletes;
        /// <summary>Se cerró sin cobrar porque lo van a regalar.</summary>
        public bool EsRegalo { get; private set; }

        public CobroForm(Venta venta)
        {
            _venta = venta;
            _total = venta.Lineas.Sum(l => l.Total) - venta.Descuento;
            var medios = new List<MedioPago>();
            Ui.Intentar(this, () => medios = MedioPagoRepo.Listar());
            // Si son muchas, van a la izquierda y el total con los billetes a la derecha: así cabe en pantallas chicas
            bool ancho = medios.Count > 5;
            Ui.EstiloDialogo(this, "Cobrar", ancho ? 940 : 540, ancho ? 500 : 590);

            var t = Ui.Tabla(ancho ? 260 : 215);
            var d = ancho ? Ui.Tabla(100) : t;
            Ui.Completo(d, new Label { Text = Clp.Formatear(_total), Font = Estilo.Fuente(28f, FontStyle.Bold), ForeColor = Estilo.Acento, Height = 56, TextAlign = ContentAlignment.MiddleCenter });
            var fuente = Estilo.Fuente(13f);
            // A crédito: solo con un cliente que tenga; el texto dice por qué no se puede
            if (venta.ClienteId.HasValue) Ui.Intentar(this, () => _cuenta = CreditoRepo.Estado(venta.ClienteId.Value));
            var fila = new TableLayoutPanel { Height = 34, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            fila.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            fila.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            _aCredito.Dock = DockStyle.Fill;
            _aCredito.Enabled = _cuenta?.Limite != null;
            fila.Controls.Add(_aCredito, 0, 0);
            fila.Controls.Add(new Label
            {
                Dock = DockStyle.Fill, Font = Estilo.Chica, ForeColor = _cuenta?.Vencido > 0 ? Estilo.Error : Estilo.TextoSuave, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
                Text = _cuenta == null ? "Elija antes el cliente (F6)" : _cuenta.Limite == null ? "Este cliente no tiene crédito"
                    : $"Debe {Clp.Formatear(_cuenta.Deuda)}" + (_cuenta.Vencido > 0 ? $" ({Clp.Formatear(_cuenta.Vencido)} atrasado)" : $" de {Clp.Formatear(_cuenta.Limite.Value)}")
            }, 1, 0);
            foreach (var m in medios)
            {
                bool aCredito = m.Codigo == MediosPago.ACredito, efectivo = m.Codigo == MediosPago.Efectivo;
                var txt = efectivo ? _efectivo : aCredito ? _aCredito : Ui.TextoPesos();
                txt.Font = fuente;
                _medios.Add((m, txt));
                Ui.Campo<Control>(t, "", aCredito ? (Control)fila : txt);
                var etiqueta = t.GetControlFromPosition(0, t.RowCount - 1);
                etiqueta.AutoSize = false; // un nombre largo se corta con "..."
                etiqueta.Height = 24;
                etiqueta.Anchor = AnchorStyles.Left | AnchorStyles.Right;
                ((Label)etiqueta).AutoEllipsis = true;
                ((Label)etiqueta).UseMnemonic = false;
                ((Label)etiqueta).TextAlign = ContentAlignment.MiddleLeft;
                etiqueta.Margin = new Padding(3, 0, 3, 0);
                etiqueta.Text = $"F{_medios.Count}  {(efectivo ? "Efectivo recibido" : m.Nombre)}";
                txt.TextChanged += (s, e) => Calcular(out _);
                txt.Enter += (s, e) => BeginInvoke((Action)txt.SelectAll);
            }
            // Se toca cada billete que entrega el cliente y se van sumando. Escribir el monto a mano empieza de nuevo.
            var billetes = new TableLayoutPanel { Height = 84, ColumnCount = 4, RowCount = 2 };
            for (int i = 0; i < 4; i++) billetes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            for (int i = 0; i < 2; i++) billetes.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            void Billete(string texto, Action accion)
            {
                var b = new BotonKexi(texto, 0) { Dock = DockStyle.Fill, Margin = new Padding(3), TabStop = false, Font = Estilo.Subtitulo };
                b.Click += (s, e) => accion();
                billetes.Controls.Add(b);
            }
            Billete("Exacto", () => Poner(_efectivo, AEfectivo()));
            foreach (var b in new long[] { 1000, 2000, 5000, 10000, 20000 })
                Billete(Clp.Formatear(b), () =>
                {
                    long antes = _sumandoBilletes ? Valor(_efectivo) : 0;
                    Poner(_efectivo, antes + b);
                    _sumandoBilletes = true;
                });
            Billete("Borrar", () => { _efectivo.Clear(); _efectivo.Focus(); });
            _efectivo.TextChanged += (s, e) => _sumandoBilletes = false;
            Ui.Completo(d, billetes);
            Ui.Completo(d, _lblResultado);

            var btnCancelar = Ui.Boton("Volver (Esc)");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            if (ancho)
            {
                Ui.Completo(t, new Label { AutoSize = true }); // la última fila se estira
                Ui.Completo(d, new Label { AutoSize = true });
                d.Dock = DockStyle.Right;
                d.Width = 400;
                Controls.Add(d);
            }
            var btnRegalar = Ui.Boton("Regalar (F10)", 130);
            btnRegalar.Click += (s, e) => { EsRegalo = true; DialogResult = DialogResult.Cancel; };
            Controls.Add(Ui.BarraBotones(_btnOk, btnCancelar, btnRegalar));
            AcceptButton = _btnOk;
            CancelButton = btnCancelar;
            _btnOk.Click += (s, e) => Confirmar();
            Shown += (s, e) => _efectivo.Focus();
            Calcular(out _);
        }

        private static long Valor(TextBox t) => Ui.LeerPesos(t.Text, out var v) ? v : 0;
        private long Otros => _medios.Where(m => m.txt != _efectivo).Sum(m => Valor(m.txt));
        private long AEfectivo() => Math.Max(0, Clp.RedondearEfectivo(_total - Otros));

        private static void Poner(TextBox t, long monto)
        {
            t.Text = monto.ToString();
            t.Focus();
        }

        /// <summary>F1 a F9: pagar todo con esa forma de pago (en efectivo, el monto exacto redondeado).</summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.F10) { EsRegalo = true; DialogResult = DialogResult.Cancel; return true; }
            int i = tecla - Keys.F1;
            var destino = i >= 0 && i < _medios.Count ? _medios[i].txt : null;
            if (destino == null || !destino.Enabled) return base.ProcessCmdKey(ref msg, tecla);
            foreach (var (_, t) in _medios) if (t != destino) t.Clear();
            Poner(destino, destino == _efectivo ? AEfectivo() : _total);
            return true;
        }

        /// <summary>Muestra el vuelto o lo que falta. Devuelve true, con los pagos armados, si ya se puede confirmar.</summary>
        private bool Calcular(out List<PagoVenta> pagos)
        {
            pagos = new List<PagoVenta>();
            long otros = Otros, recibido = Valor(_efectivo), aPagar = AEfectivo();
            string texto;
            bool ok = false;
            if (otros > _total) texto = "Lo que no es efectivo supera\nel total por " + Clp.Formatear(otros - _total);
            else if (recibido > 0 && aPagar == 0) texto = "Ya está pagado: borre el efectivo";
            else if (recibido < aPagar) texto = "Falta " + Clp.Formatear(aPagar - recibido) + (aPagar != _total - otros ? "\n(en efectivo, redondeado a $10)" : "");
            else
            {
                ok = true;
                texto = recibido > aPagar ? "Vuelto " + Clp.Formatear(recibido - aPagar) : "Pago exacto";
                if (aPagar > 0) pagos.Add(new PagoVenta { MedioPago = MediosPago.Efectivo, Monto = aPagar, Recibido = recibido });
                foreach (var (medio, txt) in _medios)
                    if (txt != _efectivo && Valor(txt) > 0) pagos.Add(new PagoVenta { MedioPago = medio.Codigo, Monto = Valor(txt) });
            }
            _lblResultado.Text = texto;
            _lblResultado.ForeColor = ok ? Estilo.Ok : Estilo.Error;
            _btnOk.Enabled = ok;
            return ok;
        }

        private void Confirmar()
        {
            if (!Calcular(out var pagos)) return;
            // Un "vuelto" enorme casi siempre es un código escaneado en la casilla del efectivo
            long recibido = Valor(_efectivo);
            if (recibido > _total + 100_000 && !Ui.Confirmar(this, $"¿Seguro que recibió {Clp.Formatear(recibido)} en efectivo?")) return;
            _venta.CreditoAutorizaId = null;
            var problema = Valor(_aCredito) == 0 ? null : CreditoRepo.Problema(_cuenta, Valor(_aCredito));
            if (problema != null)
            {
                if (Sesion.Usuario.Puede(Permisos.Credito)) { if (!Ui.Confirmar(this, problema + "\n\n¿Venderle a crédito igual?")) return; }
                else
                    using (var f = new AutorizarForm(Permisos.Credito, problema))
                    {
                        if (f.ShowDialog(this) != DialogResult.OK) return;
                        _venta.CreditoAutorizaId = f.Autoriza.Id;
                    }
            }
            _venta.Pagos = pagos;
            _btnOk.Enabled = false; // evita cobrar dos veces con doble Enter
            if (Ui.Intentar(this, () => VentaRepo.Registrar(_venta, Sesion.Usuario.Id))) DialogResult = DialogResult.OK;
            else _btnOk.Enabled = true;
        }
    }
}
