using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Respaldar, restaurar y configurar el respaldo automático. Solo en la Caja principal.</summary>
    internal class RespaldosForm : Ventana
    {
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly CheckBox _chkAuto = new CheckBox { Text = $"Hacer un respaldo automático cada día (se guardan los últimos {RespaldoRepo.AutomaticosQueSeGuardan})", AutoSize = true };
        private readonly TextBox _txtCarpeta = new TextBox { ReadOnly = true };
        private readonly TextBox _txtCopia = new TextBox { ReadOnly = true };
        private readonly Label _lblConsejo = new Label { AutoSize = true, ForeColor = Estilo.TextoSuave };

        /// <summary>true si se restauró: hay que volver a iniciar sesión.</summary>
        public bool Restaurado { get; private set; }

        public RespaldosForm()
        {
            Text = "Respaldos";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(900, 620);
            MinimumSize = new Size(820, 480);
            ShowInTaskbar = false;
            BackColor = Estilo.Fondo;

            var t = new TableLayoutPanel { Dock = DockStyle.Top, Height = 150, Padding = new Padding(12, 8, 12, 4), ColumnCount = 4 };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.Controls.Add(_chkAuto, 0, 0);
            t.SetColumnSpan(_chkAuto, 4);
            var btnCarpeta = Ui.Boton("Cambiar...", 100);
            var btnCopia = Ui.Boton("Elegir...", 100);
            var btnSinCopia = Ui.Boton("Quitar", 80);
            FilaCarpeta(t, 1, "Se guardan en:", _txtCarpeta, btnCarpeta);
            FilaCarpeta(t, 2, "Copiar también a:", _txtCopia, btnCopia);
            t.Controls.Add(btnSinCopia, 3, 2);
            t.Controls.Add(_lblConsejo, 0, 3);
            t.SetColumnSpan(_lblConsejo, 4);

            foreach (var (titulo, peso) in new[] { ("Fecha", 130f), ("Tipo", 120f), ("Tamaño", 70f), ("Archivo", 300f) })
                _grilla.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable });

            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            var btnRespaldar = Ui.Boton("Respaldar ahora (F5)", 170);
            var btnRestaurar = Ui.Boton("Restaurar...", 120);
            var btnOtro = Ui.Boton("Restaurar otro archivo...", 190);
            var btnAbrir = Ui.Boton("Abrir carpeta", 120);
            Controls.Add(_grilla);
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnCerrar, btnRespaldar, btnRestaurar, btnOtro, btnAbrir));

            _chkAuto.Checked = ConfigEquipo.Actual.RespaldoAutomatico;
            _chkAuto.CheckedChanged += (s, e) => Guardar(c => c.RespaldoAutomatico = _chkAuto.Checked);
            btnCarpeta.Click += (s, e) => { var c = ElegirCarpeta("Carpeta donde guardar los respaldos", _txtCarpeta.Text); if (c != null) Guardar(x => x.CarpetaRespaldos = c); };
            btnCopia.Click += (s, e) => { var c = ElegirCarpeta("Segunda carpeta: un pendrive u otro disco", _txtCopia.Text); if (c != null) Guardar(x => x.CarpetaCopia = c); };
            btnSinCopia.Click += (s, e) => Guardar(x => x.CarpetaCopia = "");
            btnCerrar.Click += (s, e) => Close();
            btnRespaldar.Click += (s, e) => Respaldar();
            btnRestaurar.Click += (s, e) => { if (_grilla.CurrentRow != null) Restaurar((string)_grilla.CurrentRow.Tag); };
            btnOtro.Click += (s, e) => RestaurarOtro();
            btnAbrir.Click += (s, e) => Ui.Intentar(this, () => { Directory.CreateDirectory(_txtCarpeta.Text); Process.Start(_txtCarpeta.Text); });
            Load += (s, e) => Refrescar();
            Shown += (s, e) => _grilla.Focus();
        }

        private static void FilaCarpeta(TableLayoutPanel t, int fila, string etiqueta, TextBox txt, Button btn)
        {
            t.Controls.Add(new Label { Text = etiqueta, AutoSize = true, Anchor = AnchorStyles.Left }, 0, fila);
            txt.Dock = DockStyle.Fill;
            txt.Margin = new Padding(3, 7, 3, 3);
            t.Controls.Add(txt, 1, fila);
            t.Controls.Add(btn, 2, fila);
        }

        private void Guardar(Action<ConfigEquipo> cambio)
        {
            Ui.Intentar(this, () => ConfigEquipo.Modificar(cambio));
            Refrescar();
        }

        private string ElegirCarpeta(string titulo, string actual)
        {
            using (var d = new FolderBrowserDialog { Description = titulo, SelectedPath = actual, ShowNewFolderButton = true })
                return d.ShowDialog(this) == DialogResult.OK ? d.SelectedPath : null;
        }

        private void Refrescar()
        {
            var cfg = ConfigEquipo.Actual;
            _txtCarpeta.Text = cfg.CarpetaRespaldos;
            _txtCopia.Text = cfg.CarpetaCopia;
            bool sinCopia = cfg.CarpetaCopia.Length == 0;
            _lblConsejo.Text = sinCopia ? "Consejo: elija también un pendrive u otro disco. Si este equipo se daña, los respaldos guardados solo aquí se pierden."
                : "Cada respaldo se guarda en las dos carpetas.";
            _lblConsejo.ForeColor = sinCopia ? Estilo.Error : Estilo.TextoSuave;
            _grilla.Rows.Clear();
            Ui.Intentar(this, () =>
            {
                foreach (var r in RespaldoRepo.Listar(cfg.CarpetaRespaldos))
                    _grilla.Rows[_grilla.Rows.Add(r.Fecha.ToString("dddd dd-MM-yyyy HH:mm"), TipoRespaldo.Nombre(r.Tipo),
                        r.Bytes < 1024 * 1024 ? $"{Math.Max(1, r.Bytes / 1024)} KB" : $"{r.Bytes / 1024.0 / 1024.0:N1} MB", Path.GetFileName(r.Ruta))].Tag = r.Ruta;
            });
        }

        private void Respaldar()
        {
            var cfg = ConfigEquipo.Actual;
            string ruta = null;
            bool ok = Ui.Intentar(this, () => EsperaForm.Ejecutar(this, "Haciendo el respaldo...", _ =>
            {
                ruta = RespaldoRepo.Crear(cfg.CarpetaRespaldos, TipoRespaldo.Manual);
                if (cfg.CarpetaCopia.Length > 0) RespaldoRepo.Copiar(ruta, cfg.CarpetaCopia);
            }));
            Refrescar();
            if (ok) Ui.Info(this, "Respaldo hecho y revisado:\n\n" + Path.GetFileName(ruta));
        }

        private void RestaurarOtro()
        {
            using (var d = new OpenFileDialog { Title = "Elegir un respaldo de Kexi", Filter = "Respaldo de Kexi (*.zip)|*.zip" })
                if (d.ShowDialog(this) == DialogResult.OK) Restaurar(d.FileName);
        }

        private void Restaurar(string ruta)
        {
            InfoRespaldo info = null;
            if (!Ui.Intentar(this, () => EsperaForm.Ejecutar(this, "Revisando el archivo...", _ => info = RespaldoRepo.Revisar(ruta)))) return;
            using (var f = new ConfirmarRestaurarForm(info))
                if (f.ShowDialog(this) != DialogResult.OK) return;

            while (true)
            {
                bool faltaPermiso = false;
                string seguridad = null;
                bool ok = Ui.Intentar(this, () =>
                {
                    try
                    {
                        EsperaForm.Ejecutar(this, "Preparando...", avance =>
                            seguridad = RespaldoRepo.Restaurar(ruta, ConfigEquipo.Actual.CarpetaRespaldos, avance));
                    }
                    catch (FaltaPermisoException) { faltaPermiso = true; }
                });
                if (faltaPermiso)
                {
                    using (var f = new PermisoForm())
                        if (f.ShowDialog(this) != DialogResult.OK) return;
                    continue;
                }
                Refrescar();
                if (!ok) return;
                AuditoriaRepo.Anotar("RESTAURACION", $"Al {info.Fecha:dd-MM-yyyy HH:mm}. Lo hizo {Sesion.Usuario.Nombre}");
                Ui.Info(this, $"Datos restaurados al {info.Fecha:dd-MM-yyyy HH:mm}.\n\nLo que había antes quedó guardado en:\n{Path.GetFileName(seguridad)}\n\nAhora debe iniciar sesión de nuevo.");
                Restaurado = true;
                Close();
                return;
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Escape) { Close(); return true; }
            if (tecla == Keys.F5) { Respaldar(); return true; }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    /// <summary>Muestra qué trae el respaldo y pide escribir una palabra: no se restaura por un clic sin querer.</summary>
    internal class ConfirmarRestaurarForm : Ventana
    {
        private const string Palabra = "RESTAURAR";

        public ConfirmarRestaurarForm(InfoRespaldo info)
        {
            Ui.EstiloDialogo(this, "Restaurar un respaldo", 540, 400);
            var t = Ui.Tabla(150);
            t.AutoScroll = false; // todo cabe: sin barra sobrante
            Dato(t, "Negocio:", info.Negocio);
            Dato(t, "Hecho el:", info.Fecha.ToString("dddd dd-MM-yyyy HH:mm") + "  (Kexi " + info.VersionKexi + ")");
            Dato(t, "Contiene:", $"{info.Productos:N0} producto(s) y {info.Ventas:N0} venta(s)");
            Ui.Completo(t, new Label
            {
                Text = "Todos los datos actuales se reemplazan por los del respaldo. Las ventas, productos y cambios hechos después de esa fecha ya no estarán.\n\n" +
                       "Antes se guarda una copia de lo actual, por si se arrepiente.",
                ForeColor = Estilo.Error, Height = 84, Margin = new Padding(3, 10, 3, 10)
            });
            var txt = Ui.Campo(t, $"Escriba {Palabra}:", Ui.Texto(20));
            Ui.Completo(t, new Label()); // ocupa el espacio sobrante, para que la fila anterior no se estire
            var btnOk = Ui.Boton("Restaurar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnOk.Enabled = false;
            btnOk.DialogResult = DialogResult.OK;
            btnCancelar.DialogResult = DialogResult.Cancel;
            txt.TextChanged += (s, e) => btnOk.Enabled = txt.Text.Trim().Equals(Palabra, StringComparison.OrdinalIgnoreCase);
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnOk, btnCancelar));
            CancelButton = btnCancelar;
            Shown += (s, e) => txt.Focus();
        }

        private static void Dato(TableLayoutPanel t, string etiqueta, string valor) =>
            Ui.Campo(t, etiqueta, new Label { Text = valor, AutoSize = true, Font = Estilo.Negrita, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false });
    }

    /// <summary>Pide una sola vez la clave del administrador de Firebird, para dar el permiso de restaurar.</summary>
    internal class PermisoForm : Ventana
    {
        public PermisoForm()
        {
            Ui.EstiloDialogo(this, "Permiso para restaurar", 500, 220);
            var t = Ui.Tabla(150);
            Ui.Completo(t, new Label
            {
                Text = "La primera vez que se restaura, Firebird pide un permiso especial. Escriba la clave de su administrador (SYSDBA). Kexi no la guarda. Todavía no se ha cambiado nada.",
                Height = 64, Margin = new Padding(3, 3, 3, 10)
            });
            var clave = Ui.Campo(t, "Clave de SYSDBA:", new TextBox { MaxLength = 100, UseSystemPasswordChar = true });
            Ui.Completo(t, new Label()); // ocupa el espacio sobrante, para que la fila anterior no se estire
            var btnOk = Ui.Boton("Continuar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnOk, btnCancelar));
            AcceptButton = btnOk;
            CancelButton = btnCancelar;
            btnOk.Click += (s, e) =>
            {
                if (Ui.Intentar(this, () => RespaldoRepo.DarPermiso(clave.Text))) DialogResult = DialogResult.OK;
                else { clave.SelectAll(); clave.Focus(); }
            };
            Shown += (s, e) => clave.Focus();
        }
    }

    /// <summary>Ventana "espere un momento": hace el trabajo en segundo plano para que Kexi no parezca pegado.</summary>
    internal class EsperaForm : Ventana
    {
        private readonly Label _lbl = new Label { Dock = DockStyle.Top, Height = 50, TextAlign = ContentAlignment.MiddleCenter };
        private bool _terminado;

        private EsperaForm(string texto)
        {
            Ui.EstiloDialogo(this, "Espere un momento", 420, 110);
            ControlBox = false;
            _lbl.Text = texto;
            var barra = new ProgressBar { Style = ProgressBarStyle.Marquee, Dock = DockStyle.Top, Height = 22 };
            var p = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 6, 20, 20) };
            p.Controls.Add(barra);
            p.Controls.Add(_lbl);
            Controls.Add(p);
            FormClosing += (s, e) => e.Cancel = !_terminado; // Alt+F4 no interrumpe a medias
        }

        /// <summary>Ejecuta el trabajo y vuelve cuando termina. Los errores salen igual que si fuera directo.</summary>
        public static void Ejecutar(IWin32Window w, string texto, Action<Action<string>> trabajo)
        {
            Exception error = null;
            using (var f = new EsperaForm(texto))
            {
                f.Shown += async (s, e) =>
                {
                    try { await Task.Run(() => trabajo(t => f.BeginInvoke((Action)(() => f._lbl.Text = t)))); }
                    catch (Exception ex) { error = ex; }
                    f._terminado = true;
                    f.Close();
                };
                f.ShowDialog(w);
            }
            if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
        }
    }
}
