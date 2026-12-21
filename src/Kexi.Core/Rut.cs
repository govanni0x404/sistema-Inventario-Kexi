using System;
using System.Text;

namespace Kexi.Core
{
    /// <summary>Validación y formato del RUT chileno (ej: 12.345.678-5).</summary>
    public static class Rut
    {
        /// <summary>Deja solo números y K mayúscula: "12.345.678-k" → "12345678K".</summary>
        public static string Limpiar(string rut)
        {
            if (string.IsNullOrWhiteSpace(rut)) return string.Empty;
            var sb = new StringBuilder(rut.Length);
            foreach (var c in rut.ToUpperInvariant())
                if (char.IsDigit(c) || c == 'K') sb.Append(c);
            return sb.ToString();
        }

        /// <summary>Calcula el dígito verificador (módulo 11) para el cuerpo del RUT.</summary>
        public static char CalcularDv(long cuerpo)
        {
            int suma = 0, factor = 2;
            while (cuerpo > 0)
            {
                suma += (int)(cuerpo % 10) * factor;
                cuerpo /= 10;
                factor = factor == 7 ? 2 : factor + 1;
            }
            int resto = 11 - (suma % 11);
            return resto == 11 ? '0' : resto == 10 ? 'K' : (char)('0' + resto);
        }

        public static bool EsValido(string rut)
        {
            var limpio = Limpiar(rut);
            if (limpio.Length < 2 || limpio.Length > 9) return false;
            var cuerpoTxt = limpio.Substring(0, limpio.Length - 1);
            if (cuerpoTxt.IndexOf('K') >= 0) return false;
            if (!long.TryParse(cuerpoTxt, out var cuerpo) || cuerpo <= 0) return false;
            return CalcularDv(cuerpo) == limpio[limpio.Length - 1];
        }

        /// <summary>Formato con puntos y guion: "123456785" → "12.345.678-5".</summary>
        public static string Formatear(string rut)
        {
            var limpio = Limpiar(rut);
            if (limpio.Length < 2) return limpio;
            var cuerpo = limpio.Substring(0, limpio.Length - 1);
            var dv = limpio[limpio.Length - 1];
            var sb = new StringBuilder();
            int cuenta = 0;
            for (int i = cuerpo.Length - 1; i >= 0; i--)
            {
                sb.Insert(0, cuerpo[i]);
                if (++cuenta % 3 == 0 && i > 0) sb.Insert(0, '.');
            }
            return sb.Append('-').Append(dv).ToString();
        }
    }
}
