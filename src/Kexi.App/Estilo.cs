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
        /// <summary>Solo tema oscuro: el primario aclarado para textos e íconos, y el encabezado de las tablas.</summary>
        public Color Acento, SuaveOscuro;
    }

    /// <summary>Fondos, textos y avisos: un juego para el tema claro y otro para el oscuro.</summary>
    internal class Neutros
    {
        public Color Fondo, Superficie, Borde, BordeCampo, LineaTabla, Texto, TextoSuave, Apagado, FilaAlterna, Editable, Campo, Ok, Error;
    }

    /// <summary>Colores y fuentes comunes. Segoe UI viene incluida desde Windows 7.</summary>
    internal static class Estilo
    {
        public static Font Normal { get; private set; }
        public static Font Negrita { get; private set; }
        public static Font Titulo { get; private set; }
        public static Font Subtitulo { get; private set; }
        public static Font Seccion { get; private set; }
        public static Font Chica { get; private set; }

        private static float _letra = 1f;
        /// <summary>Tamaño de letra elegido en este equipo, en porcentaje.</summary>
        public static int Letra => (int)Math.Round(_letra * 100);

        /// <summary>Toda la letra de Kexi se crea aquí, para respetar el tamaño elegido.</summary>
        public static Font Fuente(float puntos, FontStyle estilo = FontStyle.Regular) => new Font("Segoe UI", puntos * _letra, estilo);

        public static readonly Paleta[] Paletas =
        {
            new Paleta
            {
                Clave = "AZUL", Nombre = "Azul",
                Lateral = Rgb(0x16263F), LateralResalte = Rgb(0x26406A), LateralSuave = Rgb(0xA9B8D0),
                Primario = Rgb(0x1E5FB4), PrimarioResalte = Rgb(0x184E95), Suave = Rgb(0xE6EDF7), Medio = Rgb(0x86AADB), Acento = Rgb(0x8AB4F0), SuaveOscuro = Rgb(0x2A3A52)
            },
            new Paleta
            {
                Clave = "TURQUESA", Nombre = "Turquesa",
                Lateral = Rgb(0x103A3E), LateralResalte = Rgb(0x1B5A5F), LateralSuave = Rgb(0xA5C6C8),
                Primario = Rgb(0x0B7278), PrimarioResalte = Rgb(0x085B60), Suave = Rgb(0xE1F0F0), Medio = Rgb(0x74B3B6), Acento = Rgb(0x6CC5C9), SuaveOscuro = Rgb(0x1F3F42)
            },
            new Paleta
            {
                Clave = "VIOLETA", Nombre = "Violeta",
                Lateral = Rgb(0x2C2347), LateralResalte = Rgb(0x483A73), LateralSuave = Rgb(0xBDB3D6),
                Primario = Rgb(0x6440B0), PrimarioResalte = Rgb(0x513391), Suave = Rgb(0xEEE9F8), Medio = Rgb(0xA892D8), Acento = Rgb(0xBBA6EC), SuaveOscuro = Rgb(0x3A3153)
            }
        };

        public static readonly Neutros Claros = new Neutros
        {
            Fondo = Rgb(0xF3F5F8), Superficie = Color.White, Borde = Rgb(0xDCE1E9), BordeCampo = Rgb(0xB4BDCA), LineaTabla = Rgb(0xE6E9EE), Texto = Rgb(0x1F2530), TextoSuave = Rgb(0x5C6470),
            Apagado = Rgb(0x9AA1AC), FilaAlterna = Rgb(0xF8F9FB), Editable = Rgb(0xFFFCE6), Campo = Color.White, Ok = Rgb(0x1E823C), Error = Rgb(0xBE2828)
        };

        public static readonly Neutros Oscuros = new Neutros
        {
            Fondo = Rgb(0x1A1D23), Superficie = Rgb(0x23272F), Borde = Rgb(0x3B424E), BordeCampo = Rgb(0x596272), LineaTabla = Rgb(0x323842), Texto = Rgb(0xE8EAED), TextoSuave = Rgb(0xA8AFBA),
            Apagado = Rgb(0x7D8591), FilaAlterna = Rgb(0x272C35), Editable = Rgb(0x3D3A22), Campo = Rgb(0x2E333D), Ok = Rgb(0x5CC27C), Error = Rgb(0xFF8A80)
        };

        /// <summary>Colores en uso en este equipo.</summary>
        public static Paleta Actual { get; private set; } = Paletas[0];
        public static bool Oscuro { get; private set; }
        private static Neutros _n = Claros;

        static Estilo() => Usar("", false, 100);

        /// <summary>Las ventanas toman los colores y la letra al abrirse: las que ya están abiertas no cambian.</summary>
        public static void Usar(string colores, bool oscuro, int letra)
        {
            Actual = Paletas.FirstOrDefault(p => p.Clave.Equals(colores ?? "", StringComparison.OrdinalIgnoreCase)) ?? Paletas[0];
            Oscuro = oscuro;
            _n = oscuro ? Oscuros : Claros;
            _letra = letra / 100f;
            Normal = Fuente(10f);
            Negrita = Fuente(10f, FontStyle.Bold);
            Titulo = Fuente(20f, FontStyle.Bold);
            Subtitulo = Fuente(11f);
            Seccion = Fuente(12f, FontStyle.Bold);
            Chica = Fuente(9f);
        }

        /// <summary>Fondo de botones y selección, siempre con letra blanca encima.</summary>
        public static Color Primario => Actual.Primario;
        /// <summary>El color del tema para textos, íconos y lo destacado: se lee bien en claro y en oscuro.</summary>
        public static Color Acento => Oscuro ? Actual.Acento : Actual.Primario;
        /// <summary>Barras del gráfico que no están destacadas.</summary>
        public static Color Barra => Oscuro ? Actual.Primario : Actual.Medio;
        public static Color Suave => Oscuro ? Actual.SuaveOscuro : Actual.Suave;
        public static Color Fondo => _n.Fondo;
        public static Color Superficie => _n.Superficie;
        public static Color Borde => _n.Borde;
        /// <summary>Borde de las casillas: más marcado, para que se note dónde escribir.</summary>
        public static Color BordeCampo => _n.BordeCampo;
        public static Color LineaTabla => _n.LineaTabla;
        public static Color Texto => _n.Texto;
        public static Color TextoSuave => _n.TextoSuave;
        public static Color Apagado => _n.Apagado;
        public static Color FilaAlterna => _n.FilaAlterna;
        /// <summary>Amarillo suave = se puede escribir en esa celda.</summary>
        public static Color Editable => _n.Editable;
        /// <summary>Fondo de las casillas donde se escribe.</summary>
        public static Color Campo => _n.Campo;
        public static Color Ok => _n.Ok;
        public static Color Error => _n.Error;
        /// <summary>Verde de fondo (Cobrar, vuelto), con letra blanca encima.</summary>
        public static readonly Color OkFondo = Rgb(0x1E823C);
        public static readonly Color OkResalte = Rgb(0x176930);

        private static Color Rgb(int c) => Color.FromArgb(c >> 16 & 255, c >> 8 & 255, c & 255);

        private static float _escala;
        /// <summary>Medida en pixeles ajustada a la escala de la pantalla (100 %, 125 %, 150 %...) y al tamaño de letra.</summary>
        public static int Px(int medida)
        {
            if (_escala == 0)
                using (var g = Graphics.FromHwnd(IntPtr.Zero)) _escala = Math.Max(1f, g.DpiX / 96f);
            return (int)Math.Round(medida * _escala * _letra);
        }
    }
}
