using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Kexi.Core
{
    /// <summary>
    /// Convierte un código en barras. Devuelve un '1' por cada barra negra y un '0' por cada espacio, todas del mismo ancho.
    /// EAN-13, EAN-8 y UPC-A cuando el número es válido; si no, Code 128, que leen todos los lectores.
    /// </summary>
    public static class CodigoBarras
    {
        private static readonly string[] L = { "0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011" };
        private static readonly string[] Paridad = { "LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL" };
        // Anchos de barra, espacio, barra... de cada símbolo de Code 128 (0 a 105)
        private const string C128 = "212222222122222221121223121322131222122213122312132212221213221312231212112232122132122231113222123122123221223211221132221231213212223112312131311222321122321221312212322112322211212123212321232121111323131123131321112313132113132311211313231113231311112133112331132131113123113321133121313121211331231131213113213311213131311123311321331121312113312311332111314111221411431111111224111422121124121421141122141221112214112412122114122411142112142211241211221114413111241112134111111242121142121241114212124112124211411212421112421211212141214121412121111143111341131141114113114311411113411311113141114131311141411131211412211214211232";

        /// <summary>null si el código tiene letras que un lector no puede leer (tildes, ñ).</summary>
        public static string Crear(string codigo)
        {
            codigo = (codigo ?? "").Trim();
            if (codigo.Length == 0 || codigo.Any(c => c < 32 || c > 126)) return null;
            if (codigo.All(c => c >= '0' && c <= '9'))
            {
                if (codigo.Length == 13 && Verifica(codigo)) return Ean13(codigo);
                if (codigo.Length == 12 && Verifica("0" + codigo)) return Ean13("0" + codigo); // UPC-A
                if (codigo.Length == 8 && Verifica("00000" + codigo)) return Ean8(codigo);
            }
            return Code128(codigo);
        }

        private static bool Verifica(string trece) => Kexi.Core.Ean13.DigitoVerificador(trece.Substring(0, 12)) == trece[12];

        private static string R(char d) => new string(L[d - '0'].Select(c => c == '0' ? '1' : '0').ToArray());
        private static string G(char d) => new string(R(d).Reverse().ToArray());

        private static string Ean13(string c)
        {
            var paridad = Paridad[c[0] - '0'];
            return "101" + string.Concat(Enumerable.Range(0, 6).Select(i => paridad[i] == 'L' ? L[c[i + 1] - '0'] : G(c[i + 1]))) + "01010" + string.Concat(c.Substring(7).Select(R)) + "101";
        }

        private static string Ean8(string c) => "101" + string.Concat(c.Substring(0, 4).Select(d => L[d - '0'])) + "01010" + string.Concat(c.Substring(4).Select(R)) + "101";

        private static string Code128(string c)
        {
            var v = new List<int>();
            // Solo números y en cantidad par: van de a dos (juego C) y ocupa la mitad. Lo demás, letra por letra (juego B)
            if (c.Length >= 4 && c.Length % 2 == 0 && c.All(char.IsDigit))
            {
                v.Add(105);
                for (int i = 0; i < c.Length; i += 2) v.Add((c[i] - '0') * 10 + c[i + 1] - '0');
            }
            else
            {
                v.Add(104);
                v.AddRange(c.Select(x => x - 32));
            }
            v.Add((v[0] + v.Skip(1).Select((x, i) => x * (i + 1)).Sum()) % 103);
            var sb = new StringBuilder();
            foreach (var x in v) Anchos(sb, C128.Substring(x * 6, 6));
            Anchos(sb, "2331112"); // fin
            return sb.ToString();
        }

        private static void Anchos(StringBuilder sb, string anchos)
        {
            for (int i = 0; i < anchos.Length; i++) sb.Append(i % 2 == 0 ? '1' : '0', anchos[i] - '0');
        }
    }

    /// <summary>Lo que lleva una etiqueta.</summary>
    public class Etiqueta
    {
        public string Nombre { get; set; }
        public string Codigo { get; set; }
        /// <summary>Con IVA. null = no se muestra.</summary>
        public long? Precio { get; set; }
        public bool EsPeso { get; set; }
        public int Cantidad { get; set; } = 1;
    }

    /// <summary>Cómo se reparten las etiquetas en una hoja carta. Son las medidas de las hojas autoadhesivas más comunes.</summary>
    public class FormatoEtiqueta
    {
        public string Nombre { get; private set; }
        public int Columnas { get; private set; }
        public int Filas { get; private set; }
        public float Ancho { get; private set; }
        public float Alto { get; private set; }
        public float Arriba { get; private set; }
        /// <summary>De una etiqueta a la del lado.</summary>
        public float Paso { get; private set; }
        public float Izquierda => (Hoja.AnchoMm - (Columnas - 1) * Paso - Ancho) / 2;
        public int PorHoja => Columnas * Filas;
        public override string ToString() => Nombre;

        public static readonly FormatoEtiqueta[] Todos =
        {
            new FormatoEtiqueta { Nombre = "30 por hoja (67 x 25 mm)", Columnas = 3, Filas = 10, Ancho = 66.7f, Alto = 25.4f, Arriba = 12.7f, Paso = 69.85f },
            new FormatoEtiqueta { Nombre = "14 por hoja (102 x 34 mm)", Columnas = 2, Filas = 7, Ancho = 101.6f, Alto = 33.87f, Arriba = 21.2f, Paso = 104.8f },
            new FormatoEtiqueta { Nombre = "10 por hoja (102 x 51 mm)", Columnas = 2, Filas = 5, Ancho = 101.6f, Alto = 50.8f, Arriba = 12.7f, Paso = 104.8f }
        };
    }

    public static class HojaEtiquetas
    {
        public const int Maximo = 3000;
        // Cada barra: 4 puntos de una impresora de 300 ppp u 8 de una de 600, para que todas salgan parejas
        private const float Modulo = 4 * 25.4f / 300, ModuloMinimo = 2 * 25.4f / 300;
        private const int Blanco = 10; // espacio libre a cada lado, en barras: sin él el lector no lo reconoce

        /// <param name="desde">En qué etiqueta de la primera hoja empieza (1 = la primera), para aprovechar una hoja ya usada.</param>
        /// <param name="guias">Líneas suaves para recortar, si se imprime en papel común.</param>
        public static Hoja Crear(IEnumerable<Etiqueta> etiquetas, FormatoEtiqueta f, int desde = 1, bool codigo = true, bool guias = false)
        {
            var todas = etiquetas.Where(e => e.Cantidad > 0).ToList();
            long total = todas.Sum(e => (long)e.Cantidad);
            if (total == 0) throw new ValidacionException("Agregue al menos un producto.");
            if (total > Maximo) throw new ValidacionException($"Son demasiadas etiquetas de una vez: el máximo es {Maximo}.");
            if (desde < 1 || desde > f.PorHoja) throw new ValidacionException($"La hoja tiene {f.PorHoja} etiquetas: elija desde cuál empezar.");
            var h = new Hoja();
            int lugar = desde - 1;
            foreach (var e in todas)
                for (int i = 0; i < e.Cantidad; i++)
                {
                    if (lugar == f.PorHoja) { h.NuevaPagina(); lugar = 0; }
                    float x = f.Izquierda + lugar % f.Columnas * f.Paso, y = f.Arriba + lugar / f.Columnas * f.Alto;
                    if (guias) Borde(h, x, y, f.Ancho, f.Alto);
                    Dibujar(h, e, x, y, f, codigo);
                    lugar++;
                }
            return h;
        }

        /// <summary>El código es muy largo o tiene letras que un lector no lee: esa etiqueta sale sin barras.</summary>
        public static bool CabeCodigo(string codigo, FormatoEtiqueta f) => MedirModulo(CodigoBarras.Crear(codigo), f) > 0;

        private static float MedirModulo(string barras, FormatoEtiqueta f)
        {
            if (barras == null) return 0;
            float m = Math.Min(Modulo, (f.Ancho - 4) / (barras.Length + 2 * Blanco));
            return m >= ModuloMinimo ? m : 0;
        }

        private static void Borde(Hoja h, float x, float y, float ancho, float alto)
        {
            h.Rectangulo(x, y, ancho, 0.1f, 200);
            h.Rectangulo(x, y + alto, ancho, 0.1f, 200);
            h.Rectangulo(x, y, 0.1f, alto, 200);
            h.Rectangulo(x + ancho, y, 0.1f, alto, 200);
        }

        private static void Dibujar(Hoja h, Etiqueta e, float x, float y, FormatoEtiqueta f, bool codigo)
        {
            const float borde = 3;
            float util = f.Ancho - 2 * borde, abajo = y + f.Alto - 2.2f;
            var barras = codigo ? CodigoBarras.Crear(e.Codigo) : null;
            float m = MedirModulo(barras, f), anchoBarras = m > 0 ? (barras.Length + 2 * Blanco) * m : 0;
            string precio = e.Precio.HasValue ? Clp.Formatear(e.Precio.Value) : null;

            // Nombre: arriba, hasta dos líneas
            float pn = f.Alto > 40 ? 13 : f.Alto > 30 ? 11 : 8.5f, linea = pn * 0.42f, yn = y + 1.6f;
            var lineas = Hoja.Cortar(e.Nombre, util, pn, true).ToList();
            if (lineas.Count > 2)
            {
                var ultima = lineas[1] + "...";
                while (ultima.Length > 4 && Hoja.Medir(ultima, pn, true) > util) ultima = ultima.Substring(0, ultima.Length - 4) + "...";
                lineas = new List<string> { lineas[0], ultima };
            }
            foreach (var l in lineas) h.Texto(x + borde, yn += linea, l, pn, true);
            yn += 1.8f;

            // Barras abajo a la izquierda y precio a la derecha; si no caben juntos, el precio va encima
            bool alLado = precio == null || m == 0 || util - anchoBarras + Blanco * m >= 24;
            float altoCodigo = 0;
            if (m > 0)
            {
                float libre = abajo - 3.2f - yn;
                altoCodigo = alLado ? Math.Min(libre, 20) : Math.Min(libre * 0.5f, 14);
                float xb = x + borde + (precio == null ? (util - anchoBarras) / 2 : alLado ? -Math.Min(borde - 1, Blanco * m) : 0) + Blanco * m, yb = abajo - 3.2f - altoCodigo;
                for (int i = 0; i < barras.Length;)
                {
                    int n = i;
                    while (n < barras.Length && barras[n] == barras[i]) n++;
                    if (barras[i] == '1') h.Rectangulo(xb + i * m, yb, (n - i) * m, altoCodigo);
                    i = n;
                }
                h.Texto(xb + barras.Length * m / 2, abajo, e.Codigo.Trim(), 7.5f, a: Alineacion.Centro);
            }
            else if (codigo && !string.IsNullOrWhiteSpace(e.Codigo)) h.Texto(x + borde, abajo, e.Codigo.Trim(), 7.5f, gris: 70);
            if (precio == null) return;

            float anchoPrecio = m > 0 && alLado ? util - anchoBarras + Blanco * m : util, piso = m > 0 && alLado ? abajo - 1 : abajo - 4.4f - altoCodigo; // el $ baja un poco de la línea
            float pp = Math.Min(f.Alto > 40 ? 40 : f.Alto > 30 ? 30 : 22, (piso - yn) / 0.36f);
            string kilo = e.EsPeso ? " /kg" : "";
            while (pp > 8 && Hoja.Medir(precio, pp, true) + Hoja.Medir(kilo, pp * 0.45f, false) > anchoPrecio - 1) pp -= 0.5f;
            float der = x + f.Ancho - borde;
            h.Texto(der, piso, kilo.Trim(), pp * 0.45f, a: Alineacion.Derecha);
            h.Texto(der - (kilo.Length > 0 ? Hoja.Medir(kilo, pp * 0.45f, false) : 0), piso, precio, pp, true, Alineacion.Derecha);
        }
    }
}
