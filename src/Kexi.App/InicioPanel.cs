using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>
    /// Inicio: cómo va el día. Se calcula en segundo plano para no frenar la ventana.
    /// Solo el administrador ve los montos del negocio.
    /// </summary>
    internal class InicioPanel : Panel
    {
        private const int Dias = 7;
        private static readonly CultureInfo Es = new CultureInfo("es-CL");

        private class Datos
        {
            public int StockBajo, PorVencer;
            public SesionCaja Caja;
            public List<TotalDia> Totales = new List<TotalDia>();
        }

        private readonly string _equipo;
        private readonly bool _verMontos = Sesion.Usuario.EsAdmin, _verCaja = Sesion.Usuario.PuedeVender && !(ConfigEquipo.Actual?.SoloPreventa ?? false);
        private readonly Label _lblFecha = new Label { Dock = DockStyle.Top, Height = Estilo.Px(30), Font = Estilo.Subtitulo, ForeColor = Estilo.TextoSuave };
        private readonly Tarjeta _ventas, _cantidad, _caja, _stock;
        private readonly GraficoDias _grafico;
        // Los días que ya pasaron no cambian: se leen una vez y después solo se vuelve a leer hoy
        private Dictionary<DateTime, TotalDia> _pasados = new Dictionary<DateTime, TotalDia>();
        private bool _leyendo, _pendiente;

        /// <param name="accesos">Accesos grandes para quien no ve el gráfico de ventas.</param>
        public InicioPanel(string equipo, Action abrirCaja, Action abrirStockBajo, Action abrirVentas, List<Tarjeta> accesos)
        {
            _equipo = equipo;
            Dock = DockStyle.Fill;
            BackColor = Estilo.Fondo;
            Padding = new Padding(Estilo.Px(24), Estilo.Px(18), Estilo.Px(24), Estilo.Px(20));

            var tarjetas = new List<Tarjeta>();
            if (_verMontos)
            {
                tarjetas.Add(_ventas = new Tarjeta("Ventas de hoy", Icono.Grafico, abrirVentas));
                tarjetas.Add(_cantidad = new Tarjeta("Cantidad de ventas", Icono.Carrito, abrirVentas));
            }
            if (_verCaja) tarjetas.Add(_caja = new Tarjeta("Caja de este equipo", Icono.Caja, abrirCaja));
            tarjetas.Add(_stock = new Tarjeta("Con stock bajo", Icono.Alerta, abrirStockBajo));

            if (_verMontos)
            {
                _grafico = new GraficoDias($"Ventas de los últimos {Dias} días");
                Controls.Add(_grafico);
                Controls.Add(Espacio());
            }
            else
                for (int i = (accesos.Count - 1) / 4 * 4; i >= 0; i -= 4)
                {
                    Controls.Add(Fila(accesos.Skip(i).Take(4).ToList()));
                    Controls.Add(Espacio());
                }
            Controls.Add(Fila(tarjetas));
            Controls.Add(_lblFecha);
            Controls.Add(new Label
            {
                Text = "Hola, " + Sesion.Usuario.Nombre, Dock = DockStyle.Top, Height = Estilo.Px(38), Font = Estilo.Titulo,
                ForeColor = Estilo.Texto, UseMnemonic = false, AutoEllipsis = true, Margin = Padding.Empty
            });
        }

        private static Control Espacio() => new Panel { Dock = DockStyle.Top, Height = Estilo.Px(16) };

        /// <summary>Fila de 4 recuadros del mismo ancho; si hay menos, el resto queda vacío.</summary>
        private static Control Fila(List<Tarjeta> tarjetas)
        {
            var fila = new TableLayoutPanel { Dock = DockStyle.Top, Height = Estilo.Px(122), ColumnCount = 4, RowCount = 1 };
            fila.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i = 0; i < 4; i++) fila.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            for (int i = 0; i < tarjetas.Count; i++) fila.Controls.Add(tarjetas[i], i, 0);
            if (tarjetas.Count == 4) tarjetas[3].Margin = Padding.Empty; // que llegue hasta el borde derecho
            return fila;
        }

        /// <summary>Vuelve a leer los datos. Si ya se estaban leyendo, los lee una vez más al terminar.</summary>
        public async void Actualizar()
        {
            if (_leyendo) { _pendiente = true; return; }
            _leyendo = true;
            do
            {
                _pendiente = false;
                var hoy = DateTime.Today;
                var fecha = hoy.ToString("dddd d 'de' MMMM 'de' yyyy", Es);
                _lblFecha.Text = char.ToUpper(fecha[0]) + fecha.Substring(1);
                Datos d = null;
                string error = null;
                try { d = await Task.Run(() => Leer(hoy)); }
                catch (Exception ex) { error = Db.EsRed(ex) ? "Sin conexión con la Caja" : "No se pudo leer"; }
                if (IsDisposed) return;
                if (d != null) Mostrar(d, hoy);
                else MostrarError(error);
            } while (_pendiente);
            _leyendo = false;
        }

        private Datos Leer(DateTime hoy)
        {
            var d = new Datos { StockBajo = ProductoRepo.ContarStockBajo() };
            if (Sesion.Usuario.PuedeEditarCatalogo) d.PorVencer = PedidoRepo.PorVencer(15).Count;
            if (_verCaja) d.Caja = CajaRepo.Abierta(_equipo);
            if (!_verMontos) return d;
            var desde = hoy.AddDays(1 - Dias);
            var pasados = _pasados;
            bool faltan = Enumerable.Range(0, Dias - 1).Any(i => !pasados.ContainsKey(desde.AddDays(i)));
            var leidos = ReporteRepo.TotalesPorDia(faltan ? desde : hoy, hoy);
            if (faltan) _pasados = pasados = leidos.Where(t => t.Dia < hoy).ToDictionary(t => t.Dia);
            for (var dia = desde; dia < hoy; dia = dia.AddDays(1)) d.Totales.Add(pasados[dia]);
            d.Totales.Add(leidos.Last());
            return d;
        }

        private void Mostrar(Datos d, DateTime hoy)
        {
            _stock.Mostrar(d.StockBajo.ToString("N0", Es), d.PorVencer > 0 ? $"{d.PorVencer} por vencer: vea Inventario" : d.StockBajo == 0 ? "Todo en orden" : "Clic para ver cuáles reponer", d.StockBajo + d.PorVencer > 0 ? Estilo.Error : Estilo.Ok);
            if (_verCaja)
            {
                if (d.Caja == null) _caja.Mostrar("Cerrada", "Clic para abrirla", Estilo.TextoSuave);
                else _caja.Mostrar("Abierta", $"{d.Caja.UsuarioNombre}, desde {(d.Caja.AbiertaEn.Date == hoy ? "las" : d.Caja.AbiertaEn.ToString("dd-MM"))} {d.Caja.AbiertaEn:HH:mm}", Estilo.Ok);
            }
            if (!_verMontos) return;

            var t = d.Totales.Last();
            _ventas.Mostrar(Clp.Formatear(t.Total), t.Devuelto > 0 ? $"Ya descontado lo devuelto: {Clp.Formatear(t.Devuelto)}" : "Con IVA incluido");
            _cantidad.Mostrar(t.Ventas.ToString("N0", Es), t.Ventas == 0 ? "Todavía no hay ventas hoy" : $"Promedio: {Clp.Formatear((long)Math.Round(t.Total / (decimal)t.Ventas))}");
            _grafico.Mostrar(d.Totales.Select(x => new GraficoDias.Dia
            {
                Nombre = x.Dia == hoy ? "Hoy" : x.Dia.ToString("ddd d", Es), Monto = Clp.Formatear(x.Total), Valor = x.Total, Hoy = x.Dia == hoy,
                Detalle = x.Ventas == 1 ? "1 venta" : $"{x.Ventas:N0} ventas"
            }).ToList(), d.Totales.All(x => x.Ventas == 0 && x.Total == 0) ? "Aquí verá sus ventas cuando haga la primera" : null);
        }

        private void MostrarError(string error)
        {
            foreach (var t in new[] { _ventas, _cantidad, _caja, _stock }) t?.Mostrar("—", error, Estilo.TextoSuave);
            _grafico?.Mostrar(new List<GraficoDias.Dia>(), error);
        }
    }
}
