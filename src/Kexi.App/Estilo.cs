using System;
using System.Drawing;
using System.Linq;

namespace Kexi.App
{
    /// <summary>Una combinación de colores. Lo que no está aquí es igual en todas.</summary>
    internal class Paleta
    {
        public string Clave, Nombre;
        /// <summary>Menú lateral: fondo, opción bajo el mouse y texto secundario.</summary>
        public Color Lateral, LateralResalte, LateralSuave;
        /// <summary>Botones principales, selección y títulos.</summary>
        public Color Primario, PrimarioResalte;
        /// <summary>Tono muy claro del primario (encabezados de tabla) y uno medio (barras del gráfico).</summary>
        public Color Suave, Medio;
    }

    /// <summary>Colores y fuentes comunes. Segoe UI viene incluida desde Windows 7.</summary>
    internal static class Estilo
    {
        public static readonly Font Normal = new Font("Segoe UI", 10f);
        public static readonly Font Negrita = new Font("Segoe UI", 10f, FontStyle.Bold);
        public static readonly Font Titulo = new Font("Segoe UI", 20f, FontStyle.Bold);
        public static readonly Font Subtitulo = new Font("Segoe UI", 11f);
        public static readonly Font Seccion = new Font("Segoe UI", 12f, FontStyle.Bold);
        public static readonly Font Chica = new Font("Segoe UI", 9f);

        public static readonly Paleta[] Paletas =
        {
            new Paleta
            {
                Clave = "AZUL", Nombre = "Azul",
                Lateral = Rgb(0x16263F), LateralResalte = Rgb(0x26406A), LateralSuave = Rgb(0xA9B8D0),
                Primario = Rgb(0x1E5FB4), PrimarioResalte = Rgb(0x184E95), Suave = Rgb(0xE6EDF7), Medio = Rgb(0x86AADB)
            },
            new Paleta
            {
                Clave = "TURQUESA", Nombre = "Turquesa",
                Lateral = Rgb(0x103A3E), LateralResalte = Rgb(0x1B5A5F), LateralSuave = Rgb(0xA5C6C8),
                Primario = Rgb(0x0B7278), PrimarioResalte = Rgb(0x085B60), Suave = Rgb(0xE1F0F0), Medio = Rgb(0x74B3B6)
            },
            new Paleta
            {
                Clave = "VIOLETA", Nombre = "Violeta",
                Lateral = Rgb(0x2C2347), LateralResalte = Rgb(0x483A73), LateralSuave = Rgb(0xBDB3D6),
                Primario = Rgb(0x6440B0), PrimarioResalte = Rgb(0x513391), Suave = Rgb(0xEEE9F8), Medio = Rgb(0xA892D8)
            }
        };

        /// <summary>Colores en uso en este equipo.</summary>
        public static Paleta Actual { get; private set; } = Paletas[0];

        /// <summary>Las ventanas toman los colores al abrirse: las que ya están abiertas no cambian.</summary>
        public static void Usar(string clave) =>
            Actual = Paletas.FirstOrDefault(p => p.Clave.Equals(clave ?? "", StringComparison.OrdinalIgnoreCase)) ?? Paletas[0];

        public static Color Primario => Actual.Primario;
        public static readonly Color Fondo = Rgb(0xF3F5F8);
        public static readonly Color Superficie = Color.White;
        public static readonly Color Borde = Rgb(0xD5DAE2);
        public static readonly Color Texto = Rgb(0x1F2530);
        public static readonly Color TextoSuave = Rgb(0x5C6470);
        public static readonly Color Apagado = Rgb(0x9AA1AC);
        public static readonly Color FilaAlterna = Rgb(0xF8F9FB);
        /// <summary>Amarillo suave = se puede escribir en esa celda.</summary>
        public static readonly Color Editable = Rgb(0xFFFCE6);
        public static readonly Color Ok = Rgb(0x1E823C);
        public static readonly Color OkResalte = Rgb(0x176930);
        public static readonly Color Error = Rgb(0xBE2828);

        private static Color Rgb(int c) => Color.FromArgb(c >> 16 & 255, c >> 8 & 255, c & 255);

        private static float _escala;
        /// <summary>Medida en pixeles ajustada a la escala de la pantalla (100 %, 125 %, 150 %...).</summary>
        public static int Px(int medida)
        {
            if (_escala == 0)
                using (var g = Graphics.FromHwnd(IntPtr.Zero)) _escala = Math.Max(1f, g.DpiX / 96f);
            return (int)Math.Round(medida * _escala);
        }
    }
}
