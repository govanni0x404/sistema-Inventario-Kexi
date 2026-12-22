using System;
using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>Logo del negocio: se guarda achicado, en PNG, dentro de la base de datos.</summary>
    public static class LogoRepo
    {
        private const int AnchoMaximo = 480, AltoMaximo = 240;

        /// <summary>El logo en PNG, o null si no hay.</summary>
        public static byte[] Obtener()
        {
            using (var cn = Db.Abrir())
                return cn.QueryFirstOrDefault<byte[]>("SELECT DATOS FROM IMAGENES WHERE CLAVE = 'LOGO'");
        }

        /// <param name="png">null = quitar el logo.</param>
        public static void Guardar(byte[] png)
        {
            using (var cn = Db.Abrir()) Guardar(cn, null, png);
        }

        internal static void Guardar(IDbConnection cn, IDbTransaction tx, byte[] png)
        {
            if (png == null) cn.Execute("DELETE FROM IMAGENES WHERE CLAVE = 'LOGO'", transaction: tx);
            else cn.Execute("UPDATE OR INSERT INTO IMAGENES (CLAVE, DATOS) VALUES ('LOGO', @png) MATCHING (CLAVE)", new { png }, tx);
        }

        /// <summary>Lee una imagen del disco y la deja del tamaño que se usa, para que abrir y vender siga siendo rápido.</summary>
        public static byte[] Preparar(string archivo)
        {
            try
            {
                using (var original = new Bitmap(new MemoryStream(File.ReadAllBytes(archivo))))
                {
                    float f = Math.Min(1f, Math.Min(AnchoMaximo / (float)original.Width, AltoMaximo / (float)original.Height));
                    using (var chica = new Bitmap(Math.Max(1, (int)(original.Width * f)), Math.Max(1, (int)(original.Height * f)), PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(chica))
                    using (var ms = new MemoryStream())
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(original, new Rectangle(0, 0, chica.Width, chica.Height));
                        chica.Save(ms, ImageFormat.Png);
                        return ms.ToArray();
                    }
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is OutOfMemoryException || ex is ExternalException)
            {
                throw new ValidacionException("Ese archivo no es una imagen que se pueda usar. Elija un PNG, JPG o BMP.");
            }
        }

        /// <summary>El logo en grises sobre fondo blanco, como lo necesita el comprobante. null si no hay o está dañado.</summary>
        internal static ImagenTicket ParaTicket(byte[] png)
        {
            if (png == null) return null;
            try
            {
                using (var logo = new Bitmap(new MemoryStream(png)))
                using (var b = new Bitmap(logo.Width, logo.Height, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(b))
                    {
                        g.Clear(Color.White);
                        g.DrawImage(logo, new Rectangle(0, 0, b.Width, b.Height));
                    }
                    var gris = new byte[b.Width * b.Height];
                    var datos = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                    var fila = new byte[b.Width * 3];
                    for (int y = 0; y < b.Height; y++)
                    {
                        Marshal.Copy(datos.Scan0 + y * datos.Stride, fila, 0, fila.Length);
                        for (int x = 0; x < b.Width; x++)
                            gris[y * b.Width + x] = (byte)((fila[x * 3] * 114 + fila[x * 3 + 1] * 587 + fila[x * 3 + 2] * 299) / 1000);
                    }
                    b.UnlockBits(datos);
                    return new ImagenTicket { Ancho = b.Width, Alto = b.Height, Gris = gris };
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is OutOfMemoryException || ex is ExternalException) { return null; }
        }
    }
}
