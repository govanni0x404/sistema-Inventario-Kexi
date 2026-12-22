using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Cierres de caja anteriores. Cada cajero ve los suyos; el administrador, todos.</summary>
    internal class CajaHistorialForm : ListaComprasForm
    {
        private readonly ComboBox _cboDias = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Margin = new Padding(3, 5, 12, 3) };
        private List<CierreCaja> _items = new List<CierreCaja>();

        public CajaHistorialForm()
        {
            var btnCerrar = Ui.Boton("Cerrar (Esc)");
            var btnVer = Ui.Boton("Ver (Enter)");
            foreach (var d in new[] { 7, 30, 90, 365 }) _cboDias.Items.Add(new Opcion(d, $"Últimos {d} días"));
            _cboDias.SelectedIndex = 1;
            Arriba.Controls.Add(_cboDias);
            Armar("Historial de cajas", new[] { ("Abierta", 105f, false), ("Cerrada", 105f, false), ("Equipo", 90f, false), ("Cajero", 120f, false), ("Ventas", 85f, true), ("Debía haber", 85f, true), ("Contado", 85f, true), ("Diferencia", 110f, false) }, btnCerrar, btnVer);
            btnVer.Aspecto = Aspecto.Principal;
            _cboDias.SelectedIndexChanged += (s, e) => Cargar();
            btnCerrar.Click += (s, e) => Close();
            btnVer.Click += (s, e) => Abrir();
        }

        protected override void Cargar()
        {
            var desde = DateTime.Today.AddDays(1 - ((Opcion)_cboDias.SelectedItem).Id.Value);
            if (!Ui.Intentar(this, () => _items = CajaRepo.Historial(desde, Sesion.Usuario.EsAdmin ? (int?)null : Sesion.Usuario.Id))) return;
            Grilla.Rows.Clear();
            foreach (var c in _items)
            {
                var f = Grilla.Rows[Grilla.Rows.Add(c.AbiertaEn.ToString("dd-MM-yyyy HH:mm"), c.CerradaEn?.ToString("dd-MM-yyyy HH:mm") ?? "Sigue abierta", c.EquipoNombre, c.UsuarioNombre, Clp.Formatear(c.Resumen.TotalVentas),
                    Clp.Formatear(c.Resumen.EfectivoEsperado), c.Contado.HasValue ? Clp.Formatear(c.Contado.Value) : "", c.TextoDiferencia)];
                if (c.Contado.HasValue && c.Diferencia != 0) f.Cells[7].Style.ForeColor = c.Diferencia < 0 ? Estilo.Error : Estilo.Ok;
            }
            long faltan = _items.Where(c => c.Contado.HasValue).Sum(c => c.Diferencia);
            Resumen.Text = _items.Count == 0 ? "No hay cajas en esas fechas." : _items.Count == CajaRepo.MaximoHistorial ? $"Se muestran las {CajaRepo.MaximoHistorial} más nuevas." : faltan == 0 ? "" : "En total: " + (faltan < 0 ? "faltan " + Clp.Formatear(-faltan) : "sobran " + Clp.Formatear(faltan));
        }

        protected override void Abrir()
        {
            if (Grilla.CurrentRow != null && Grilla.CurrentRow.Index < _items.Count) Mostrar(this, _items[Grilla.CurrentRow.Index].Id);
        }

        public static void Mostrar(IWin32Window dueno, int sesionId)
        {
            CierreCaja c = null;
            DatosNegocio n = null;
            if (Ui.Intentar(dueno, () => { c = CajaRepo.Obtener(sesionId); n = ConfigNegocio.Datos(); }))
                using (var f = ComprobanteForm.DeCierre(c, n)) f.ShowDialog(dueno);
        }
    }

    /// <summary>Ingreso o retiro de efectivo, con su motivo.</summary>
    internal class MovimientoCajaForm : Ventana
    {
        public int MovimientoId { get; private set; }

        public MovimientoCajaForm(int sesionId, bool ingreso)
        {
            Ui.EstiloDialogo(this, ingreso ? "Ingreso de efectivo" : "Retiro de efectivo", 480, 250);
            var t = Ui.Tabla(120);
            var motivo = Ui.Campo(t, "Motivo:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            var monto = Ui.Campo(t, "Monto:", Ui.TextoPesos());
            monto.Font = Estilo.Fuente(13f);
            var detalle = Ui.Campo(t, "Detalle:", Ui.Texto(200));
            var ayuda = Ui.Completo(t, new Label { ForeColor = Estilo.TextoSuave, AutoSize = true, Text = "El detalle es opcional." });
            Ui.Completo(t, new Label { AutoSize = true });
            Ui.Intentar(this, () => { foreach (var m in CajaRepo.Motivos(ingreso)) motivo.Items.Add(m); });
            motivo.SelectedIndexChanged += (s, e) => ayuda.Text = (motivo.SelectedItem as MotivoCaja)?.PideDetalle == true ? "Escriba en el detalle de qué se trata." : "El detalle es opcional.";
            var btnOk = Ui.Boton("Guardar", 120);
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnOk, btnCancelar));
            AcceptButton = btnOk;
            CancelButton = btnCancelar;
            Shown += (s, e) => motivo.Focus();
            btnOk.Click += (s, e) =>
            {
                if (!(motivo.SelectedItem is MotivoCaja m)) { Ui.Aviso(this, "Elija el motivo."); motivo.Focus(); return; }
                if (!Ui.LeerPesos(monto.Text, out var pesos) || pesos <= 0) { Ui.Aviso(this, "Escriba el monto."); monto.Focus(); return; }
                btnOk.Enabled = false; // evita guardar dos veces con doble Enter
                if (Ui.Intentar(this, () => MovimientoId = CajaRepo.Movimiento(sesionId, ingreso, pesos, detalle.Text, Sesion.Usuario.Id, m.Id))) DialogResult = DialogResult.OK;
                else btnOk.Enabled = true;
            };
        }
    }
}
