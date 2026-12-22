using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    internal enum Consulta
    {
        Ventas, Documentos, MediosDePago, MasVendidos, Cortesias, EstadoCaja, HistorialCajas,
        PorCobrar, Creditos, Faltantes, PorVencer, HistorialProducto, ValorInventario, Mermas, Auditoria
    }

    /// <summary>Todas las consultas en una sola vista: a la izquierda qué ver, a la derecha el resultado con sus filtros.</summary>
    internal class ConsultasForm : Ventana
    {
        private readonly Panel _contenido = new Panel { Dock = DockStyle.Fill };
        private readonly Dictionary<Consulta, BotonMenu> _botones = new Dictionary<Consulta, BotonMenu>();
        private Ventana _actual;

        /// <param name="inicial">null = la primera que puede ver el usuario.</param>
        public ConsultasForm(Consulta? inicial = null)
        {
            Text = "Consultas";
            Font = Estilo.Normal;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1240, 700);
            MinimumSize = new Size(1000, 460);
            ShowInTaskbar = false;

            var lateral = new Panel { Dock = DockStyle.Left, Width = 216, BackColor = Estilo.Actual.Lateral, AutoScroll = true, Padding = new Padding(0, 4, 0, 6) };
            var filas = new List<Control>();
            foreach (var grupo in Disponibles().GroupBy(x => x.grupo))
            {
                filas.Add(new Label
                {
                    Text = grupo.Key.ToUpper(), Dock = DockStyle.Top, Height = 28, AutoSize = false, Font = Estilo.Fuente(8f, FontStyle.Bold),
                    ForeColor = Estilo.Actual.LateralSuave, TextAlign = ContentAlignment.BottomLeft, Padding = new Padding(16, 0, 0, 4)
                });
                foreach (var (_, cual, nombre, icono) in grupo)
                {
                    var b = new BotonMenu(nombre, icono, "", () => Ver(cual)) { Height = 29 }; // al 100 %: la ventana lo agranda
                    _botones[cual] = b;
                    filas.Add(b);
                }
            }
            // Dock.Top apila al revés: lo último que se agrega queda arriba
            for (int i = filas.Count - 1; i >= 0; i--) { filas[i].TabIndex = i; lateral.Controls.Add(filas[i]); }
            Controls.Add(_contenido);
            Controls.Add(lateral);
            Load += (s, e) => { if (_botones.Count > 0) Ver(inicial.HasValue && _botones.ContainsKey(inicial.Value) ? inicial.Value : _botones.Keys.First()); };
            FormClosed += (s, e) => _actual?.Dispose();
        }

        public static bool HayAlguna => Disponibles().Any();

        /// <summary>Lo que puede ver el usuario, en el orden en que aparece.</summary>
        internal static IEnumerable<(string grupo, Consulta cual, string nombre, Icono icono)> Disponibles()
        {
            var u = Sesion.Usuario;
            bool caja = u.PuedeVender && !ConfigEquipo.Actual.SoloPreventa, reportes = u.Puede(Permisos.Reportes); // los reportes muestran costos y ganancias
            const string ventas = "Ventas y caja", clientes = "Clientes", inventario = "Inventario";
            if (reportes) yield return (ventas, Consulta.Ventas, "Resumen de ventas", Icono.Grafico);
            if (caja) yield return (ventas, Consulta.Documentos, "Ventas y devoluciones", Icono.Lista);
            if (reportes)
            {
                yield return (ventas, Consulta.MediosDePago, "Medios de pago", Icono.Caja);
                yield return (ventas, Consulta.MasVendidos, "Más vendidos", Icono.Estrella);
                yield return (ventas, Consulta.Cortesias, "Cortesías (regalos)", Icono.Ok);
            }
            if (caja)
            {
                yield return (ventas, Consulta.EstadoCaja, "Estado de la caja", Icono.Caja);
                yield return (ventas, Consulta.HistorialCajas, "Historial de cajas", Icono.Reloj);
            }
            if (u.PuedeVender) yield return (clientes, Consulta.PorCobrar, "Cuentas por cobrar", Icono.Persona);
            if (reportes) yield return (clientes, Consulta.Creditos, "Crédito de clientes", Icono.Documento);
            if (u.PuedeEditarCatalogo)
            {
                yield return (inventario, Consulta.Faltantes, "Stock bajo", Icono.Alerta);
                yield return (inventario, Consulta.PorVencer, "Productos por vencer", Icono.Reloj);
                yield return (inventario, Consulta.HistorialProducto, "Historial de producto", Icono.Producto);
            }
            if (reportes)
            {
                yield return (inventario, Consulta.ValorInventario, "Valor del inventario", Icono.Bodega);
                yield return (inventario, Consulta.Mermas, "Mermas y pérdidas", Icono.Salida);
                if (u.EsAdmin) yield return ("Control", Consulta.Auditoria, "Auditoría", Icono.Candado);
            }
        }

        private static Ventana Crear(Consulta c)
        {
            switch (c)
            {
                case Consulta.Documentos: return new VentasForm();
                case Consulta.EstadoCaja: return new CajaForm(soloVer: true);
                case Consulta.HistorialCajas: return new CajaHistorialForm();
                case Consulta.PorCobrar: return new CuentasForm();
                case Consulta.Faltantes: return new FaltantesForm();
                case Consulta.PorVencer: return new VencimientosForm();
                case Consulta.HistorialProducto: return new KardexForm(null);
                default: return new ReportesForm(Tipo(c).Value);
            }
        }

        private static TipoReporte? Tipo(Consulta c)
        {
            switch (c)
            {
                case Consulta.Ventas: return TipoReporte.Ventas;
                case Consulta.MediosDePago: return TipoReporte.MediosDePago;
                case Consulta.MasVendidos: return TipoReporte.ProductosMasVendidos;
                case Consulta.Cortesias: return TipoReporte.Cortesias;
                case Consulta.Creditos: return TipoReporte.Creditos;
                case Consulta.ValorInventario: return TipoReporte.ValorInventario;
                case Consulta.Mermas: return TipoReporte.Mermas;
                case Consulta.Auditoria: return TipoReporte.Auditoria;
                default: return null;
            }
        }

        private void Ver(Consulta c)
        {
            foreach (var b in _botones)
            {
                b.Value.Destacado = b.Key == c;
                b.Value.Invalidate();
            }
            Text = "Consultas - " + _botones[c].Text;
            // De un reporte a otro se conservan las fechas elegidas
            if (_actual is ReportesForm r && Tipo(c) is TipoReporte tipo) { r.Ver(tipo); return; }

            var anterior = _actual;
            _actual = Crear(c);
            _actual.Incrustar(_contenido);
            _actual.FormClosed += (s, e) => { if (s == _actual) Close(); }; // "Cerrar (Esc)" cierra la vista completa
            _actual.Show();
            _actual.BringToFront();
            anterior?.Dispose();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (tecla == Keys.Escape) { Close(); return true; } // con el foco en la lista de la izquierda
            return base.ProcessCmdKey(ref msg, tecla);
        }
    }
}
