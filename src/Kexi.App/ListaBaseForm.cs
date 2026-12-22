using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Kexi.App
{
    /// <summary>Columna de una grilla de listado.</summary>
    internal class Columna<T>
    {
        public string Titulo;
        public Func<T, object> Valor;
        public float Peso = 100;
        public bool Derecha;
        public Columna(string titulo, Func<T, object> valor, float peso = 100, bool derecha = false)
        {
            Titulo = titulo; Valor = valor; Peso = peso; Derecha = derecha;
        }
    }

    /// <summary>
    /// Ventana de listado reutilizable: buscador, grilla y botones Nuevo / Editar / Activar-Desactivar.
    /// Teclas: escribir = buscar, Enter = editar, Insert o Ctrl+N = nuevo, Supr = activar/desactivar, Esc = cerrar.
    /// </summary>
    internal abstract class ListaBaseForm<T> : Ventana where T : class
    {
        protected readonly TextBox TxtBuscar = new TextBox { MaxLength = 150 };
        protected readonly CheckBox ChkInactivos = new CheckBox { Text = "Mostrar inactivos", AutoSize = true, Margin = new Padding(12, 6, 3, 3) };
        protected readonly DataGridView Grilla = Ui.Grilla();
        protected readonly FlowLayoutPanel PanelFiltros = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(10, 8, 10, 4), WrapContents = false };
        private readonly Label _lblTotal = new Label { AutoSize = true, ForeColor = Estilo.TextoSuave, Margin = new Padding(16, 8, 3, 3) };
        private readonly Button _btnNuevo = Ui.Boton("Nuevo (Ins)");
        private readonly Button _btnEditar = Ui.Boton("Editar (Enter)");
        private readonly Button _btnActivo = Ui.Boton("Desactivar (Supr)", 150);
        private readonly Timer _timerBusqueda = new Timer { Interval = 250 };
        private List<T> _items = new List<T>();
        private readonly FlowLayoutPanel _barra;
        private readonly List<Columna<T>> _columnas = new List<Columna<T>>();

        protected ListaBaseForm(string titulo, bool puedeEditar)
        {
            Text = titulo;
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1000, 640);
            MinimumSize = new Size(700, 400);
            ShowInTaskbar = false;
            KeyPreview = true;
            BackColor = Estilo.Fondo;

            PanelFiltros.Controls.Add(new Label { Text = "Buscar:", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
            TxtBuscar.Width = 320;
            PanelFiltros.Controls.Add(TxtBuscar);
            PanelFiltros.Controls.Add(ChkInactivos);

            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            btnCerrar.Click += (s, e) => Close();
            var barra = puedeEditar ? Ui.BarraBotones(btnCerrar, _btnActivo, _btnEditar, _btnNuevo) : Ui.BarraBotones(btnCerrar);
            barra.FlowDirection = FlowDirection.RightToLeft;
            barra.Controls.Add(_lblTotal);
            _barra = barra;

            Controls.Add(Grilla);
            Controls.Add(PanelFiltros);
            Controls.Add(barra);

            _timerBusqueda.Tick += (s, e) => { _timerBusqueda.Stop(); Recargar(); };
            TxtBuscar.TextChanged += (s, e) => { _timerBusqueda.Stop(); _timerBusqueda.Start(); };
            ChkInactivos.CheckedChanged += (s, e) => Recargar();
            Grilla.SelectionChanged += (s, e) => ActualizarBotonActivo();
            Grilla.CellFormatting += FormatearFila;

            if (puedeEditar)
            {
                _btnNuevo.Click += (s, e) => { if (Nuevo()) Recargar(); };
                _btnEditar.Click += (s, e) => EditarSeleccionado();
                _btnActivo.Click += (s, e) => CambiarActivoSeleccionado();
                Grilla.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) EditarSeleccionado(); };
            }

            KeyDown += (s, e) => TeclaPresionada(e, puedeEditar);
            Load += (s, e) => { ConstruirColumnas(); Recargar(); };
            Shown += (s, e) => { AjustarBusqueda(); TxtBuscar.Focus(); };
            Resize += (s, e) => { if (Visible) AjustarBusqueda(); };
            FormClosed += (s, e) => _timerBusqueda.Dispose();
        }

        /// <summary>Con letra grande en una pantalla chica se achica la casilla de búsqueda, para que quepa el resto de la fila.</summary>
        private void AjustarBusqueda()
        {
            int otros = PanelFiltros.Controls.Cast<Control>().Where(c => c != TxtBuscar && c.Visible).Sum(c => c.Width + c.Margin.Horizontal);
            int libre = PanelFiltros.ClientSize.Width - PanelFiltros.Padding.Horizontal - otros - TxtBuscar.Margin.Horizontal;
            TxtBuscar.Width = Math.Max(Estilo.Px(120), Math.Min(Estilo.Px(320), libre));
        }

        /// <summary>Botón propio de un listado, a la izquierda de los demás.</summary>
        protected void AgregarBoton(Button b)
        {
            _barra.Controls.Add(b);
            _barra.Controls.SetChildIndex(b, _barra.Controls.GetChildIndex(_lblTotal));
        }

        // ---- Lo que define cada listado ----
        protected abstract IEnumerable<Columna<T>> Columnas();
        protected abstract List<T> Cargar(string filtro, bool incluirInactivos);
        protected abstract bool Nuevo();
        protected abstract bool Editar(T item);
        protected abstract bool EsActivo(T item);
        protected abstract void CambiarActivo(T item, bool activo);
        protected virtual string Descripcion(T item) => item.ToString();

        protected T Seleccionado =>
            Grilla.CurrentRow != null && Grilla.CurrentRow.Index < _items.Count ? _items[Grilla.CurrentRow.Index] : null;

        private void ConstruirColumnas()
        {
            Grilla.Columns.Clear();
            foreach (var c in Columnas())
            {
                _columnas.Add(c);
                var col = new DataGridViewTextBoxColumn { HeaderText = c.Titulo, FillWeight = c.Peso, SortMode = DataGridViewColumnSortMode.NotSortable };
                if (c.Derecha) col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                Grilla.Columns.Add(col);
            }
        }

        protected void Recargar(T seleccionar = null)
        {
            var anterior = seleccionar ?? Seleccionado;
            List<T> nuevos = null;
            if (!Ui.Intentar(this, () => nuevos = Cargar(TxtBuscar.Text.Trim(), ChkInactivos.Checked))) return;
            _items = nuevos;

            Grilla.SuspendLayout();
            Grilla.Rows.Clear();
            foreach (var item in _items)
            {
                var valores = new object[_columnas.Count];
                for (int i = 0; i < _columnas.Count; i++) valores[i] = _columnas[i].Valor(item);
                Grilla.Rows.Add(valores);
            }
            Grilla.ResumeLayout();
            _lblTotal.Text = $"{_items.Count} registro(s)";

            int idx = anterior == null ? -1 : _items.FindIndex(x => MismoItem(x, anterior));
            if (idx >= 0 && Grilla.Rows.Count > idx) Grilla.CurrentCell = Grilla.Rows[idx].Cells[0];
            ActualizarBotonActivo();
        }

        /// <summary>Para mantener seleccionada la misma fila después de recargar.</summary>
        protected abstract bool MismoItem(T a, T b);

        private void EditarSeleccionado()
        {
            var item = Seleccionado;
            if (item != null && Editar(item)) Recargar(item);
        }

        private void CambiarActivoSeleccionado()
        {
            var item = Seleccionado;
            if (item == null) return;
            bool activar = !EsActivo(item);
            var pregunta = activar ? $"¿Activar \"{Descripcion(item)}\"?" : $"¿Desactivar \"{Descripcion(item)}\"?\n\nNo se borra: queda en el historial y se puede volver a activar.";
            if (!Ui.Confirmar(this, pregunta)) return;
            if (Ui.Intentar(this, () => CambiarActivo(item, activar))) Recargar(item);
        }

        private void ActualizarBotonActivo()
        {
            var item = Seleccionado;
            _btnEditar.Enabled = _btnActivo.Enabled = item != null;
            if (item != null) _btnActivo.Text = EsActivo(item) ? "Desactivar (Supr)" : "Activar (Supr)";
        }

        private void FormatearFila(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _items.Count) return;
            if (!EsActivo(_items[e.RowIndex])) e.CellStyle.ForeColor = Estilo.Apagado;
            else FormatearCelda(_items[e.RowIndex], e);
        }

        /// <summary>Permite resaltar celdas (ej: stock bajo en rojo).</summary>
        protected virtual void FormatearCelda(T item, DataGridViewCellFormattingEventArgs e) { }

        private void TeclaPresionada(KeyEventArgs e, bool puedeEditar)
        {
            if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; return; }
            // El lector de códigos escribe muy rápido y envía Enter: buscar de inmediato, sin esperar
            if (e.KeyCode == Keys.Enter && _timerBusqueda.Enabled) { _timerBusqueda.Stop(); Recargar(); }
            if (e.KeyCode == Keys.Down && TxtBuscar.Focused && Grilla.Rows.Count > 0) { Grilla.Focus(); e.Handled = true; return; }
            if (!puedeEditar) return;
            if (e.KeyCode == Keys.Insert || (e.Control && e.KeyCode == Keys.N)) { _btnNuevo.PerformClick(); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter && Seleccionado != null) { EditarSeleccionado(); e.Handled = e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Delete && Grilla.Focused) { CambiarActivoSeleccionado(); e.Handled = true; }
        }
    }
}
