using System;
using System.Collections.Generic;
using System.Linq;

namespace Kexi.Core
{
    public static class MediosPago
    {
        public const string Efectivo = "EFECTIVO";
        public const string Debito = "DEBITO";
        public const string Credito = "CREDITO";
        public const string Transferencia = "TRANSFERENCIA";
        /// <summary>El cliente lo queda debiendo (no es la tarjeta de crédito).</summary>
        public const string ACredito = "A_CREDITO";
    }

    /// <summary>Forma de pago que se puede usar en la caja.</summary>
    public class MedioPago
    {
        public string Codigo { get; set; }
        public string Nombre { get; set; }
        public bool Activo { get; set; } = true;
        public int Orden { get; set; }
        /// <summary>Kexi hace cuentas especiales con estas: vuelto y arqueo, o deuda del cliente.</summary>
        public bool EsFijo => Codigo == MediosPago.Efectivo || Codigo == MediosPago.ACredito;
        public override string ToString() => Nombre;
    }

    public class LineaVenta
    {
        public int Id { get; set; }
        public int ProductoId { get; set; }
        public string Descripcion { get; set; }
        /// <summary>Unidades, packs o kilos vendidos.</summary>
        public decimal Cantidad { get; set; }
        /// <summary>Unidades de stock por cada Cantidad (pack de 6 = 6).</summary>
        public decimal Factor { get; set; } = 1;
        /// <summary>Precio con IVA de la unidad, del pack o del kilo.</summary>
        public long PrecioUnitario { get; set; }
        public long Descuento { get; set; }
        public bool AfectoIva { get; set; } = true;
        public bool EsPeso { get; set; }

        /// <summary>Cantidad ya devuelta con notas de crédito.</summary>
        public decimal Devuelta { get; set; }
        public decimal Disponible => Cantidad - Devuelta;

        // Mismo cálculo que la columna TOTAL_LINEA de la base de datos
        public long Bruto => (long)Math.Round(Cantidad * PrecioUnitario, 0, MidpointRounding.AwayFromZero);
        public long Total => Bruto - Descuento;
        public decimal UnidadesStock => Cantidad * Factor;
    }

    public class PagoVenta
    {
        public string MedioPago { get; set; }
        public string MedioNombre { get; set; }
        /// <summary>Lo que se abona a la venta (en efectivo, ya redondeado a $10).</summary>
        public long Monto { get; set; }
        /// <summary>Solo efectivo: con cuánto pagó el cliente.</summary>
        public long? Recibido { get; set; }
        public long Vuelto => Recibido.HasValue ? Recibido.Value - Monto : 0;
    }

    public class Venta
    {
        public int Id { get; set; }
        public int Folio { get; set; }
        public DateTime Fecha { get; set; }
        public int SesionCajaId { get; set; }
        public int? ClienteId { get; set; }
        public string ClienteNombre { get; set; }
        public string ClienteRut { get; set; }
        public string CajeroNombre { get; set; }
        public string CajaNombre { get; set; }
        /// <summary>Preventa, venta en espera o cotización de donde salió, o null.</summary>
        public int? PreventaId { get; set; }
        /// <summary>Versión de la preventa que se abrió para cobrar.</summary>
        public int PreventaVersion { get; set; }
        /// <summary>Quien armó la preventa; null si no hubo o fue el mismo cajero.</summary>
        public string VendedorNombre { get; set; }
        /// <summary>Descuento general, además de los descuentos por línea.</summary>
        public long Descuento { get; set; }
        /// <summary>Quién autorizó los descuentos, si el cajero no tiene ese permiso.</summary>
        public int? DescuentoAutorizaId { get; set; }
        /// <summary>Lista de precios con que se vendió; null = precio normal.</summary>
        public int? ListaId { get; set; }
        public decimal IvaPorcentaje { get; set; }
        /// <summary>Solo si algo quedó a crédito.</summary>
        public DateTime? CreditoVence { get; set; }
        /// <summary>Quién autorizó venderle a crédito fuera de su límite o atrasado.</summary>
        public int? CreditoAutorizaId { get; set; }
        public List<LineaVenta> Lineas { get; set; } = new List<LineaVenta>();
        public List<PagoVenta> Pagos { get; set; } = new List<PagoVenta>();

        public TotalesVenta Totales => TotalesVenta.Calcular(Lineas, Descuento, IvaPorcentaje);
        public long Vuelto => Pagos.Sum(p => p.Vuelto);
        /// <summary>Diferencia por redondear el efectivo a $10 (Ley 20.956).</summary>
        public long Redondeo => Pagos.Sum(p => p.Monto) - Totales.Total;
    }

    /// <summary>Totales de una venta. No se guardan: siempre se calculan a partir de las líneas.</summary>
    public class TotalesVenta
    {
        public long Subtotal { get; private set; }
        public long Descuento { get; private set; }
        public long Total { get; private set; }
        public long Neto { get; private set; }
        public long Iva { get; private set; }
        public long Exento { get; private set; }

        public static TotalesVenta Calcular(IEnumerable<LineaVenta> lineas, long descuento, decimal ivaPorcentaje)
        {
            long afecto = 0, exento = 0;
            foreach (var l in lineas) { if (l.AfectoIva) afecto += l.Total; else exento += l.Total; }
            var t = new TotalesVenta { Subtotal = afecto + exento, Descuento = descuento };
            t.Total = t.Subtotal - descuento;
            // El descuento general se reparte en proporción entre lo afecto y lo exento de IVA
            long descAfecto = t.Subtotal == 0 ? 0 : (long)Math.Round((decimal)descuento * afecto / t.Subtotal, 0, MidpointRounding.AwayFromZero);
            t.Exento = exento - (descuento - descAfecto);
            Clp.DesglosarIva(afecto - descAfecto, ivaPorcentaje, out var neto, out var iva);
            t.Neto = neto;
            t.Iva = iva;
            return t;
        }
    }

    /// <summary>Fila del listado de ventas realizadas.</summary>
    public class VentaResumen
    {
        public int Id { get; set; }
        public int Folio { get; set; }
        public DateTime Fecha { get; set; }
        public string CajeroNombre { get; set; }
        public string CajaNombre { get; set; }
        public long Total { get; set; }
        public string Medios { get; set; }
        public string ClienteNombre { get; set; }
        /// <summary>Solo en notas de crédito: comprobante que se devuelve.</summary>
        public int VentaFolio { get; set; }
        public decimal CantidadVendida { get; set; }
        public decimal CantidadDevuelta { get; set; }
        public long MontoDevuelto { get; set; }
        public string Estado => VentaFolio > 0 ? "Comprobante " + VentaFolio.ToString("000000")
            : CantidadDevuelta == 0 ? "" : CantidadDevuelta >= CantidadVendida ? "Devuelta" : "Devuelta en parte";
    }

    public class SesionCaja
    {
        public int Id { get; set; }
        public int UsuarioId { get; set; }
        public string UsuarioNombre { get; set; }
        public int CajaId { get; set; }
        public string CajaNombre { get; set; }
        /// <summary>Lista de precios de la caja; null = precio normal.</summary>
        public int? ListaId { get; set; }
        public DateTime AbiertaEn { get; set; }
        public long MontoInicial { get; set; }
    }

    public class ResumenCaja
    {
        public int CantidadVentas { get; set; }
        /// <summary>Lo vendido con cada forma de pago: las que se usan hoy y las que ya no, si tienen ventas.</summary>
        public List<PagoVenta> Pagos { get; set; } = new List<PagoVenta>();
        public long Efectivo => Pagos.Where(p => p.MedioPago == MediosPago.Efectivo).Sum(p => p.Monto);
        public long AbonosEfectivo { get; set; }
        public long AbonosOtros { get; set; }
        public long Ingresos { get; set; }
        public long Retiros { get; set; }
        public long DevueltoEfectivo { get; set; }
        public long DevueltoOtros { get; set; }
        public long MontoInicial { get; set; }
        public long TotalVentas => Pagos.Sum(p => p.Monto);
        /// <summary>Lo que debería haber en el cajón.</summary>
        public long EfectivoEsperado => MontoInicial + Efectivo + AbonosEfectivo + Ingresos - Retiros - DevueltoEfectivo;
    }
}
