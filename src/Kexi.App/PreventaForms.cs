using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Guardar la venta sin cobrarla: como preventa, en espera o como cotización.</summary>
    internal class GuardarPreventaForm : Ventana
    {
        public GuardarPreventaForm(Preventa p)
        {
            Ui.EstiloDialogo(this, p.Id == 0 ? "Guardar sin cobrar" : $"Guardar cambios de {TiposPreventa.Nombre(p.Tipo).ToLower()} N° {p.Numero}", 560, 330);
            var t = Ui.Tabla(140);
            RadioButton Tipo(string tipo, string texto)
            {
                var r = new RadioButton { Text = texto, AutoSize = true, Checked = p.Tipo == tipo, Margin = new Padding(3, 5, 3, 3) };
                Ui.Completo(t, r);
                return r;
            }
            var rbPreventa = Tipo(TiposPreventa.Preventa, "Preventa: el cliente paga en la caja con el número");
            var rbEspera = Tipo(TiposPreventa.Espera, "En espera: se deja un momento y se sigue después");
            var rbCotizacion = Tipo(TiposPreventa.Cotizacion, "Cotización: se le entrega en PDF y puede volver otro día");
            var nota = Ui.Campo(t, "Nota:", Ui.Texto(200));
            var hasta = Ui.Campo(t, "Vale hasta el:", new DateTimePicker { Format = DateTimePickerFormat.Short, Enabled = rbCotizacion.Checked });
            Ui.Completo(t, new Label { Text = "El total es " + Clp.Formatear(p.Totales.Total) + ". No se descuenta stock hasta que se cobre.", ForeColor = Estilo.TextoSuave, AutoSize = true });
            nota.Text = p.Nota;
            hasta.Value = p.Tipo == TiposPreventa.Cotizacion && !p.Vencida ? p.ValidaHasta : DateTime.Today;
            rbCotizacion.CheckedChanged += (s, e) =>
            {
                hasta.Enabled = rbCotizacion.Checked;
                hasta.Value = DateTime.Today.AddDays(rbCotizacion.Checked ? 15 : 0);
            };

            var btnGuardar = Ui.Boton("Guardar (Enter)", 150);
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar));
            AcceptButton = btnGuardar;
            CancelButton = btnCancelar;
            Shown += (s, e) => nota.Focus();
            btnGuardar.Click += (s, e) =>
            {
                p.Tipo = rbCotizacion.Checked ? TiposPreventa.Cotizacion : rbEspera.Checked ? TiposPreventa.Espera : TiposPreventa.Preventa;
                p.Nota = nota.Text;
                p.ValidaHasta = rbCotizacion.Checked ? hasta.Value.Date : DateTime.Today;
                btnGuardar.Enabled = false; // evita guardar dos veces con doble Enter
                if (Ui.Intentar(this, () => PreventaRepo.Guardar(p, Sesion.Usuario.Id))) DialogResult = DialogResult.OK;
                else btnGuardar.Enabled = true;
            };
        }

        /// <summary>El papel con el número, o la cotización en hoja carta.</summary>
        public static void Mostrar(IWin32Window dueno, int id, bool recien)
        {
            Preventa p = null;
            DatosNegocio negocio = null;
            if (!Ui.Intentar(dueno, () => { p = PreventaRepo.Obtener(id); negocio = ConfigNegocio.Datos(); }) || p == null) return;
            using (var f = p.Tipo == TiposPreventa.Cotizacion ? new HojaForm($"Cotización N° {p.Numero}", $"Cotizacion-{p.Numero}.pdf", Hoja.DeCotizacion(p, negocio)) : (Form)ComprobanteForm.DePreventa(p, negocio, recien))
                f.ShowDialog(dueno);
        }
    }

    /// <summary>Preventas, ventas en espera y cotizaciones por cobrar.</summary>
    internal class PreventasForm : Ventana
    {
        private readonly ComboBox _cboTipo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140, Margin = new Padding(3, 5, 10, 3) };
        private readonly TextBox _txt = new TextBox { MaxLength = 100, Width = 220, Margin = new Padding(3, 5, 10, 3) };
        private readonly CheckBox _chkTodas = new CheckBox { Text = "Ver también cobradas y anuladas", AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly Button _btnAbrir = Ui.Boton("Abrir (Enter)"), _btnAnular = Ui.Boton("Anular (Supr)", 130), _btnVer = Ui.Boton("Ver documento (F3)", 170);
        private readonly Timer _espera = new Timer { Interval = 250 };
        private List<Preventa> _items = new List<Preventa>();

        /// <summary>La que se eligió para seguir o cobrar.</summary>
        public int ElegidaId { get; private set; }

        public PreventasForm()
        {
            Text = "Preventas, ventas en espera y cotizaciones";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1040, 600);
            MinimumSize = new Size(860, 400);
            ShowInTaskbar = false;
            var arriba = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(10, 4, 10, 4), WrapContents = false };
            foreach (var t in new[] { "Todas", "Preventas", "En espera", "Cotizaciones" }) _cboTipo.Items.Add(t);
            _cboTipo.SelectedIndex = 0;
            arriba.Controls.AddRange(new Control[] { _cboTipo, new Label { Text = "N°, cliente o nota:", AutoSize = true, Margin = new Padding(3, 9, 3, 3) }, _txt, _chkTodas });
            foreach (var (titulo, peso) in new[] { ("N°", 50f), ("Tipo", 80f), ("Hora", 95f), ("Vendedor", 110f), ("Cliente", 130f), ("Nota", 150f), ("Estado", 110f), ("Total", 85f) })
                _grilla.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable });
            _grilla.Columns[7].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            var barra = Ui.BarraBotones(btnCerrar, _btnAnular, _btnVer, _btnAbrir);
            ((BotonKexi)_btnAbrir).Aspecto = Aspecto.Principal;
            Controls.Add(_grilla);
            Controls.Add(arriba);
            Controls.Add(barra);

            _cboTipo.SelectedIndexChanged += (s, e) => Cargar();
            _chkTodas.CheckedChanged += (s, e) => Cargar();
            _txt.TextChanged += (s, e) => { _espera.Stop(); _espera.Start(); };
            _espera.Tick += (s, e) => Cargar();
            _grilla.SelectionChanged += (s, e) => Botones();
            _grilla.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) Abrir(); };
            btnCerrar.Click += (s, e) => Close();
            _btnAbrir.Click += (s, e) => Abrir();
            _btnVer.Click += (s, e) => Ver();
            _btnAnular.Click += (s, e) => Anular();
            Load += (s, e) => Cargar();
            Shown += (s, e) => _txt.Focus();
            FormClosed += (s, e) => _espera.Dispose();
        }

        private Preventa Actual => _grilla.CurrentRow != null && _grilla.CurrentRow.Index < _items.Count ? _items[_grilla.CurrentRow.Index] : null;

        private void Cargar()
        {
            _espera.Stop();
            var tipo = new[] { null, TiposPreventa.Preventa, TiposPreventa.Espera, TiposPreventa.Cotizacion }[_cboTipo.SelectedIndex];
            if (!Ui.Intentar(this, () => _items = PreventaRepo.Listar(tipo, _txt.Text, _chkTodas.Checked))) return;
            _grilla.Rows.Clear();
            foreach (var p in _items)
            {
                var fila = _grilla.Rows[_grilla.Rows.Add(p.Numero, TiposPreventa.Nombre(p.Tipo), p.Fecha.Date == DateTime.Today ? p.Fecha.ToString("HH:mm") : p.Fecha.ToString("dd-MM-yyyy HH:mm"),
                    p.VendedorNombre, p.ClienteNombre, p.Nota, p.Estado, Clp.Formatear(p.Total))];
                if (!p.Pendiente) fila.DefaultCellStyle.ForeColor = Estilo.Apagado;
                else fila.Cells[6].Style.ForeColor = p.Vencida ? Estilo.Error : Estilo.Ok;
            }
            Botones();
        }

        private void Botones()
        {
            _btnVer.Enabled = Actual != null;
            _btnAbrir.Enabled = _btnAnular.Enabled = Actual?.Pendiente ?? false;
        }

        private void Abrir()
        {
            if (!(Actual?.Pendiente ?? false)) return;
            ElegidaId = Actual.Id;
            DialogResult = DialogResult.OK;
        }

        private void Ver()
        {
            if (Actual != null) GuardarPreventaForm.Mostrar(this, Actual.Id, recien: false);
        }

        private void Anular()
        {
            var p = Actual;
            if (!(p?.Pendiente ?? false) || !Ui.Confirmar(this, $"¿Anular {TiposPreventa.Nombre(p.Tipo).ToLower()} N° {p.Numero} por {Clp.Formatear(p.Total)}?\n\nYa no se podrá cobrar.")) return;
            Ui.Intentar(this, () => PreventaRepo.Anular(p.Id, Sesion.Usuario.Id));
            Cargar();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            switch (tecla)
            {
                case Keys.Escape: Close(); return true;
                case Keys.Enter when !(ActiveControl is Button): if (_espera.Enabled) Cargar(); Abrir(); return true;
                case Keys.F3: Ver(); return true;
                case Keys.Delete when !_txt.Focused: Anular(); return true;
                case Keys.Down when _txt.Focused && _grilla.Rows.Count > 0: _grilla.Focus(); return true;
            }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }
}
