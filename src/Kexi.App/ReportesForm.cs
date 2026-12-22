using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    internal enum TipoReporte { Ventas, MediosDePago, ProductosMasVendidos, ValorInventario, Creditos, Mermas, Cortesias, Auditoria }

    /// <summary>Muestra un reporte, permite ordenarlo con un clic en el título y exportarlo a Excel.</summary>
    internal class ReportesForm : Ventana
    {
        private TipoReporte _tipo;
        private readonly ComboBox _cboPeriodo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130, Margin = new Padding(3, 5, 8, 3) };
        private readonly DateTimePicker _desde = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 110, Margin = new Padding(3, 5, 8, 3) };
        private readonly DateTimePicker _hasta = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 110, Margin = new Padding(3, 5, 8, 3) };
        private readonly FlowLayoutPanel _panelFechas = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        private readonly ComboBox _cboGrupo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130, Margin = new Padding(3, 5, 8, 3) };
        private readonly ComboBox _cboUsuario = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130, Margin = new Padding(3, 5, 8, 3) };
        private readonly ComboBox _cboPor = new ComboBox { MaxDropDownItems = 15, DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Margin = new Padding(3, 5, 8, 3) };
        private readonly FlowLayoutPanel _panelPor = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        private readonly FlowLayoutPanel _panelAuditoria = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly Label _lblNotas = new Label { Dock = DockStyle.Bottom, Height = 76, ForeColor = Estilo.TextoSuave, Padding = new Padding(12, 8, 12, 0) };
        private readonly Timer _espera = new Timer { Interval = 400 }; // no recalcula con cada tecla al escribir la fecha
        private Reporte _reporte;
        private List<object[]> _filas = new List<object[]>();
        private int _ordenCol = -1;
        private bool _ordenDesc, _cambiandoFechas;

        public ReportesForm(TipoReporte tipo)
        {
            Text = "Reportes";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1180, 680);
            MinimumSize = new Size(1000, 450);
            ShowInTaskbar = false;
            BackColor = Estilo.Fondo;

            _cboPeriodo.Items.AddRange(new object[] { "Hoy", "Ayer", "Últimos 7 días", "Este mes", "Mes pasado", "Este año", "Otras fechas" });
            _panelFechas.Controls.AddRange(new Control[] { Etiqueta("Período:"), _cboPeriodo, Etiqueta("Desde:"), _desde, Etiqueta("Hasta:"), _hasta });
            _cboPor.Items.AddRange(new object[] { "Día", "Cajero", "Vendedor", "Hora", "Día de la semana", "Bodega", "Lista de precios", "Cliente", "Categoría", "Proveedor", "Caja" }); // después de "Día", en el orden de AgruparVentas
            _cboPor.SelectedIndex = 0;
            _panelPor.Controls.AddRange(new Control[] { Etiqueta("Por:"), _cboPor });
            _panelAuditoria.Controls.AddRange(new Control[] { Etiqueta("Ver:"), _cboGrupo, Etiqueta("De:"), _cboUsuario });
            _cboGrupo.Items.AddRange(AuditoriaRepo.Grupos.Select(g => (object)g.nombre).ToArray());
            _cboUsuario.Items.Add(new Opcion(null, "Todos"));
            Ui.Intentar(this, () => { foreach (var u in UsuarioRepo.Listar()) _cboUsuario.Items.Add(new Opcion(u.Id, u.Nombre)); });
            _cboGrupo.SelectedIndex = _cboUsuario.SelectedIndex = 0;
            // Con letra grande en una pantalla chica, los filtros que no caben pasan a otra línea
            var arriba = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, MinimumSize = new Size(0, 46), Padding = new Padding(10, 4, 10, 4) };
            arriba.Controls.AddRange(new Control[] { _panelPor, _panelFechas, _panelAuditoria });

            _grilla.ColumnHeadersHeight = Estilo.Px(44); // caben títulos de dos líneas
            _grilla.VirtualMode = true; // rápido aunque haya miles de productos
            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            var btnExcel = Ui.Boton("Guardar en Excel (F6)", 180);
            btnCerrar.Click += (s, e) => Close();
            btnExcel.Click += (s, e) => GuardarExcel();
            Controls.Add(_grilla);
            Controls.Add(arriba);
            Controls.Add(_lblNotas);
            Controls.Add(Ui.BarraBotones(btnCerrar, btnExcel));

            _tipo = tipo;
            _cboPeriodo.SelectedIndex = tipo == TipoReporte.Auditoria ? 2 : 3;
            PonerFechas();
            _cboPor.SelectedIndexChanged += (s, e) => Cargar();
            _cboGrupo.SelectedIndexChanged += (s, e) => Cargar();
            _cboUsuario.SelectedIndexChanged += (s, e) => Cargar();
            _cboPeriodo.SelectedIndexChanged += (s, e) => { if (!_cambiandoFechas) { PonerFechas(); Cargar(); } };
            _desde.ValueChanged += FechaCambiada;
            _hasta.ValueChanged += FechaCambiada;
            _espera.Tick += (s, e) => Cargar();
            _grilla.CellValueNeeded += (s, e) => e.Value = Mostrar(e.RowIndex, e.ColumnIndex);
            _grilla.CellFormatting += Pintar;
            _grilla.ColumnHeaderMouseClick += (s, e) => Ordenar(e.ColumnIndex);
            Load += (s, e) => Cargar();
            Shown += (s, e) => _grilla.Focus();
            FormClosed += (s, e) => _espera.Dispose();
        }

        /// <summary>Cambia de reporte sin perder las fechas elegidas.</summary>
        public void Ver(TipoReporte tipo)
        {
            _tipo = tipo;
            Cargar();
            _grilla.Focus();
        }

        private static Label Etiqueta(string t) => new Label { Text = t, AutoSize = true, Margin = new Padding(3, 9, 3, 3) };

        private void PonerFechas()
        {
            var hoy = DateTime.Today;
            var mes = new DateTime(hoy.Year, hoy.Month, 1);
            DateTime d, h = hoy;
            switch (_cboPeriodo.SelectedIndex)
            {
                case 0: d = hoy; break;
                case 1: d = h = hoy.AddDays(-1); break;
                case 2: d = hoy.AddDays(-6); break;
                case 3: d = mes; break;
                case 4: d = mes.AddMonths(-1); h = mes.AddDays(-1); break;
                case 5: d = new DateTime(hoy.Year, 1, 1); break;
                default: return; // otras fechas: las elige la persona
            }
            _cambiandoFechas = true;
            _desde.Value = d;
            _hasta.Value = h;
            _cambiandoFechas = false;
        }

        private void FechaCambiada(object sender, EventArgs e)
        {
            if (_cambiandoFechas) return;
            _cambiandoFechas = true;
            _cboPeriodo.SelectedIndex = 6;
            _cambiandoFechas = false;
            _espera.Stop();
            _espera.Start();
        }

        private void Cargar()
        {
            _espera.Stop();
            var tipo = _tipo;
            _panelFechas.Visible = tipo != TipoReporte.ValorInventario && tipo != TipoReporte.Creditos;
            _panelPor.Visible = tipo == TipoReporte.Ventas;
            _panelAuditoria.Visible = tipo == TipoReporte.Auditoria;
            Reporte r = null;
            Ui.Intentar(this, () =>
            {
                r = tipo == TipoReporte.Ventas && _cboPor.SelectedIndex == 0 ? ReporteRepo.VentasPorDia(_desde.Value, _hasta.Value)
                    : tipo == TipoReporte.Ventas ? ReporteRepo.VentasPor((AgruparVentas)(_cboPor.SelectedIndex - 1), _desde.Value, _hasta.Value)
                    : tipo == TipoReporte.MediosDePago ? ReporteRepo.MediosDePago(_desde.Value, _hasta.Value)
                    : tipo == TipoReporte.Creditos ? ReporteRepo.Creditos()
                    : tipo == TipoReporte.ProductosMasVendidos ? ReporteRepo.ProductosMasVendidos(_desde.Value, _hasta.Value)
                    : tipo == TipoReporte.ValorInventario ? ReporteRepo.ValorInventario()
                    : tipo == TipoReporte.Mermas ? ReporteRepo.Mermas(_desde.Value, _hasta.Value)
                    : tipo == TipoReporte.Cortesias ? ReporteRepo.Cortesias(_desde.Value, _hasta.Value)
                    : AuditoriaRepo.Reporte(_desde.Value, _hasta.Value, AuditoriaRepo.Grupos[_cboGrupo.SelectedIndex].codigo, (_cboUsuario.SelectedItem as Opcion)?.Id);
            });
            _reporte = null; // mientras se vacía, la tabla no debe pedir filas del reporte nuevo
            _ordenCol = -1;
            _grilla.RowCount = 0;
            _grilla.Columns.Clear();
            _reporte = r; // si falló, no deja en pantalla números de otras fechas
            _filas = r?.Filas.ToList() ?? new List<object[]>();
            _lblNotas.Text = r == null ? "" : string.Join("\n", r.Notas);
            if (r == null) return;
            foreach (var c in r.Columnas)
            {
                var col = new DataGridViewTextBoxColumn { HeaderText = c.Titulo, FillWeight = c.Ancho + 3, SortMode = DataGridViewColumnSortMode.Programmatic };
                // Que no se corte ninguna palabra del título, ni códigos, fechas o montos
                var dato = c.Titulo == "Código" ? "0000000000000" : c.Tipo == TipoColumna.FechaHora ? "00-00-0000 00:00" : c.Tipo == TipoColumna.Fecha ? "mié. 00-00-0000" : c.Tipo == TipoColumna.Pesos ? "$9.999.999" : "";
                int titulo = c.Titulo.Split(' ').Max(p => TextRenderer.MeasureText(p, Estilo.Negrita).Width);
                col.MinimumWidth = Math.Max(titulo, TextRenderer.MeasureText(dato, Estilo.Normal).Width) + Estilo.Px(8);
                if (!EsTexto(c.Tipo)) col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                _grilla.Columns.Add(col);
            }
            _grilla.RowCount = _filas.Count + (r.Totales == null ? 0 : 1); // la última fila es el total
        }

        private static bool EsTexto(TipoColumna t) => t == TipoColumna.Texto || t == TipoColumna.Fecha || t == TipoColumna.FechaHora;

        private object[] Fila(int i) => i < _filas.Count ? _filas[i] : _reporte.Totales;

        private string Mostrar(int fila, int col)
        {
            if (_reporte == null || fila >= _grilla.RowCount) return "";
            var v = Fila(fila)[col];
            if (v == null) return "";
            if (v is string s) return s;
            switch (_reporte.Columnas[col].Tipo)
            {
                case TipoColumna.Fecha: return ((DateTime)v).ToString("ddd dd-MM-yyyy");
                case TipoColumna.FechaHora: return ((DateTime)v).ToString("dd-MM-yyyy HH:mm");
                case TipoColumna.Pesos: return Clp.Formatear((long)v);
                case TipoColumna.Porcentaje: return ((decimal)v).ToString("0.0%");
                case TipoColumna.Cantidad: return ((decimal)v).ToString("#,##0.###");
                default: return v.ToString();
            }
        }

        private void Pintar(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (_reporte == null || e.RowIndex >= _grilla.RowCount) return;
            if (e.RowIndex == _filas.Count)
            {
                e.CellStyle.Font = Estilo.Negrita;
                e.CellStyle.BackColor = Estilo.Suave;
            }
            var v = Fila(e.RowIndex)[e.ColumnIndex];
            if ((v is long l && l < 0) || (v is decimal d && d < 0)) e.CellStyle.ForeColor = Estilo.Error;
        }

        private void Ordenar(int col)
        {
            if (_reporte == null) return;
            var tipo = _reporte.Columnas[col].Tipo;
            // Primer clic: textos y fechas de menor a mayor; números, el más grande primero
            _ordenDesc = _ordenCol == col ? !_ordenDesc : !EsTexto(tipo);
            _ordenCol = col;
            var conValor = _reporte.Filas.Where(f => f[col] != null);
            Comparer<object> comparar = tipo == TipoColumna.Texto
                ? Comparer<object>.Create((a, b) => string.Compare((string)a, (string)b, StringComparison.CurrentCultureIgnoreCase))
                : Comparer<object>.Default;
            _filas = (_ordenDesc ? conValor.OrderByDescending(f => f[col], comparar) : conValor.OrderBy(f => f[col], comparar))
                .Concat(_reporte.Filas.Where(f => f[col] == null)).ToList(); // los vacíos, siempre al final
            foreach (DataGridViewColumn c in _grilla.Columns)
                c.HeaderCell.SortGlyphDirection = c.Index != col ? SortOrder.None : _ordenDesc ? SortOrder.Descending : SortOrder.Ascending;
            _grilla.Invalidate();
        }

        private void GuardarExcel()
        {
            if (_espera.Enabled) Cargar();
            if (_reporte == null) return;
            if (_reporte.Filas.Count == 0) { Ui.Aviso(this, "No hay datos para guardar en esas fechas."); return; }
            var fechas = !_panelFechas.Visible ? $"{DateTime.Today:yyyy-MM-dd}"
                : _desde.Value.Date == _hasta.Value.Date ? $"{_desde.Value:yyyy-MM-dd}" : $"{_desde.Value:yyyy-MM-dd} a {_hasta.Value:yyyy-MM-dd}";
            using (var d = new SaveFileDialog
            {
                Title = "Guardar reporte en Excel", Filter = "Libro de Excel (*.xlsx)|*.xlsx", DefaultExt = "xlsx", FileName = $"{_reporte.Titulo} {fechas}.xlsx"
            })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                // Se guarda en el mismo orden que se ve en pantalla
                var copia = new Reporte { Titulo = _reporte.Titulo, Periodo = _reporte.Periodo, Totales = _reporte.Totales };
                copia.Columnas.AddRange(_reporte.Columnas);
                copia.Filas.AddRange(_filas);
                copia.Notas.AddRange(_reporte.Notas);
                if (!Ui.Intentar(this, () => ExcelReporte.Guardar(copia, d.FileName))) return;
                if (!Ui.Confirmar(this, $"Reporte guardado: {Path.GetFileName(d.FileName)}\n\n¿Quiere abrirlo ahora?")) return;
                try { Process.Start(d.FileName); }
                catch (Exception) { Ui.Aviso(this, "Este equipo no tiene un programa para abrir archivos de Excel. El archivo quedó guardado igual."); }
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Escape) { Close(); return true; }
            if (tecla == Keys.F6) { GuardarExcel(); return true; }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }
}
