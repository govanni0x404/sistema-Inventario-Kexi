using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Pide un monto en pesos.</summary>
    internal class MontoForm : Ventana
    {
        private readonly TextBox _txtMonto = Ui.TextoPesos();
        private readonly ComboBox _cboCaja = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };

        public long Monto { get; private set; }
        public Caja Caja => _cboCaja.SelectedItem as Caja;

        /// <param name="cajas">Si hay más de una, se elige cuál.</param>
        /// <param name="guardar">Se ejecuta al aceptar; si falla, la ventana sigue abierta para corregir.</param>
        public MontoForm(string titulo, string etiqueta, string ayuda, Action<MontoForm> guardar, List<Caja> cajas = null)
        {
            bool elegir = cajas?.Count > 1;
            Ui.EstiloDialogo(this, titulo, 460, elegir ? 220 : 180);
            var t = Ui.Tabla(150);
            if (elegir) Ui.Campo(t, "Caja:", _cboCaja);
            if (cajas?.Count > 0) { _cboCaja.Items.AddRange(cajas.ToArray()); _cboCaja.SelectedIndex = 0; }
            Ui.Campo(t, etiqueta, _txtMonto);
            Ui.Completo(t, new Label { Text = ayuda, ForeColor = Estilo.TextoSuave, AutoSize = true });
            var btnOk = Ui.Boton("Aceptar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnOk, btnCancelar));
            AcceptButton = btnOk;
            CancelButton = btnCancelar;
            Shown += (s, e) => _txtMonto.Focus();
            btnOk.Click += (s, e) =>
            {
                if (!Ui.LeerPesos(_txtMonto.Text, out var m)) { Ui.Aviso(this, "Ingrese el monto en pesos (puede ser 0)."); _txtMonto.Focus(); return; }
                Monto = m;
                if (Ui.Intentar(this, () => guardar(this))) DialogResult = DialogResult.OK;
            };
        }
    }

    /// <summary>Una caja: abrir, ingresos, retiros y cierre con arqueo. Es la que le toca al usuario en este equipo, o la que se indique.</summary>
    internal class CajaForm : Ventana
    {
        private readonly Label _lblEstado = new Label { AutoSize = true, Font = Estilo.Negrita };
        private readonly Label _lblNombres = new Label { Dock = DockStyle.Fill, UseMnemonic = false };
        private readonly Label _lblMontos = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopRight };
        private readonly Button _btnAbrir = Ui.Boton("Abrir caja", 130);
        private readonly Button _btnIngreso = Ui.Boton("Ingreso de efectivo", 160);
        private readonly Button _btnRetiro = Ui.Boton("Retiro de efectivo", 150);
        private readonly Button _btnCerrar = Ui.Boton("Cerrar caja", 120);
        private readonly Button _btnHistorial = Ui.Boton("Historial", 110);
        private SesionCaja _sesion;

        private static string Equipo => ConfigEquipo.Actual.NombreEquipo;

        private readonly bool _soloVer;
        private readonly Caja _caja;

        /// <param name="soloVer">Consulta: muestra el estado, sin abrir, cerrar ni mover dinero.</param>
        /// <param name="caja">null = la del usuario en este equipo.</param>
        public CajaForm(bool soloVer = false, Caja caja = null)
        {
            _soloVer = soloVer;
            _caja = caja;
            Ui.EstiloDialogo(this, "Caja", 720, 560);
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24, 18, 24, 8), ColumnCount = 2, RowCount = 2 };
            // Los nombres ocupan casi todo el ancho: si uno pasara a otra línea, los montos quedarían corridos
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _lblEstado.Margin = new Padding(3, 3, 3, 14);
            t.Controls.Add(_lblEstado, 0, 0);
            t.SetColumnSpan(_lblEstado, 2);
            t.Controls.Add(_lblNombres, 0, 1);
            t.Controls.Add(_lblMontos, 1, 1);
            Controls.Add(t);
            var btnSalir = Ui.Boton("Cerrar (Esc)");
            btnSalir.Click += (s, e) => Close();
            Controls.Add(soloVer ? Ui.BarraBotones(btnSalir, _btnHistorial) : Ui.BarraBotones(_btnAbrir, _btnCerrar, _btnRetiro, _btnIngreso, _btnHistorial));

            _btnAbrir.Click += (s, e) => { if (Abrir(this, _caja) != null) Refrescar(); };
            _btnIngreso.Click += (s, e) => Movimiento(true);
            _btnRetiro.Click += (s, e) => Movimiento(false);
            _btnCerrar.Click += (s, e) => CerrarCaja();
            _btnHistorial.Click += (s, e) => { using (var f = new CajaHistorialForm()) f.ShowDialog(this); };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            Load += (s, e) => Refrescar();
        }

        private void Refrescar()
        {
            ResumenCaja r = null;
            if (!Ui.Intentar(this, () =>
            {
                _sesion = _caja != null ? CajaRepo.DeCaja(_caja.Id) : CajaRepo.Abierta(Equipo);
                if (_sesion != null) r = CajaRepo.Resumen(_sesion.Id);
            })) return;

            Text = (_soloVer ? "Estado de la caja " : "Abrir y cerrar caja: ") + (_sesion?.CajaNombre ?? _caja?.Nombre ?? Equipo);
            bool deOtro = _caja != null && !string.Equals(_caja.EquipoNombre, Equipo, StringComparison.OrdinalIgnoreCase); // el efectivo está allá
            _btnAbrir.Visible = _sesion == null;
            _btnAbrir.Enabled = !deOtro && _caja?.Activo != false;
            _btnIngreso.Visible = _btnRetiro.Visible = _btnCerrar.Visible = _sesion != null;
            if (_sesion == null)
            {
                _lblEstado.Text = "La caja está cerrada.";
                _lblEstado.ForeColor = Estilo.TextoSuave;
                _lblNombres.Text = _soloVer ? "Se abre en Herramientas > Control de caja (F11), o al empezar a vender." : _caja?.Activo == false ? "Está inactiva: actívela para usarla." : deOtro ? $"Se abre en su equipo: {_caja.EquipoNombre}." : "Ábrala con el efectivo que tiene para dar vuelto.";
                _lblMontos.Text = "";
                return;
            }
            bool puede = _sesion.UsuarioId == Sesion.Usuario.Id || Sesion.Usuario.EsAdmin;
            _btnCerrar.Enabled = puede;
            _btnIngreso.Enabled = _btnRetiro.Enabled = puede && Sesion.Usuario.Puede(Permisos.MovimientoCaja);
            _lblEstado.Text = $"Abierta por {_sesion.UsuarioNombre} el {_sesion.AbiertaEn:dd-MM-yyyy} a las {_sesion.AbiertaEn:HH:mm}";
            _lblEstado.ForeColor = Estilo.Ok;
            _lblNombres.Text = $"Ventas ({r.CantidadVentas})\n" + string.Concat(r.Pagos.Select(p => "   " + p.MedioNombre + "\n")) + "\n" +
                               "Monto inicial\nAbonos de clientes en efectivo\nIngresos\nRetiros\nDevoluciones en efectivo\n\nEFECTIVO QUE DEBE HABER";
            _lblMontos.Text = Clp.Formatear(r.TotalVentas) + "\n" + string.Concat(r.Pagos.Select(p => Clp.Formatear(p.Monto) + "\n")) + string.Join("\n", "", Clp.Formatear(r.MontoInicial), Clp.Formatear(r.AbonosEfectivo), Clp.Formatear(r.Ingresos),
                Clp.Formatear(-r.Retiros), Clp.Formatear(-r.DevueltoEfectivo), "", Clp.Formatear(r.EfectivoEsperado));
            if (r.AbonosOtros > 0)
            {
                _lblNombres.Text += "\n\nAbonos sin efectivo";
                _lblMontos.Text += "\n\n" + Clp.Formatear(r.AbonosOtros);
            }
            if (r.DevueltoOtros > 0)
            {
                _lblNombres.Text += "\n\nDevuelto sin efectivo";
                _lblMontos.Text += "\n\n" + Clp.Formatear(-r.DevueltoOtros);
            }
        }

        /// <summary>Caja lista para que venda el usuario actual. Si está cerrada, ofrece abrirla. null = no se puede vender.</summary>
        public static SesionCaja ObtenerParaVender(IWin32Window w)
        {
            SesionCaja s = null;
            if (!Ui.Intentar(w, () => s = CajaRepo.Abierta(Equipo))) return null;
            if (s == null) return Abrir(w);
            if (s.UsuarioId == Sesion.Usuario.Id) return s;
            Ui.Aviso(w, $"La caja la abrió {s.UsuarioNombre}.\n\nPara vender con su usuario, primero {s.UsuarioNombre} o un administrador " +
                        "debe cerrarla (F11). Así cada cajero responde solo por su dinero.");
            return null;
        }

        private static SesionCaja Abrir(IWin32Window w, Caja caja = null)
        {
            SesionCaja s = null;
            var cajas = new List<Caja>();
            if (caja != null) cajas.Add(caja);
            else
            {
                if (!Ui.Intentar(w, () => { CajaRepo.Asegurar(Equipo); cajas = CajaRepo.DeUsuario(Equipo, Sesion.Usuario.Id); })) return null;
                if (cajas.Count == 0) { Ui.Aviso(w, CajaRepo.SinCaja); return null; }
                cajas.RemoveAll(c => c.AbiertaPor != null);
            }
            using (var f = new MontoForm("Abrir caja", "Efectivo inicial:", "Cuente el efectivo que hay para dar vuelto. Si no hay, escriba 0.",
                x => s = CajaRepo.Abrir(Equipo, Sesion.Usuario.Id, x.Monto, x.Caja?.Id), cajas))
                return f.ShowDialog(w) == DialogResult.OK ? s : null;
        }

        private void Movimiento(bool ingreso)
        {
            int id;
            using (var f = new MovimientoCajaForm(_sesion.Id, ingreso))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                id = f.MovimientoId;
            }
            Refrescar();
            MovimientoCaja m = null;
            DatosNegocio n = null;
            if (Ui.Intentar(this, () => { m = CajaRepo.ObtenerMovimiento(id); n = ConfigNegocio.Datos(); }))
                using (var f = ComprobanteForm.DeMovimientoCaja(m, n)) f.ShowDialog(this);
        }

        private void CerrarCaja()
        {
            using (var f = new CierreCajaForm(_sesion))
                if (f.ShowDialog(this) != DialogResult.OK) return;
            int id = _sesion.Id;
            Refrescar();
            CajaHistorialForm.Mostrar(this, id);
        }
    }

    /// <summary>Cierre: se escribe el efectivo contado, o cuántos billetes y monedas hay, y muestra si falta o sobra.</summary>
    internal class CierreCajaForm : Ventana
    {
        private bool _sumando;

        public CierreCajaForm(SesionCaja sesion)
        {
            Ui.EstiloDialogo(this, "Cerrar caja", 560, 430);
            var t = Ui.Tabla(170);
            long esperado = 0;
            Ui.Intentar(this, () => esperado = CajaRepo.Resumen(sesion.Id).EfectivoEsperado);
            Ui.Campo(t, "Debe haber:", new Label { Text = Clp.Formatear(esperado), Font = Estilo.Negrita, TextAlign = ContentAlignment.MiddleRight });
            var contado = Ui.Campo(t, "Efectivo contado:", Ui.TextoPesos());
            var dif = Ui.Campo(t, "Diferencia:", new Label { Font = Estilo.Negrita, TextAlign = ContentAlignment.MiddleRight });
            var obs = Ui.Campo(t, "Observación:", Ui.Texto(300));

            // Opcional: cuántos hay de cada uno, y Kexi suma
            Ui.Completo(t, new Label { Text = "O anote cuántos billetes y monedas hay de cada uno, y Kexi los suma:", ForeColor = Estilo.TextoSuave, AutoSize = true, Margin = new Padding(3, 10, 3, 4) });
            var tabla = new TableLayoutPanel { Height = 114, ColumnCount = 6, RowCount = 3 };
            var cuantos = new Dictionary<int, TextBox>();
            for (int c = 0; c < 3; c++) { tabla.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 19)); tabla.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 14.3f)); }
            for (int i = 0; i < 3; i++) tabla.RowStyles.Add(new RowStyle(SizeType.Percent, 33.3f));
            for (int i = 0; i < CierreCaja.Denominaciones.Length; i++)
            {
                int valor = CierreCaja.Denominaciones[i];
                var txt = new TextBox { MaxLength = 5, Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Right };
                txt.TextChanged += (s, e) =>
                {
                    if (_sumando) return;
                    _sumando = true;
                    bool alguno = cuantos.Values.Any(x => x.Text.Trim().Length > 0);
                    contado.Text = alguno ? cuantos.Sum(x => (long)x.Key * Cuantos(x.Value)).ToString() : "";
                    _sumando = false;
                };
                cuantos[valor] = txt;
                tabla.Controls.Add(new Label { Text = Clp.Formatear(valor) + "  x", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight }, i / 3 * 2, i % 3);
                tabla.Controls.Add(txt, i / 3 * 2 + 1, i % 3);
            }
            Ui.Completo(t, tabla);
            Ui.Completo(t, new Label { AutoSize = true });

            contado.TextChanged += (s, e) =>
            {
                if (!_sumando) // escribió el total a mano: lo contado por billetes ya no corresponde
                {
                    _sumando = true;
                    foreach (var x in cuantos.Values) x.Clear();
                    _sumando = false;
                }
                if (!Ui.LeerPesos(contado.Text, out var c)) { dif.Text = ""; return; }
                long d = c - esperado;
                dif.Text = d == 0 ? "Cuadra perfecto" : d > 0 ? "Sobran " + Clp.Formatear(d) : "Faltan " + Clp.Formatear(-d);
                dif.ForeColor = d < 0 ? Estilo.Error : Estilo.Ok;
            };

            var btnCerrar = Ui.Boton("Cerrar caja");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnCerrar, btnCancelar));
            AcceptButton = btnCerrar;
            CancelButton = btnCancelar;
            Shown += (s, e) => contado.Focus();
            btnCerrar.Click += (s, e) =>
            {
                var malo = cuantos.Values.FirstOrDefault(x => x.Text.Trim().Length > 0 && !int.TryParse(x.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out _));
                if (malo != null) { Ui.Aviso(this, "Escriba cuántos hay, solo con números."); malo.Focus(); return; }
                if (!Ui.LeerPesos(contado.Text, out var c)) { Ui.Aviso(this, "Cuente el efectivo y escriba el monto."); contado.Focus(); return; }
                if (!Ui.Confirmar(this, $"¿Cerrar la caja con {Clp.Formatear(c)} en efectivo?\n{dif.Text}.\n\nDespués no se puede modificar.")) return;
                if (Ui.Intentar(this, () => CajaRepo.Cerrar(sesion.Id, c, obs.Text, Sesion.Usuario, cuantos.Select(x => (x.Key, Cuantos(x.Value))).ToList()))) DialogResult = DialogResult.OK;
            };
        }

        private static int Cuantos(TextBox t) => int.TryParse(t.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
    }
}
