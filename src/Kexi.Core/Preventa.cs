using System;
using System.Collections.Generic;

namespace Kexi.Core
{
    public static class TiposPreventa
    {
        public const string Preventa = "PREVENTA";
        public const string Espera = "ESPERA";
        public const string Cotizacion = "COTIZACION";
        public static string Nombre(string tipo) => tipo == Espera ? "En espera" : tipo == Cotizacion ? "Cotización" : "Preventa";
    }

    /// <summary>Venta armada que todavía no se cobra: preventa, venta en espera o cotización.</summary>
    public class Preventa
    {
        public int Id { get; set; }
        public int Numero { get; set; }
        public string Tipo { get; set; } = TiposPreventa.Preventa;
        public DateTime Fecha { get; set; }
        /// <summary>Sube con cada cambio: así la caja no cobra una versión vieja.</summary>
        public int Version { get; set; }
        public string VendedorNombre { get; set; }
        public string EquipoNombre { get; set; }
        public int? ClienteId { get; set; }
        public string ClienteNombre { get; set; }
        public string ClienteRut { get; set; }
        public int? ListaId { get; set; }
        public long Descuento { get; set; }
        public int? DescuentoAutorizaId { get; set; }
        /// <summary>No se guarda: la caja abierta desde donde se guarda, para aceptar su lista de precios.</summary>
        public int? SesionCajaId { get; set; }
        /// <summary>Hasta ese día se respetan sus precios.</summary>
        public DateTime ValidaHasta { get; set; } = DateTime.Today;
        public string Nota { get; set; }
        public DateTime? AnuladaEn { get; set; }
        /// <summary>Comprobante con que se cobró, o null.</summary>
        public int? VentaFolio { get; set; }
        public decimal IvaPorcentaje { get; set; }
        /// <summary>Solo en los listados: total ya con descuento.</summary>
        public long Total { get; set; }
        public List<LineaVenta> Lineas { get; set; } = new List<LineaVenta>();

        /// <summary>Lo que se le dice al cajero, y se puede escribir en la casilla de escanear.</summary>
        public string Codigo => "P" + Numero;
        public bool Pendiente => AnuladaEn == null && VentaFolio == null;
        public bool Vencida => ValidaHasta < DateTime.Today;
        public string Estado => VentaFolio.HasValue ? "Cobrada: " + VentaFolio.Value.ToString("000000") : AnuladaEn.HasValue ? "Anulada" : Vencida ? "Vencida" : "Pendiente";
        public TotalesVenta Totales => TotalesVenta.Calcular(Lineas, Descuento, IvaPorcentaje);
    }
}
