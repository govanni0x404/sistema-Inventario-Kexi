using System;
using System.Collections.Generic;
using System.Linq;

namespace Kexi.Core
{
    public class Cliente
    {
        public int Id { get; set; }
        public string Rut { get; set; }
        public string Nombre { get; set; }
        public string Giro { get; set; }
        public string Telefono { get; set; }
        public string Email { get; set; }
        public string Direccion { get; set; }
        public string Comuna { get; set; }
        /// <summary>Lista de precios que le corresponde; null = precio normal.</summary>
        public int? ListaId { get; set; }
        /// <summary>Cuánto puede quedar debiendo; null = no se le vende a crédito.</summary>
        public long? CreditoLimite { get; set; }
        /// <summary>Días que tiene para pagar cada compra.</summary>
        public int CreditoDias { get; set; } = 30;
        public bool Activo { get; set; } = true;
        public override string ToString() => Nombre;
    }

    /// <summary>Nota de crédito interna: devuelve toda la venta o una parte.</summary>
    public class NotaCredito
    {
        public int Id { get; set; }
        public int Folio { get; set; }
        public DateTime Fecha { get; set; }
        public int VentaId { get; set; }
        public int VentaFolio { get; set; }
        public decimal IvaPorcentaje { get; set; }
        /// <summary>Administrador que la autorizó.</summary>
        public string UsuarioNombre { get; set; }
        public string ClienteNombre { get; set; }
        public string ClienteRut { get; set; }
        /// <summary>Caja abierta en el equipo; obligatoria si se devuelve efectivo.</summary>
        public int? SesionCajaId { get; set; }
        public string Motivo { get; set; }
        public bool DevuelveStock { get; set; } = true;
        public string MedioPago { get; set; }
        public string MedioNombre { get; set; }
        /// <summary>Dinero entregado; en efectivo, redondeado a $10.</summary>
        public long MontoDevuelto { get; set; }
        public List<LineaNota> Lineas { get; set; } = new List<LineaNota>();

        public long Total => Lineas.Sum(l => l.Monto);
        public long Exento => Lineas.Where(l => !l.AfectoIva).Sum(l => l.Monto);
        public void DesglosarIva(out long neto, out long iva) => Clp.DesglosarIva(Total - Exento, IvaPorcentaje, out neto, out iva);

        public static long MontoAEntregar(long total, string medio) => medio == MediosPago.Efectivo ? Clp.RedondearEfectivo(total) : total;
    }

    public class LineaNota
    {
        public int VentaDetalleId { get; set; }
        public string Descripcion { get; set; }
        public decimal Cantidad { get; set; }
        public bool EsPeso { get; set; }
        public bool AfectoIva { get; set; }
        public long Monto { get; set; }
    }

    /// <summary>
    /// Cuánto dinero corresponde a cada producto devuelto, contando los descuentos de la venta.
    /// Aunque se devuelva por partes, la suma nunca se pasa ni le falta un peso respecto de lo cobrado.
    /// </summary>
    public static class CalculoDevolucion
    {
        /// <summary>Lo que el cliente pagó por cada línea: su total menos su parte del descuento general.</summary>
        public static Dictionary<int, long> PagadoPorLinea(Venta v)
        {
            long subtotal = v.Lineas.Sum(l => l.Total), acumulado = 0, repartido = 0;
            var r = new Dictionary<int, long>();
            // Primero lo afecto a IVA: así el IVA devuelto cuadra con el de la venta
            foreach (var l in v.Lineas.OrderByDescending(l => l.AfectoIva).ThenBy(l => l.Id))
            {
                acumulado += l.Total;
                long hasta = subtotal == 0 ? 0 : Redondear((decimal)v.Descuento * acumulado / subtotal);
                r[l.Id] = l.Total - (hasta - repartido);
                repartido = hasta;
            }
            return r;
        }

        /// <param name="yaDevuelta">Cantidad de esta línea devuelta en notas anteriores.</param>
        public static long Monto(long pagadoLinea, decimal cantidadVendida, decimal yaDevuelta, decimal aDevolver) =>
            Redondear(pagadoLinea * (yaDevuelta + aDevolver) / cantidadVendida) - Redondear(pagadoLinea * yaDevuelta / cantidadVendida);

        private static long Redondear(decimal x) => (long)Math.Round(x, 0, MidpointRounding.AwayFromZero);
    }
}
