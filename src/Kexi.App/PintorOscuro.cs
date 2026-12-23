using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Kexi.App
{
    /// <summary>
    /// Tema oscuro: Windows pinta por su cuenta la barra del título, las listas, las fechas y las barras de desplazamiento, siempre claras.
    /// Aquí se le pide el modo oscuro cuando lo tiene (Windows 10 y 11) y se vuelve a pintar lo que no.
    /// </summary>
    internal class PintorOscuro : NativeWindow
    {
        private const int WM_PAINT = 0x0F, WM_ERASEBKGND = 0x14, WM_PRINTCLIENT = 0x318, WM_NCDESTROY = 0x82, PRF_CLIENT = 4;
        private static readonly bool EsWindows = Type.GetType("Mono.Runtime") == null;
        private readonly Control _c;

        private PintorOscuro(Control c)
        {
            _c = c;
            void Repintar(object s, EventArgs e) => c.Invalidate();
            c.HandleCreated += (s, e) => AssignHandle(c.Handle);
            c.GotFocus += Repintar;
            c.LostFocus += Repintar;
            c.EnabledChanged += Repintar;
            if (c is ComboBox l) { l.SelectedIndexChanged += Repintar; l.DropDown += Repintar; l.DropDownClosed += Repintar; }
            if (c.IsHandleCreated) AssignHandle(c.Handle);
        }

        /// <summary>Barra del título oscura. Windows 7 y 8 no la tienen: queda como siempre.</summary>
        public static void Titulo(Form f)
        {
            if (!EsWindows || Environment.OSVersion.Version.Major < 10) return;
            int si = 1;
            try { if (DwmSetWindowAttribute(f.Handle, 20, ref si, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref si, 4); } // 19 = Windows 10 antiguos
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) { }
        }

        /// <summary>Barras de desplazamiento oscuras, si este Windows las tiene.</summary>
        public static void Desplazamiento(Control c)
        {
            if (!EsWindows || Environment.OSVersion.Version.Major < 10) return;
            void Poner(object s, EventArgs e) => SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
            c.HandleCreated += Poner;
            if (c.IsHandleCreated) Poner(null, null);
        }

        public static void Pintar(Control c)
        {
            if (EsWindows) new PintorOscuro(c);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_ERASEBKGND when Propio:
                    m.Result = (IntPtr)1;
                    return;
                case WM_PAINT when Propio && _c.Width > 0 && _c.Height > 0:
                    EnBufer(_c, g =>
                    {
                        var area = _c.ClientRectangle;
                        if (_c is DateTimePicker && Estilo.Oscuro) // Windows la dibuja en negro sobre blanco; aquí se le cambian los colores
                            using (var negro = BufferedGraphicsManager.Current.Allocate(g, area))
                            using (var b = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb))
                            {
                                Dibujar(negro.Graphics, area);
                                using (var copia = Graphics.FromImage(b)) negro.Render(copia);
                                Invertir(g, b);
                            }
                        else Dibujar(g, area);
                        if (_c is DateTimePicker && _c.ClientSize.Width == _c.Width) // aquí el borde cuadrado de Windows viene en el mismo dibujo: se tapa
                            using (var p = new Pen(Estilo.Campo, 2)) g.DrawRectangle(p, 1, 1, area.Width - 2, area.Height - 2);
                        if (_c is ComboBox || _c is DateTimePicker && _c.ClientSize.Width == _c.Width) BordeSuave.Trazar(g, _c, _c.Focused);
                    });
                    return;
                case WM_NCDESTROY:
                    base.WndProc(ref m);
                    ReleaseHandle();
                    return;
            }
            base.WndProc(ref m);
        }

        /// <summary>Atiende el "píntese" de Windows de una sola vez: se dibuja aparte y se copia listo, sin parpadeo.</summary>
        internal static void EnBufer(Control c, Action<Graphics> dibujar)
        {
            var dc = BeginPaint(c.Handle, out var ps);
            try
            {
                if (c.ClientSize.Width < 1 || c.ClientSize.Height < 1) return;
                using (var b = BufferedGraphicsManager.Current.Allocate(dc, c.ClientRectangle))
                {
                    dibujar(b.Graphics);
                    b.Render();
                }
            }
            finally { EndPaint(c.Handle, ref ps); }
        }

        /// <summary>Una casilla de texto solo se repinta cuando está apagada: ahí Windows usa un gris que no se lee.</summary>
        private bool Propio => !(_c is TextBoxBase) || !_c.Enabled;

        private void Dibujar(Graphics g, Rectangle area)
        {
            if (_c is ComboBox l) { Lista(g, area, l); return; }
            if (_c is TextBoxBase t) { TextoApagado(g, area, t); return; }
            g.Clear(Color.White);
            var dc = g.GetHdc(); // la fecha la dibuja Windows, con la parte que se está escribiendo marcada
            try
            {
                var m = Message.Create(Handle, WM_PRINTCLIENT, dc, (IntPtr)PRF_CLIENT);
                DefWndProc(ref m);
            }
            finally { g.ReleaseHdc(dc); }
        }

        internal static void Lista(Graphics g, Rectangle area, ComboBox l)
        {
            g.Clear(l.Enabled ? Estilo.Campo : Estilo.Fondo);
            int boton = SystemInformation.VerticalScrollBarWidth;
            TextRenderer.DrawText(g, l.SelectedItem == null ? "" : l.GetItemText(l.SelectedItem), l.Font, new Rectangle(area.X + 2, area.Y, area.Width - boton - 4, area.Height),
                l.Enabled ? Estilo.Texto : Estilo.Apagado, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            Flecha(g, area.Right - boton / 2f - 1, area.Height / 2f, true, l.Enabled);
        }

        internal static void TextoApagado(Graphics g, Rectangle area, TextBoxBase t)
        {
            g.Clear(Estilo.Fondo);
            if (t.ClientSize.Width == t.Width && !(t.Parent is UpDownBase)) // el borde es parte de la casilla: también hay que dibujarlo
            {
                using (var p = new Pen(Estilo.Borde)) g.DrawRectangle(p, 0, 0, area.Width - 1, area.Height - 1);
                area.Inflate(-3, -3);
            }
            var lado = (t as TextBox)?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : (t as TextBox)?.TextAlign == HorizontalAlignment.Center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left;
            var texto = t is TextBox c && (c.UseSystemPasswordChar || c.PasswordChar != '\0') ? new string('•', t.TextLength) : t.Text;
            TextRenderer.DrawText(g, texto, t.Font, area, Estilo.Apagado, lado | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | (t.Multiline ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine));
        }

        /// <summary>Punta de flecha de 8 x 4 en ese centro.</summary>
        internal static void Flecha(Graphics g, float x, float y, bool abajo, bool activa, int medio = 4)
        {
            float a = Estilo.Px(medio), b = a / 2 * (abajo ? 1 : -1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(activa ? Estilo.TextoSuave : Estilo.Borde, Math.Max(1.4f, Estilo.Px(100) / 70f))) g.DrawLines(p, new[] { new PointF(x - a, y - b), new PointF(x, y + b), new PointF(x + a, y - b) });
            g.SmoothingMode = SmoothingMode.Default;
        }

        /// <summary>Copia pasando el blanco al fondo de las casillas y el negro al color del texto.</summary>
        internal static void Invertir(Graphics destino, Bitmap b)
        {
            Color t = Estilo.Texto, f = Estilo.Campo;
            float R(int de, int a) => (a - de) / 255f;
            float dr = R(t.R, f.R), dg = R(t.G, f.G), db = R(t.B, f.B);
            const float r = 0.3f, v = 0.59f, a2 = 0.11f; // cuánto aporta cada color a la claridad
            var m = new ColorMatrix(new[]
            {
                new[] { r * dr, r * dg, r * db, 0, 0 }, new[] { v * dr, v * dg, v * db, 0, 0 }, new[] { a2 * dr, a2 * dg, a2 * db, 0, 0 },
                new float[] { 0, 0, 0, 0, 0 }, new[] { t.R / 255f, t.G / 255f, t.B / 255f, 1, 1 }
            });
            using (var atributos = new ImageAttributes())
            {
                atributos.SetColorMatrix(m);
                destino.DrawImage(b, new Rectangle(0, 0, b.Width, b.Height), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, atributos);
            }
        }

        /// <summary>Las flechas de subir y bajar de un número.</summary>
        public static void Flechas(object s, PaintEventArgs e)
        {
            var c = (Control)s;
            int medio = c.Height / 2;
            e.Graphics.Clear(c.Enabled ? Estilo.Campo : Estilo.Fondo);
            using (var p = new Pen(Estilo.Borde)) { e.Graphics.DrawLine(p, 0, 0, 0, c.Height); e.Graphics.DrawLine(p, 0, medio, c.Width, medio); }
            Flecha(e.Graphics, c.Width / 2f, medio / 2f, false, c.Enabled, 3);
            Flecha(e.Graphics, c.Width / 2f, medio + (c.Height - medio) / 2f, true, c.Enabled, 3);
        }

        /// <summary>Una opción apagada: Windows le pone un gris que en lo oscuro no se lee.</summary>
        public static void OpcionApagada(object s, PaintEventArgs e)
        {
            var c = (ButtonBase)s;
            if (c.Enabled) return;
            var g = e.Graphics;
            using (var b = new SolidBrush(c.BackColor)) g.FillRectangle(b, c.ClientRectangle);
            int lado = Estilo.Px(12), y = (c.Height - lado) / 2;
            bool marcada = c is CheckBox k ? k.Checked : ((RadioButton)c).Checked;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Estilo.Apagado, 1.4f))
            {
                if (c is RadioButton) g.DrawEllipse(p, 1, y, lado, lado); else g.DrawRectangle(p, 1, y, lado, lado);
                if (marcada && c is CheckBox) g.DrawLines(p, new[] { new PointF(1 + lado * 0.2f, y + lado * 0.5f), new PointF(1 + lado * 0.42f, y + lado * 0.75f), new PointF(1 + lado * 0.82f, y + lado * 0.25f) });
                else if (marcada) g.DrawEllipse(p, 1 + lado * 0.35f, y + lado * 0.35f, lado * 0.3f, lado * 0.3f);
            }
            TextRenderer.DrawText(g, c.Text, c.Font, new Rectangle(lado + Estilo.Px(4), 0, c.Width - lado - Estilo.Px(4), c.Height), Estilo.Apagado, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.WordBreak);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public int fErase, left, top, right, bottom, fRestore, fIncUpdate, r1, r2, r3, r4, r5, r6, r7, r8;
        }

        [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr h, out PAINTSTRUCT p);
        [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr h, ref PAINTSTRUCT p);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int atributo, ref int valor, int bytes);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr h, string tema, string partes);
    }
}
