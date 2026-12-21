using System.Drawing;

namespace Kexi.App
{
    /// <summary>Colores y fuentes comunes. Segoe UI viene incluida desde Windows 7.</summary>
    internal static class Estilo
    {
        public static readonly Font Normal = new Font("Segoe UI", 10f);
        public static readonly Font Negrita = new Font("Segoe UI", 10f, FontStyle.Bold);
        public static readonly Font Titulo = new Font("Segoe UI", 20f, FontStyle.Bold);
        public static readonly Font Subtitulo = new Font("Segoe UI", 11f);

        public static readonly Color Fondo = Color.FromArgb(245, 246, 248);
        public static readonly Color Primario = Color.FromArgb(30, 90, 160);
        public static readonly Color TextoSuave = Color.FromArgb(100, 105, 115);
        public static readonly Color Ok = Color.FromArgb(30, 130, 60);
        public static readonly Color Error = Color.FromArgb(190, 40, 40);
    }
}
