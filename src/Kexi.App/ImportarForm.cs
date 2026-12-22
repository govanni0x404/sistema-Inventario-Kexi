using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Carga productos desde Excel. Muestra lo que va a pasar con cada fila antes de guardar nada.</summary>
    internal class ImportarForm : Ventana
    {
        private readonly ConfigEquipo _cfg;
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly Label _lblResumen = new Label { Dock = DockStyle.Top, Height = 32, UseMnemonic = false, Font = Estilo.Negrita, Padding = new Padding(12, 6, 12, 0) };
        private readonly Label _lblAyuda = new Label { Dock = DockStyle.Top, Height = 84, UseMnemonic = false, ForeColor = Estilo.TextoSuave, Padding = new Padding(12, 2, 12, 0) };
        private readonly ComboBox _cboVer = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Margin = new Padding(3, 7, 3, 3) };
        private readonly ProgressBar _barra = new ProgressBar { Dock = DockStyle.Bottom, Height = 18, Visible = false };
        private readonly Button _btnElegir = Ui.Boton("Elegir archivo... (F2)", 180), _btnPlantilla = Ui.Boton("Crear plantilla vacía...", 180),
            _btnImportar = Ui.Boton("Importar (F6)", 190), _btnCerrar = Ui.Boton("Cerrar (Esc)");
        private PlanillaProductos _planilla;
        private List<FilaImportacion> _visibles = new List<FilaImportacion>();
        private string _ruta;
        private bool _ocupado;

        private const string Ayuda = "1. Use su propia planilla de Excel, o cree la plantilla vacía y llénela.\n" +
            "2. Elija el archivo: Kexi le muestra qué hará con cada producto, sin guardar nada todavía.\n3. Revise la lista y presione Importar.";

        public ImportarForm(ConfigEquipo cfg)
        {
            _cfg = cfg;
            Text = "Importar productos desde Excel";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1180, 680);
            MinimumSize = new Size(900, 480);
            ShowInTaskbar = false;
            BackColor = Estilo.Fondo;

            _cboVer.Items.AddRange(new object[] { "Todas las filas", "Solo con errores", "Solo nuevos", "Solo los que cambian" });
            _cboVer.SelectedIndex = 0;
            var arriba = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(6, 4, 10, 4), WrapContents = false };
            arriba.Controls.AddRange(new Control[] { _btnElegir, _btnPlantilla, new Label { Text = "Ver:", AutoSize = true, Margin = new Padding(20, 11, 3, 3) }, _cboVer });

            foreach (var (titulo, peso, derecha) in new[] { ("Fila", 40f, true), ("Qué hará", 80f, false), ("Código de barras", 105f, false), ("Nombre", 210f, false),
                ("Precio", 70f, true), ("Costo", 70f, true), ("Stock", 60f, true), ("Detalle", 300f, false) })
            {
                var col = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable };
                if (derecha) col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                _grilla.Columns.Add(col);
            }
            _grilla.VirtualMode = true; // rápido aunque haya miles de filas
            _grilla.ShowCellToolTips = true;

            Controls.Add(_grilla);
            Controls.Add(_lblAyuda);
            Controls.Add(_lblResumen);
            Controls.Add(arriba);
            Controls.Add(_barra);
            Controls.Add(Ui.BarraBotones(_btnCerrar, _btnImportar));
            Mostrar();

            _btnElegir.Click += (s, e) => Elegir();
            _btnPlantilla.Click += (s, e) => GuardarPlanilla(this, LectorProductos.Plantilla, "Plantilla productos Kexi.xlsx");
            _btnImportar.Click += (s, e) => Importar();
            _btnCerrar.Click += (s, e) => Close();
            _cboVer.SelectedIndexChanged += (s, e) => Mostrar();
            _grilla.CellValueNeeded += (s, e) => e.Value = e.RowIndex < _visibles.Count ? Valor(_visibles[e.RowIndex], e.ColumnIndex) : "";
            _grilla.CellToolTipTextNeeded += (s, e) => { if (e.RowIndex >= 0 && e.RowIndex < _visibles.Count && e.ColumnIndex == 7) e.ToolTipText = _visibles[e.RowIndex].Detalle; };
            _grilla.CellFormatting += Pintar;
            FormClosing += (s, e) => { if (_ocupado) e.Cancel = true; }; // no dejar la importación a medias
        }

        private static string Valor(FilaImportacion f, int col)
        {
            switch (col)
            {
                case 0: return f.Fila.ToString();
                case 1: return f.Estado == EstadoImportacion.Nuevo ? "Crear" : f.Estado == EstadoImportacion.Actualiza ? "Actualizar" : f.Estado == EstadoImportacion.SinCambios ? "Nada (igual)" : "Error: se salta";
                case 2: return f.CodigoBarras.Length > 0 ? f.CodigoBarras : f.Estado == EstadoImportacion.Nuevo ? "(automático)" : "";
                case 3: return f.Nombre;
                case 4: return f.PrecioVenta.HasValue ? Clp.Formatear(f.PrecioVenta.Value) : "";
                case 5: return f.Costo.HasValue ? Clp.Formatear(f.Costo.Value) : "";
                case 6: return f.Estado == EstadoImportacion.Nuevo && f.Stock.HasValue ? Ui.FormatoCantidad(f.Stock.Value, f.TipoVenta == TiposVenta.Peso) : "";
                default: return f.Detalle;
            }
        }

        private void Pintar(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex >= _visibles.Count || (e.ColumnIndex != 1 && e.ColumnIndex != 7)) return;
            var estado = _visibles[e.RowIndex].Estado;
            if (estado == EstadoImportacion.Error) e.CellStyle.ForeColor = Estilo.Error;
            else if (e.ColumnIndex == 1) e.CellStyle.ForeColor = estado == EstadoImportacion.Nuevo ? Estilo.Ok : estado == EstadoImportacion.Actualiza ? Estilo.Primario : Estilo.TextoSuave;
        }

        private int Cuantas(EstadoImportacion e) => _planilla.Filas.Count(f => f.Estado == e);

        private void Mostrar()
        {
            var filas = _planilla?.Filas ?? new List<FilaImportacion>();
            int ver = _cboVer.SelectedIndex;
            _visibles = ver == 0 ? filas : filas.Where(f => f.Estado == (ver == 1 ? EstadoImportacion.Error : ver == 2 ? EstadoImportacion.Nuevo : EstadoImportacion.Actualiza)).ToList();
            _grilla.RowCount = 0;
            _grilla.RowCount = _visibles.Count;
            int listas = 0;
            if (_planilla == null)
            {
                _lblResumen.Text = "Todavía no hay un archivo elegido";
                _lblAyuda.Text = Ayuda;
            }
            else
            {
                int nuevos = Cuantas(EstadoImportacion.Nuevo), cambian = Cuantas(EstadoImportacion.Actualiza), errores = Cuantas(EstadoImportacion.Error);
                listas = nuevos + cambian;
                _lblResumen.Text = $"{Path.GetFileName(_ruta)}:  {nuevos:N0} para crear  ·  {cambian:N0} para actualizar  ·  {Cuantas(EstadoImportacion.SinCambios):N0} iguales  ·  {errores:N0} con error";
                _lblAyuda.Text = "Columnas reconocidas: " + string.Join(", ", _planilla.ColumnasUsadas) +
                    (_planilla.ColumnasSinUsar.Count > 0 ? "\nColumnas que NO se usan: " + string.Join(", ", _planilla.ColumnasSinUsar) : "") +
                    "\nEl stock solo se carga en productos nuevos. Para corregir el de los demás, use Conteo y ajuste (F9).";
            }
            _btnImportar.Text = listas > 0 ? $"Importar {listas:N0} (F6)" : "Importar (F6)";
            _btnImportar.Enabled = listas > 0 && !_ocupado;
        }

        private void Ocupar(bool si)
        {
            _ocupado = si;
            _btnElegir.Enabled = _btnPlantilla.Enabled = _btnCerrar.Enabled = _cboVer.Enabled = !si;
            _barra.Visible = si;
            _barra.Style = ProgressBarStyle.Marquee;
            UseWaitCursor = si;
            if (si) _btnImportar.Enabled = false;
        }

        private async void Elegir()
        {
            if (_ocupado) return;
            using (var d = new OpenFileDialog { Title = "Elegir planilla de productos", Filter = "Planillas (*.xlsx;*.csv)|*.xlsx;*.xlsm;*.csv;*.xls;*.txt|Todos los archivos|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                _ruta = d.FileName;
            }
            await Cargar();
        }

        private async Task<bool> Cargar()
        {
            Ocupar(true);
            PlanillaProductos p = null;
            var error = await EnSegundoPlano(() =>
            {
                p = LectorProductos.Interpretar(ExcelLector.Leer(_ruta));
                ImportacionRepo.Analizar(p.Filas);
            });
            Ocupar(false);
            _planilla = error == null ? p : null;
            if (error == null && _cboVer.SelectedIndex != 0) _cboVer.SelectedIndex = 0; // también muestra
            else Mostrar();
            return Ui.Intentar(this, () => { if (error != null) Lanzar(error); });
        }

        private async void Importar()
        {
            if (_ocupado || !_btnImportar.Enabled || _planilla == null) return;
            var filas = _planilla.Filas;
            int nuevos = Cuantas(EstadoImportacion.Nuevo), cambian = Cuantas(EstadoImportacion.Actualiza), errores = Cuantas(EstadoImportacion.Error);
            if (!Ui.Confirmar(this, $"Se van a crear {nuevos:N0} productos y actualizar {cambian:N0}." +
                (errores > 0 ? $"\n\n{errores:N0} filas con error se saltan: puede corregirlas en Excel y volver a cargar el archivo." : "") +
                (_cfg.Modo == ModoEquipo.Caja ? "\n\nAntes se guarda un respaldo automático." : "") + "\n\n¿Continuar?")) return;

            Ocupar(true);
            if (_cfg.Modo == ModoEquipo.Caja)
            {
                _lblResumen.Text = "Guardando un respaldo antes de importar...";
                var fallo = await EnSegundoPlano(() => RespaldoRepo.CrearAntesDeImportar(_cfg.CarpetaRespaldos));
                if (fallo != null && !Ui.Confirmar(this, $"No se pudo hacer el respaldo:\n{fallo.Message}\n\n¿Importar de todas formas?"))
                {
                    Ocupar(false);
                    Mostrar();
                    return;
                }
            }

            int hechas = 0, total = nuevos + cambian;
            _barra.Style = ProgressBarStyle.Continuous;
            _barra.Maximum = total;
            _barra.Value = 0;
            _lblResumen.Text = "Importando...";
            var usuario = Sesion.Usuario.Id;
            var archivo = Path.GetFileName(_ruta);
            // Se crea aquí para que el avance llegue al hilo de la pantalla
            IProgress<int> avance = new Progress<int>(n =>
            {
                if (!_ocupado) return;
                _barra.Value = Math.Min(n, total);
                _lblResumen.Text = $"Importando... {n:N0} de {total:N0}";
            });
            var error = await EnSegundoPlano(() => ImportacionRepo.Importar(filas, usuario, archivo, n => { hechas = n; avance.Report(n); }));
            Ocupar(false);

            if (error == null)
            {
                Ui.Info(this, $"Listo: {nuevos:N0} productos creados y {cambian:N0} actualizados.");
                if (errores == 0) { Close(); return; }
            }
            else
            {
                Ui.Intentar(this, () => Lanzar(error));
                if (hechas > 0) Ui.Info(this, $"Alcanzaron a guardarse {hechas:N0} de {total:N0}. Cargue el mismo archivo otra vez para seguir con los que faltan: no se repite ninguno.");
            }
            // Vuelve a leer la planilla: lo ya importado aparece como igual y quedan a la vista los errores
            if (await Cargar() && errores > 0) _cboVer.SelectedIndex = 1;
        }

        private static async Task<Exception> EnSegundoPlano(Action trabajo)
        {
            try { await Task.Run(trabajo); return null; }
            catch (Exception ex) { return ex; }
        }

        private static void Lanzar(Exception ex) => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex).Throw();

        public static void Exportar(IWin32Window w) => GuardarPlanilla(w, ImportacionRepo.Exportar, $"Productos {DateTime.Today:yyyy-MM-dd}.xlsx");

        private static void GuardarPlanilla(IWin32Window w, Func<Reporte> crear, string nombre)
        {
            using (var d = new SaveFileDialog { Title = "Guardar planilla", Filter = "Libro de Excel (*.xlsx)|*.xlsx", DefaultExt = "xlsx", FileName = nombre })
            {
                if (d.ShowDialog(w) != DialogResult.OK) return;
                if (!Ui.Intentar(w, () => ExcelReporte.Guardar(crear(), d.FileName))) return;
                if (!Ui.Confirmar(w, $"Archivo guardado: {Path.GetFileName(d.FileName)}\n\n¿Quiere abrirlo ahora?")) return;
                try { Process.Start(d.FileName); }
                catch (Exception) { Ui.Aviso(w, "Este equipo no tiene un programa para abrir archivos de Excel. El archivo quedó guardado igual."); }
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Escape) { Close(); return true; }
            if (tecla == Keys.F2) { Elegir(); return true; }
            if (tecla == Keys.F6) { Importar(); return true; }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }
}
