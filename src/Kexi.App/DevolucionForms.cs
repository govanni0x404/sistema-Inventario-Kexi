using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Ventas realizadas y notas de crédito: buscar, ver el documento y hacer devoluciones.</summary>
    internal class VentasForm : Ventana
    {
        private readonly ComboBox _cboTipo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Margin = new Padding(3, 5, 10, 3) };
        private readonly DateTimePicker _desde = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 110, Margin = new Padding(3, 5, 8, 3) };
        private readonly DateTimePicker _hasta = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 110, Margin = new Padding(3, 5, 8, 3) };
        private readonly TextBox _txtFolio = new TextBox { MaxLength = 9, Width = 80, Margin = new Padding(3, 5, 8, 3) };
        private readonly Label _lblTotal = new Label { AutoSize = true, Font = Estilo.Negrita, Margin = new Padding(10, 9, 3, 3) };
        private readonly Button _btnDevolver = Ui.Boton("Devolver (F8)", 140);
        private readonly DataGridView _grilla = Ui.Grilla();

        private bool VerNotas => _cboTipo.SelectedIndex == 1;

        public VentasForm()
        {
            Text = "Ventas realizadas y devoluciones";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1120, 640);
            MinimumSize = new Size(980, 400);
            ShowInTaskbar = false;
            BackColor = Estilo.Fondo;

            _cboTipo.Items.AddRange(new object[] { "Ventas", "Notas de crédito" });
            _cboTipo.SelectedIndex = 0;
            _txtFolio.KeyPress += (s, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };
            var arriba = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, MinimumSize = new Size(0, 46), Padding = new Padding(10, 4, 10, 4) };
            arriba.Controls.AddRange(new Control[]
            {
                _cboTipo, Etiqueta("Desde:"), _desde, Etiqueta("Hasta:"), _hasta, Etiqueta("o por N°:"), _txtFolio, _lblTotal
            });
            foreach (var (titulo, peso, derecha) in new[]
            {
                ("N°", 60f, false), ("Fecha", 105f, false), ("Usuario", 110f, false), ("Caja", 90f, false), ("Cliente", 130f, false),
                ("Pago", 130f, false), ("Estado", 120f, false), ("Total", 80f, true)
            })
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, SortMode = DataGridViewColumnSortMode.NotSortable };
                var dato = titulo == "N°" ? "000000" : titulo == "Fecha" ? "00-00-0000 00:00" : titulo == "Total" ? "$9.999.999" : null; // siempre completos
                if (dato != null) c.MinimumWidth = TextRenderer.MeasureText(dato, Estilo.Normal).Width + Estilo.Px(8);
                if (derecha) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                _grilla.Columns.Add(c);
            }
            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            var btnVer = Ui.Boton("Ver documento (Enter)", 180);
            btnCerrar.Click += (s, e) => Close();
            btnVer.Click += (s, e) => Ver();
            _btnDevolver.Click += (s, e) => Devolver();
            Controls.Add(_grilla);
            Controls.Add(arriba);
            Controls.Add(Ui.BarraBotones(btnCerrar, btnVer, _btnDevolver));

            _cboTipo.SelectedIndexChanged += (s, e) => { _btnDevolver.Visible = !VerNotas; Cargar(); };
            _desde.ValueChanged += (s, e) => { _txtFolio.Clear(); Cargar(); };
            _hasta.ValueChanged += (s, e) => { _txtFolio.Clear(); Cargar(); };
            _grilla.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) Ver(); };
            Load += (s, e) => Cargar();
            Shown += (s, e) => _grilla.Focus();
        }

        private static Label Etiqueta(string t) => new Label { Text = t, AutoSize = true, Margin = new Padding(3, 9, 3, 3) };

        private void Cargar()
        {
            const int max = 1000;
            int? folio = int.TryParse(_txtFolio.Text, out var f) ? f : (int?)null;
            int? usuario = Sesion.Usuario.EsAdmin ? (int?)null : Sesion.Usuario.Id; // el cajero ve las suyas
            List<VentaResumen> docs = null;
            if (!Ui.Intentar(this, () => docs = VerNotas
                ? NotaCreditoRepo.Listar(_desde.Value, _hasta.Value, usuario, folio, max)
                : VentaRepo.Listar(_desde.Value, _hasta.Value, usuario, folio, max))) return;
            _grilla.Rows.Clear();
            foreach (var d in docs)
            {
                var fila = _grilla.Rows[_grilla.Rows.Add(d.Folio.ToString("000000"), d.Fecha.ToString("dd-MM-yyyy HH:mm"), d.CajeroNombre,
                    d.CajaNombre, d.ClienteNombre, d.Medios, d.Estado, Clp.Formatear(d.Total))];
                fila.Tag = d.Id;
                if (!VerNotas && d.CantidadDevuelta > 0) fila.Cells[6].Style.ForeColor = Estilo.Error;
            }
            long devuelto = docs.Sum(d => d.MontoDevuelto);
            _lblTotal.Text = docs.Count == max ? $"Se muestran {max}: elija menos días"
                : $"{docs.Count} · {Clp.Formatear(docs.Sum(d => d.Total))}" + (devuelto > 0 ? $" · Devuelto {Clp.Formatear(devuelto)}" : "");
        }

        private void Ver()
        {
            if (_grilla.CurrentRow == null) return;
            MostrarDocumento((int)_grilla.CurrentRow.Tag, VerNotas, false);
        }

        private void MostrarDocumento(int id, bool nota, bool recienHecha)
        {
            ComprobanteForm f = null;
            if (!Ui.Intentar(this, () =>
            {
                var n = ConfigNegocio.Datos();
                f = nota ? ComprobanteForm.DeNota(NotaCreditoRepo.Obtener(id), n, recienHecha) : ComprobanteForm.DeVenta(VentaRepo.Obtener(id), n, false);
            })) return;
            using (f) f.ShowDialog(this);
        }

        private void Devolver()
        {
            if (VerNotas || _grilla.CurrentRow == null) return;
            Venta v = null;
            SesionCaja caja = null;
            List<MedioPago> medios = null;
            if (!Ui.Intentar(this, () =>
            {
                v = VentaRepo.Obtener((int)_grilla.CurrentRow.Tag);
                caja = CajaRepo.Abierta(ConfigEquipo.Actual.NombreEquipo);
                medios = MedioPagoRepo.DeDinero();
            }) || v == null) return;
            if (v.Lineas.All(l => l.Disponible <= 0)) { Ui.Aviso(this, "Esta venta ya se devolvió completa."); return; }

            int notaId;
            using (var f = new DevolucionForm(v, caja, medios))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                notaId = f.NotaId;
            }
            Cargar();
            MostrarDocumento(notaId, nota: true, recienHecha: true);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Escape) { Close(); return true; }
            if (tecla == Keys.F8) { Devolver(); return true; }
            if (tecla == Keys.Enter && _txtFolio.Focused) { Cargar(); _grilla.Focus(); return true; }
            if (tecla == Keys.Enter && _grilla.Focused) { Ver(); return true; }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    /// <summary>Elegir qué se devuelve de una venta. Genera la nota de crédito interna.</summary>
    internal class DevolucionForm : Ventana
    {
        private const int ColDevolver = 3, ColMonto = 4;
        private readonly Venta _venta;
        private readonly SesionCaja _caja;
        private readonly Dictionary<int, long> _pagado;
        private readonly DataGridView _grilla = Ui.Grilla();
        private readonly TextBox _txtMotivo = Ui.Texto(300);
        private readonly ComboBox _cboMedio = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly CheckBox _chkStock = new CheckBox { Text = "Los productos vuelven al stock (desmarque si vienen dañados o vencidos)", AutoSize = true, Checked = true };
        private readonly Label _lblTotal = new Label { AutoSize = true, Font = Estilo.Titulo, ForeColor = Estilo.Acento };
        private readonly List<MedioPago> _medios;

        public int NotaId { get; private set; }

        public DevolucionForm(Venta venta, SesionCaja caja, List<MedioPago> medios)
        {
            _medios = medios;
            _venta = venta;
            _caja = caja;
            _pagado = CalculoDevolucion.PagadoPorLinea(venta);
            Ui.EstiloDialogo(this, $"Devolución del comprobante N° {venta.Folio:000000}", 820, 540);

            _grilla.ReadOnly = false;
            _grilla.SelectionMode = DataGridViewSelectionMode.CellSelect;
            _grilla.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            _grilla.AlternatingRowsDefaultCellStyle.BackColor = Color.Empty;
            foreach (var (titulo, peso) in new[] { ("Producto", 280f), ("Vendido", 75f), ("Ya devuelto", 80f), ("A devolver", 80f), ("Dinero", 85f) })
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = titulo, FillWeight = peso, ReadOnly = titulo != "A devolver", SortMode = DataGridViewColumnSortMode.NotSortable, MaxInputLength = 12 };
                if (titulo != "Producto") c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                if (titulo == "A devolver") c.DefaultCellStyle.BackColor = Estilo.Editable;
                _grilla.Columns.Add(c);
            }
            foreach (var l in venta.Lineas)
            {
                var fila = _grilla.Rows[_grilla.Rows.Add(l.Descripcion, Ui.FormatoCantidad(l.Cantidad, l.EsPeso), l.Devuelta > 0 ? Ui.FormatoCantidad(l.Devuelta, l.EsPeso) : "", "", "")];
                fila.Tag = l;
                if (l.Disponible <= 0) { fila.Cells[ColDevolver].ReadOnly = true; fila.DefaultCellStyle.ForeColor = Estilo.Apagado; }
            }

            var arriba = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(12, 6, 12, 4), WrapContents = false };
            var btnTodo = Ui.Boton("Devolver todo", 140);
            arriba.Controls.Add(btnTodo);
            arriba.Controls.Add(new Label { Text = "o escriba cuánto se devuelve de cada producto en la columna amarilla.", AutoSize = true, ForeColor = Estilo.TextoSuave, Margin = new Padding(8, 11, 3, 3) });

            var abajo = Ui.Tabla(130);
            abajo.Dock = DockStyle.Bottom;
            abajo.AutoScroll = false;
            abajo.Height = 182;
            Ui.Campo(abajo, "Motivo:", _txtMotivo);
            Ui.Campo(abajo, "Devolver en:", _cboMedio);
            Ui.Completo(abajo, _chkStock);
            Ui.Completo(abajo, _lblTotal);
            if (venta.Pagos.Any(p => p.MedioPago == MediosPago.ACredito)) _medios.Add(new MedioPago { Codigo = MediosPago.ACredito, Nombre = "A crédito (se descuenta de lo que debe)" });
            _cboMedio.Items.AddRange(_medios.ToArray());
            // Propone el mismo medio con que se pagó; si fueron varios, el primero
            _cboMedio.SelectedIndex = Math.Max(0, _medios.FindIndex(m => m.Codigo == (venta.Pagos.FirstOrDefault(p => p.MedioPago == MediosPago.ACredito) ?? venta.Pagos.FirstOrDefault())?.MedioPago));

            var centro = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 12, 0) };
            centro.Controls.Add(_grilla);
            var btnOk = Ui.Boton("Hacer devolución", 160);
            var btnCancelar = Ui.Boton("Cancelar (Esc)", 130);
            Controls.Add(centro);
            Controls.Add(arriba);
            Controls.Add(abajo);
            Controls.Add(Ui.BarraBotones(btnOk, btnCancelar));

            btnTodo.Click += (s, e) => DevolverTodo();
            btnOk.Click += (s, e) => Guardar();
            btnCancelar.Click += (s, e) => DialogResult = DialogResult.Cancel;
            _grilla.CellEndEdit += (s, e) => Calcular();
            _cboMedio.SelectedIndexChanged += (s, e) => Calcular();
            Shown += (s, e) => { _grilla.CurrentCell = _grilla.Rows[0].Cells[ColDevolver]; _grilla.Focus(); };
            Calcular();
        }

        private void DevolverTodo()
        {
            foreach (DataGridViewRow f in _grilla.Rows)
            {
                var l = (LineaVenta)f.Tag;
                if (l.Disponible > 0) f.Cells[ColDevolver].Value = l.Disponible.ToString("0.###");
            }
            Calcular();
            _txtMotivo.Focus();
        }

        /// <summary>Calcula el dinero de cada línea. Devuelve las líneas a devolver, o null si hay una cantidad mala.</summary>
        private List<LineaNota> Calcular()
        {
            var r = new List<LineaNota>();
            bool error = false;
            foreach (DataGridViewRow f in _grilla.Rows)
            {
                var l = (LineaVenta)f.Tag;
                var celda = f.Cells[ColDevolver];
                var texto = (celda.Value?.ToString() ?? "").Trim();
                celda.ErrorText = "";
                f.Cells[ColMonto].Value = "";
                if (texto.Length == 0) continue;
                if (!Ui.LeerDecimal(texto, out var c)) celda.ErrorText = "No es un número";
                else if (c > l.Disponible) celda.ErrorText = $"Máximo {l.Disponible:0.###}";
                else if (!l.EsPeso && c != Math.Floor(c)) celda.ErrorText = "Use un número entero";
                else if (c != Math.Round(c, 3)) celda.ErrorText = "Máximo 3 decimales";
                if (celda.ErrorText.Length > 0) { error = true; continue; }
                if (c == 0) continue;
                var monto = CalculoDevolucion.Monto(_pagado[l.Id], l.Cantidad, l.Devuelta, c);
                f.Cells[ColMonto].Value = Clp.Formatear(monto);
                r.Add(new LineaNota { VentaDetalleId = l.Id, Cantidad = c, Monto = monto });
            }
            _lblTotal.Text = error ? "Revise las cantidades"
                : "A devolver: " + Clp.Formatear(NotaCredito.MontoAEntregar(r.Sum(x => x.Monto), _medios[_cboMedio.SelectedIndex].Codigo));
            _lblTotal.ForeColor = error ? Estilo.Error : Estilo.Acento;
            return error ? null : r;
        }

        private void Guardar()
        {
            _grilla.EndEdit();
            var lineas = Calcular();
            if (lineas == null) { Ui.Aviso(this, "Hay cantidades que corregir (pase el mouse por el ícono rojo)."); return; }
            if (lineas.Count == 0) { Ui.Aviso(this, "Escriba cuánto se devuelve, o use \"Devolver todo\"."); _grilla.Focus(); return; }
            if (_txtMotivo.Text.Trim().Length == 0) { Ui.Aviso(this, "Escriba el motivo de la devolución."); _txtMotivo.Focus(); return; }

            var n = new NotaCredito
            {
                VentaId = _venta.Id, Lineas = lineas, Motivo = _txtMotivo.Text, DevuelveStock = _chkStock.Checked,
                MedioPago = _medios[_cboMedio.SelectedIndex].Codigo, SesionCajaId = _caja?.Id
            };
            if (n.MedioPago == MediosPago.Efectivo && _caja == null)
            {
                Ui.Aviso(this, "Para devolver efectivo, primero abra la caja de este equipo (F11).");
                return;
            }

            var autoriza = Sesion.Usuario;
            if (!autoriza.Puede(Permisos.Devolucion))
                using (var f = new AutorizarForm(Permisos.Devolucion, "Las devoluciones las debe autorizar un administrador."))
                {
                    if (f.ShowDialog(this) != DialogResult.OK) return;
                    autoriza = f.Autoriza;
                }
            if (!Ui.Confirmar(this, n.MedioPago == MediosPago.ACredito ? $"¿Descontar {Clp.Formatear(n.Total)} de la deuda de {_venta.ClienteNombre}?\n\nDespués no se puede deshacer."
                : $"¿Devolver {Clp.Formatear(NotaCredito.MontoAEntregar(n.Total, n.MedioPago))} en {_cboMedio.Text.ToLower()}?\n\nDespués no se puede deshacer.")) return;
            if (!Ui.Intentar(this, () => NotaCreditoRepo.Registrar(n, autoriza.Id))) return;
            NotaId = n.Id;
            DialogResult = DialogResult.OK;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Enter && _grilla.ContainsFocus) { _grilla.EndEdit(); _txtMotivo.Focus(); return true; }
            if (tecla == Keys.Escape && !_grilla.IsCurrentCellInEditMode) { DialogResult = DialogResult.Cancel; return true; }
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }

    /// <summary>Un administrador, o alguien con ese permiso, escribe su clave para autorizar, sin cerrar la sesión del cajero.</summary>
    internal class AutorizarForm : Ventana
    {
        public Usuario Autoriza { get; private set; }

        public AutorizarForm(string permiso, string texto)
        {
            Ui.EstiloDialogo(this, "Se necesita autorización", 440, 200);
            var t = Ui.Tabla(130);
            var usuario = Ui.Campo(t, "Quién autoriza:", Ui.Texto(40));
            var clave = Ui.Campo(t, "Clave:", new TextBox { MaxLength = 100, UseSystemPasswordChar = true });
            Ui.Completo(t, new Label { Text = texto, ForeColor = Estilo.TextoSuave, AutoSize = true });
            var btnOk = Ui.Boton("Autorizar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnOk, btnCancelar));
            AcceptButton = btnOk;
            CancelButton = btnCancelar;
            btnOk.Click += (s, e) =>
            {
                Usuario u = null;
                if (!Ui.Intentar(this, () => u = UsuarioRepo.Login(usuario.Text, clave.Text))) return;
                if (u == null || !u.Puede(permiso))
                {
                    Ui.Aviso(this, "Usuario o clave incorrectos, o no tiene ese permiso.");
                    clave.SelectAll();
                    clave.Focus();
                    return;
                }
                Autoriza = u;
                DialogResult = DialogResult.OK;
            };
        }
    }
}
