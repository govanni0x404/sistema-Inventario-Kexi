using System;

namespace Kexi.Core
{
    /// <summary>
    /// Códigos de barra EAN-13 propios del local. Usa los prefijos 20 a 29, reservados
    /// para uso interno de las tiendas: no chocan con los códigos que traen los productos de fábrica.
    /// </summary>
    public static class Ean13
    {
        /// <summary>Prefijo (20-29) + ID del producto con 10 dígitos + dígito verificador.</summary>
        public static string Generar(int productoId, int prefijo = 20)
        {
            if (productoId <= 0) throw new ArgumentOutOfRangeException(nameof(productoId));
            if (prefijo < 20 || prefijo > 29) throw new ArgumentOutOfRangeException(nameof(prefijo));
            var base12 = prefijo.ToString("00") + productoId.ToString("0000000000");
            return base12 + DigitoVerificador(base12);
        }

        /// <summary>Dígito verificador de los primeros 12 dígitos (pesos 1 y 3 alternados).</summary>
        public static char DigitoVerificador(string base12)
        {
            int suma = 0;
            for (int i = 0; i < 12; i++) suma += (base12[i] - '0') * (i % 2 == 0 ? 1 : 3);
            return (char)('0' + (10 - suma % 10) % 10);
        }
    }
}
