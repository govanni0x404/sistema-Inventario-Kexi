using System;
using System.Globalization;

namespace Kexi.Core
{
    /// <summary>Pesos chilenos: siempre enteros (sin decimales), con IVA incluido en el precio.</summary>
    public static class Clp
    {
        private static readonly CultureInfo Chile = CultureInfo.GetCultureInfo("es-CL");

        /// <summary>12345 → "$12.345"</summary>
        public static string Formatear(long monto)
        {
            return (monto < 0 ? "-$" : "$") + Math.Abs(monto).ToString("N0", Chile);
        }

        /// <summary>
        /// Redondeo del pago en efectivo (Ley 20.956): terminación 1 a 5 baja a 0, 6 a 9 sube a 10.
        /// Solo se aplica al pago en efectivo, nunca al pago con tarjeta o transferencia.
        /// </summary>
        public static long RedondearEfectivo(long monto)
        {
            long resto = monto % 10;
            if (resto < 0) resto += 10;
            return resto <= 5 ? monto - resto : monto + (10 - resto);
        }

        /// <summary>Separa un total con IVA incluido en neto e IVA. El IVA es la diferencia, así la suma siempre cuadra.</summary>
        public static void DesglosarIva(long totalConIva, decimal porcentajeIva, out long neto, out long iva)
        {
            neto = (long)Math.Round(totalConIva / (1m + porcentajeIva / 100m), MidpointRounding.AwayFromZero);
            iva = totalConIva - neto;
        }

        /// <summary>Precio de venta para ganar ese porcentaje sobre el costo. Costo y precio van los dos con IVA (o los dos sin, si es exento).
        /// Sube a la decena, para que se pueda pagar justo en efectivo.</summary>
        public static long SugerirPrecio(long costoBruto, decimal margen) =>
            (long)(Math.Ceiling(Math.Round(costoBruto * (1 + margen / 100m), 4) / 10m) * 10m);
    }
}
