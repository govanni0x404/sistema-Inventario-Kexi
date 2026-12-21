using System;
using System.Security.Cryptography;

namespace Kexi.Core
{
    /// <summary>Guarda las claves de usuario cifradas con PBKDF2 (nunca en texto plano).</summary>
    public static class ClaveHasher
    {
        private const int Iteraciones = 20000; // suficiente y rápido incluso en un Celeron
        private const int LargoSal = 16;
        private const int LargoHash = 32;

        /// <summary>Devuelve "iteraciones.sal.hash" en Base64.</summary>
        public static string Hashear(string clave)
        {
            var sal = new byte[LargoSal];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(sal);
            var hash = Derivar(clave, sal, Iteraciones);
            return $"{Iteraciones}.{Convert.ToBase64String(sal)}.{Convert.ToBase64String(hash)}";
        }

        public static bool Verificar(string clave, string guardado)
        {
            if (string.IsNullOrEmpty(guardado)) return false;
            var partes = guardado.Split('.');
            if (partes.Length != 3 || !int.TryParse(partes[0], out var iter)) return false;
            var sal = Convert.FromBase64String(partes[1]);
            var esperado = Convert.FromBase64String(partes[2]);
            var real = Derivar(clave, sal, iter);
            // Comparación en tiempo constante
            int dif = esperado.Length ^ real.Length;
            for (int i = 0; i < Math.Min(esperado.Length, real.Length); i++) dif |= esperado[i] ^ real[i];
            return dif == 0;
        }

        private static byte[] Derivar(string clave, byte[] sal, int iter)
        {
            using (var pbkdf2 = new Rfc2898DeriveBytes(clave ?? string.Empty, sal, iter, HashAlgorithmName.SHA256))
                return pbkdf2.GetBytes(LargoHash);
        }
    }
}
