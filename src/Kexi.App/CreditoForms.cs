using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Quién debe, cuánto y cuánto está atrasado.</summary>
    internal class CuentasForm : Ventana
    {
        private readonly TextBox _txt = new TextBox { MaxLength = 100, Width = 240, Margin = new Padding(3, 5, 10, 3) };
        private readonly CheckBox _chkTodos = new CheckBox { Text = "Ver también los que no deben", AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
        private readonly Label _lblTotal = new Label { AutoSize = true, Font = Estilo.Negrita, Margin = new Padding(14, 9, 3, 3) };
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly Timer _espera = new Timer { Interval = 250 };
        private List<EstadoCredito> _items = new List<EstadoCredito>();

        public CuentasForm()
        {
            Text = "Cuentas por cobrar";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1040, 600);
            MinimumSize = new Size(860, 400);
            ShowInTaskbar = false;
            var arriba = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(10, 4, 10, 4), WrapContents = false };
            arriba.Controls.AddRange(new Control[] { new Label { Text = "Buscar:", AutoSize = true, Margin = new Padding(3, 9, 3, 3) }, _txt, _chkTodos, _lblTotal });
            foreach (var (titulo, peso) in new[] { ("RUT", 85f), ("Cliente", 200f), ("Teléfono", 95f), ("Debe", 85f), ("Atrasado", 85f), ("Límite", 85f), ("Último abono", 95f) })
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable };
                if (peso == 85f && titulo != "RUT") c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                _grilla.Columns.Add(c);
            }
            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            var btnVer = Ui.Boton("Ver cuenta (Enter)", 160);
            var btnAbonar = Ui.Boton("Abonar (F5)", 130);
            Controls.Add(_grilla);
            Controls.Add(arriba);
            Controls.Add(Ui.BarraBotones(btnCerrar, btnVer, btnAbonar));
            btnAbonar.Aspecto = Aspecto.Principal;
            btnAbonar.Visible = AbonoForm.SePuede;
            _espera.Tick += (s, e) => Cargar();
            _txt.TextChanged += (s, e) => { _espera.Stop(); _espera.Start(); };
            _chkTodos.CheckedChanged += (s, e) => Cargar();
            _grilla.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) Ver(); };
            btnCerrar.Click += (s, e) => Close();
            btnVer.Click += (s, e) => Ver();
            btnAbonar.Click += (s, e) => Abonar();
            Load += (s, e) => Cargar();
            Shown += (s, e) => _txt.Focus();
            FormClosed += (s, e) => _espera.Dispose();
        }

        private EstadoCredito Actual => _grilla.CurrentRow != null && _grilla.CurrentRow.Index < _items.Count ? _items[_grilla.CurrentRow.Index] : null;

        private void Cargar()
        {
            _espera.Stop();
            int? antes = Actual?.ClienteId;
            if (!Ui.Intentar(this, () => _items = CreditoRepo.Listar(_txt.Text, _chkTodos.Checked))) return;
            _grilla.Rows.Clear();
            foreach (var c in _items)
            {
                var fila = _grilla.Rows[_grilla.Rows.Add(c.Rut, c.Nombre, c.Telefono, Clp.Formatear(c.Deuda), c.Vencido > 0 ? Clp.Formatear(c.Vencido) : "",
                    c.Limite.HasValue ? Clp.Formatear(c.Limite.Value) : "sin crédito", c.UltimoAbono?.ToString("dd-MM-yyyy"))];
                fila.Cells[4].Style.ForeColor = Estilo.Error;
            }
            int i = _items.FindIndex(c => c.ClienteId == antes);
            if (i >= 0) _grilla.CurrentCell = _grilla.Rows[i].Cells[0];
            long vencido = _items.Sum(c => c.Vencido);
            _lblTotal.Text = "Le deben " + Clp.Formatear(_items.Sum(c => c.Deuda)) + (vencido > 0 ? $" · Atrasado {Clp.Formatear(vencido)}" : "");
        }

        private void Ver()
        {
            if (Actual == null) return;
            using (var f = new CuentaForm(Actual.ClienteId)) f.ShowDialog(this);
            Cargar();
        }

        private void Abonar()
        {
            if (Actual != null && AbonoForm.Abonar(this, Actual.ClienteId)) Cargar();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            switch (tecla)
            {
                case Keys.Escape: Close(); return true;
                case Keys.F5: Abonar(); return true;
                case Keys.Enter when !(ActiveControl is Button): if (_espera.Enabled) Cargar(); Ver(); return true;
                case Keys.Down when _txt.Focused && _grilla.Rows.Count > 0: _grilla.Focus(); return true;
            }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    /// <summary>Compras a crédito, abonos y devoluciones de un cliente, con el saldo.</summary>
    internal class CuentaForm : Ventana
    {
        private readonly int _clienteId;
        private readonly Label _lblResumen = new Label { Dock = DockStyle.Top, Height = 62, Padding = new Padding(12, 10, 12, 0), Font = Estilo.Subtitulo, UseMnemonic = false };
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly BotonKexi _btnAnular = Ui.Boton("Anular abono", 130);
        private EstadoCredito _estado;
        private List<MovimientoCuenta> _movs = new List<MovimientoCuenta>(); // del más nuevo al más antiguo

        public CuentaForm(int clienteId)
        {
            _clienteId = clienteId;
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(900, 600);
            MinimumSize = new Size(840, 400);
            ShowInTaskbar = false;
            foreach (var (titulo, peso) in new[] { ("Fecha", 110f), ("Movimiento", 190f), ("Vence", 80f), ("Compra", 85f), ("Pago", 85f), ("Debe", 85f) })
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable };
                if (peso == 85f) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                _grilla.Columns.Add(c);
            }
            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            var btnVer = Ui.Boton("Ver documento (Enter)", 180);
            var btnPdf = Ui.Boton("Estado de cuenta (F6)", 180);
            var btnAbonar = Ui.Boton("Abonar (F5)", 130);
            Controls.Add(_grilla);
            Controls.Add(_lblResumen);
            Controls.Add(Ui.BarraBotones(btnCerrar, _btnAnular, btnVer, btnPdf, btnAbonar));
            btnAbonar.Aspecto = Aspecto.Principal;
            btnAbonar.Visible = AbonoForm.SePuede;
            _btnAnular.Visible = Sesion.Usuario.Puede(Permisos.Credito);
            _grilla.SelectionChanged += (s, e) => _btnAnular.Enabled = Actual?.Origen == 2;
            _grilla.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) Ver(); };
            btnCerrar.Click += (s, e) => Close();
            btnVer.Click += (s, e) => Ver();
            btnPdf.Click += (s, e) => EstadoCuenta();
            btnAbonar.Click += (s, e) => { if (AbonoForm.Abonar(this, _clienteId)) Cargar(); };
            _btnAnular.Click += (s, e) => Anular();
            Load += (s, e) => Cargar();
        }

        private MovimientoCuenta Actual => _grilla.CurrentRow != null && _grilla.CurrentRow.Index < _movs.Count ? _movs[_grilla.CurrentRow.Index] : null;

        private void Cargar()
        {
            if (!Ui.Intentar(this, () => { _estado = CreditoRepo.Estado(_clienteId); _movs = CreditoRepo.Movimientos(_clienteId); })) return;
            _movs.Reverse();
            Text = "Cuenta de " + _estado.Nombre;
            _lblResumen.Text = $"Debe {Clp.Formatear(_estado.Deuda)}" + (_estado.Vencido > 0 ? $", de eso {Clp.Formatear(_estado.Vencido)} están atrasados" : "") + "\n" +
                (_estado.Limite.HasValue ? $"Límite {Clp.Formatear(_estado.Limite.Value)} · Puede comprar {Clp.Formatear(_estado.Disponible)} más · Plazo {_estado.Dias} días" : "No tiene crédito para comprar");
            _lblResumen.ForeColor = _estado.Vencido > 0 ? Estilo.Error : Estilo.Texto;
            _grilla.Rows.Clear();
            foreach (var m in _movs)
                _grilla.Rows.Add(m.Fecha.ToString("dd-MM-yyyy HH:mm"), m.Detalle, m.Vence?.ToString("dd-MM-yyyy"), m.Monto > 0 ? Clp.Formatear(m.Monto) : "", m.Monto < 0 ? Clp.Formatear(-m.Monto) : "", Clp.Formatear(m.Saldo));
        }

        private void Ver()
        {
            var m = Actual;
            if (m == null) return;
            Form f = null;
            if (!Ui.Intentar(this, () =>
            {
                var n = ConfigNegocio.Datos();
                f = m.Origen == 1 ? ComprobanteForm.DeVenta(VentaRepo.Obtener(m.DocumentoId), n, false)
                    : m.Origen == 2 ? ComprobanteForm.DeAbono(CreditoRepo.Obtener(m.DocumentoId), n, false) : ComprobanteForm.DeNota(NotaCreditoRepo.Obtener(m.DocumentoId), n, false);
            })) return;
            using (f) f.ShowDialog(this);
        }

        private void EstadoCuenta()
        {
            DatosNegocio n = null;
            if (!Ui.Intentar(this, () => n = ConfigNegocio.Datos())) return;
            using (var f = new HojaForm("Estado de cuenta de " + _estado.Nombre, $"Estado-de-cuenta-{_estado.Rut}.pdf", Hoja.DeEstadoCuenta(_estado, Enumerable.Reverse(_movs).ToList(), n))) f.ShowDialog(this);
        }

        private void Anular()
        {
            var m = Actual;
            if (m?.Origen != 2 || !Ui.Confirmar(this, $"¿Anular el {m.Detalle.ToLower()} por {Clp.Formatear(-m.Monto)}?\n\nLa deuda vuelve a subir. Si fue en efectivo, hay que devolver el dinero.")) return;
            if (Ui.Intentar(this, () => CreditoRepo.AnularAbono(m.DocumentoId, Sesion.Usuario.Id))) Cargar();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            switch (tecla)
            {
                case Keys.Escape: Close(); return true;
                case Keys.F5: if (AbonoForm.Abonar(this, _clienteId)) Cargar(); return true;
                case Keys.F6: EstadoCuenta(); return true;
                case Keys.Enter when _grilla.Focused: Ver(); return true;
            }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    /// <summary>El cliente paga una parte o toda su deuda.</summary>
    internal class AbonoForm : Ventana
    {
        private static readonly (string codigo, string nombre)[] Medios =
        {
            (MediosPago.Efectivo, "Efectivo"), (MediosPago.Debito, "Tarjeta de débito"), (MediosPago.Credito, "Tarjeta de crédito"), (MediosPago.Transferencia, "Transferencia")
        };

        public static bool SePuede => Sesion.Usuario.PuedeVender && !ConfigEquipo.Actual.SoloPreventa;

        private int _abonoId;

        /// <summary>Pide el abono, lo guarda y muestra su comprobante. true = se guardó.</summary>
        public static bool Abonar(IWin32Window dueno, int clienteId)
        {
            if (!SePuede) return false;
            EstadoCredito e = null;
            SesionCaja caja = null;
            if (!Ui.Intentar(dueno, () => { e = CreditoRepo.Estado(clienteId); caja = CajaRepo.Abierta(ConfigEquipo.Actual.NombreEquipo); })) return false;
            if (e.Deuda <= 0) { Ui.Info(dueno, $"{e.Nombre} no debe nada."); return false; }
            int id;
            using (var f = new AbonoForm(e, caja))
            {
                if (f.ShowDialog(dueno) != DialogResult.OK) return false;
                id = f._abonoId;
            }
            Abono a = null;
            DatosNegocio n = null;
            if (Ui.Intentar(dueno, () => { a = CreditoRepo.Obtener(id); n = ConfigNegocio.Datos(); }))
                using (var f = ComprobanteForm.DeAbono(a, n, true)) f.ShowDialog(dueno);
            return true;
        }

        public AbonoForm(EstadoCredito e, SesionCaja caja)
        {
            Ui.EstiloDialogo(this, "Abono de " + e.Nombre, 500, 300);
            var t = Ui.Tabla(130);
            Ui.Completo(t, new Label { Text = "Debe " + Clp.Formatear(e.Deuda) + (e.Vencido > 0 ? $" (atrasado {Clp.Formatear(e.Vencido)})" : ""), Font = Estilo.Titulo, ForeColor = Estilo.Acento, AutoSize = true });
            var monto = Ui.Campo(t, "Abona:", Ui.TextoPesos());
            monto.Font = Estilo.Fuente(13f);
            var medio = Ui.Campo(t, "Paga con:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            foreach (var m in Medios) medio.Items.Add(m.nombre);
            medio.SelectedIndex = 0;
            var nota = Ui.Campo(t, "Nota:", Ui.Texto(200));
            var queda = new Label { AutoSize = true, ForeColor = Estilo.TextoSuave };
            Ui.Completo(t, queda);
            void Calcular()
            {
                bool efectivo = medio.SelectedIndex == 0;
                if (efectivo && caja == null) { queda.Text = "Para recibir efectivo, primero abra la caja (F11)."; return; }
                if (!Ui.LeerPesos(monto.Text, out var v) || v <= 0) { queda.Text = "Escriba cuánto paga, o presione \"Pagar todo\"."; return; }
                long recibe = efectivo ? Clp.RedondearEfectivo(v) : v;
                queda.Text = v > e.Deuda ? "Es más de lo que debe." : $"Quedará debiendo {Clp.Formatear(e.Deuda - v)}." + (recibe != v ? $" Reciba {Clp.Formatear(recibe)} (redondeado a $10)." : "");
            }
            monto.TextChanged += (s, a) => Calcular();
            medio.SelectedIndexChanged += (s, a) => Calcular();
            Calcular();

            var btnOk = Ui.Boton("Guardar abono", 150);
            var btnTodo = Ui.Boton("Pagar todo");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnOk, btnCancelar, btnTodo));
            AcceptButton = btnOk;
            CancelButton = btnCancelar;
            Shown += (s, a) => monto.Focus();
            btnTodo.Click += (s, a) => { monto.Text = e.Deuda.ToString(); monto.Focus(); };
            btnOk.Click += (s, a) =>
            {
                if (!Ui.LeerPesos(monto.Text, out var v) || v <= 0) { Ui.Aviso(this, "Escriba cuánto abona."); monto.Focus(); return; }
                var abono = new Abono { ClienteId = e.ClienteId, Monto = v, MedioPago = Medios[medio.SelectedIndex].codigo, Nota = nota.Text, SesionCajaId = caja?.Id };
                btnOk.Enabled = false; // evita guardar dos veces con doble Enter
                if (Ui.Intentar(this, () => CreditoRepo.Abonar(abono, Sesion.Usuario))) { _abonoId = abono.Id; DialogResult = DialogResult.OK; }
                else btnOk.Enabled = true;
            };
        }
    }
}
