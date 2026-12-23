using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Kexi.App
{
    /// <summary>Esquinas redondeadas. Son trazos simples, sin sombras ni transparencias: rápidos también en equipos antiguos.</summary>
    internal static class Formas
    {
        public static GraphicsPath Redondo(RectangleF r, float radio)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radio * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <param name="borde">Color.Empty = sin borde.</param>
        public static void Llenar(Graphics g, Rectangle r, int radio, Color fondo, Color borde, float grueso = 1f)
        {
            if (r.Width < 2 || r.Height < 2) return;
            var antes = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Redondo(new RectangleF(r.X, r.Y, r.Width - 1, r.Height - 1), radio))
            {
                using (var b = new SolidBrush(fondo)) g.FillPath(b, p);
                using (var l = new Pen(borde.IsEmpty ? fondo : borde, grueso)) g.DrawPath(l, p);
            }
            g.SmoothingMode = antes;
        }

        /// <summary>Tapa las cuatro puntas de un rectángulo con el color de lo que hay detrás.</summary>
        public static void TaparPuntas(Graphics g, Rectangle r, int radio, Color detras)
        {
            var antes = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Redondo(new RectangleF(r.X, r.Y, r.Width - 1, r.Height - 1), radio))
            using (var b = new SolidBrush(detras))
            {
                p.AddRectangle(new Rectangle(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2)); // lo que queda entre los dos
                g.FillPath(b, p);
            }
            g.SmoothingMode = antes;
        }

        /// <summary>El color que hay detrás de un control.</summary>
        public static Color Detras(Control c) => c.Parent?.BackColor ?? Estilo.Fondo;
    }

    /// <summary>Panel de esquinas redondeadas. Su BackColor es el relleno.</summary>
    internal class Recuadro : Panel
    {
        private readonly Color _borde;
        private readonly Padding _fuera;

        /// <param name="fuera">Espacio libre alrededor del recuadro, por dentro del control (al 100 %).</param>
        /// <param name="dentro">Entre el borde y el contenido.</param>
        public Recuadro(Color relleno, Color borde, Padding fuera = default(Padding), int dentro = 6)
        {
            _borde = borde;
            _fuera = fuera;
            BackColor = relleno;
            Padding = new Padding(fuera.Left + dentro, fuera.Top + dentro, fuera.Right + dentro, fuera.Bottom + dentro);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Formas.Detras(this));
            Formas.Llenar(e.Graphics, new Rectangle(Estilo.Px(_fuera.Left), Estilo.Px(_fuera.Top), Width - Estilo.Px(_fuera.Horizontal), Height - Estilo.Px(_fuera.Vertical)), Estilo.Px(10), BackColor, _borde);
        }
    }

    /// <summary>Grupo de casillas con título y borde redondeado.</summary>
    internal static class Grupo
    {
        public static void Pintar(object s, PaintEventArgs e)
        {
            var c = (GroupBox)s;
            var g = e.Graphics;
            g.Clear(c.BackColor);
            int medio = c.Font.Height / 2, x = Estilo.Px(12);
            Formas.Llenar(g, new Rectangle(0, medio, c.Width, c.Height - medio), Estilo.Px(10), c.BackColor, Estilo.Borde);
            var letra = TextRenderer.MeasureText(g, c.Text, c.Font, Size.Empty, TextFormatFlags.NoPrefix);
            using (var b = new SolidBrush(c.BackColor)) g.FillRectangle(b, x, 0, letra.Width, letra.Height);
            TextRenderer.DrawText(g, c.Text, c.Font, new Point(x, 0), Estilo.Texto, TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>
    /// Borde redondeado para las casillas de Windows (texto, listas, números y fechas), que no lo ofrecen.
    /// Windows no llega a dibujar el suyo: si se pintaran los dos, la casilla parpadearía con cada cambio.
    /// </summary>
    internal class BordeSuave : NativeWindow
    {
        private const int WM_PAINT = 0x0F, WM_ERASEBKGND = 0x14, WM_NCPAINT = 0x85, WM_NCDESTROY = 0x82, EM_SETMARGINS = 0xD3;
        private static readonly bool EsWindows = Type.GetType("Mono.Runtime") == null;
        private readonly Control _c;

        private BordeSuave(Control c)
        {
            _c = c;
            c.HandleCreated += (s, e) => Tomar();
            c.Enter += (s, e) => Marcar(c, true);
            c.Leave += (s, e) => Marcar(c, false);
            c.EnabledChanged += (s, e) => Repintar();
            if (c.IsHandleCreated) Tomar();
        }

        public static void Poner(Control c)
        {
            if (!EsWindows) return;
            if (c is ComboBox) // su borde es parte del dibujo de PintorOscuro
            {
                c.Enter += (s, e) => c.Invalidate();
                c.Leave += (s, e) => c.Invalidate();
                return;
            }
            new BordeSuave(c);
            if (c is NumericUpDown n) AcomodarNumero(n);
        }

        private bool _adentro;
        private void Marcar(Control c, bool adentro) { _adentro = adentro; Repintar(); }

        /// <summary>Windows deja las flechas encima del borde derecho y el número pegado al izquierdo.</summary>
        private static void AcomodarNumero(NumericUpDown n)
        {
            void Acomodar()
            {
                foreach (Control parte in n.Controls)
                    if (parte is TextBoxBase) { if (parte.IsHandleCreated) Margenes(parte.Handle, 4); }
                    else parte.SetBounds(n.Width - 2 - parte.Width, 2, parte.Width, n.Height - 4);
            }
            n.Layout += (s, e) => Acomodar();
            foreach (Control parte in n.Controls) parte.HandleCreated += (s, e) => Acomodar();
            Acomodar();
        }

        private static void Margenes(IntPtr casilla, int medida) =>
            SendMessage(casilla, EM_SETMARGINS, (IntPtr)3, (IntPtr)(Estilo.Px(medida) << 16 | Estilo.Px(medida)));

        /// <summary>El borde va en la orilla que Windows reserva alrededor de la casilla. Los números no la tienen: ahí se dibuja por dentro.</summary>
        private bool ConOrilla => !(_c is NumericUpDown);
        private bool ConBarra => _c is ListBox || _c is TextBoxBase t && t.Multiline;

        private void Tomar()
        {
            AssignHandle(_c.Handle);
            if (!(_c is TextBox t) || t.Multiline) return;
            SetWindowTheme(Handle, "", ""); // sin la animación de Windows al pasar el mouse
            Margenes(Handle, 5); // que la letra no quede pegada al borde
        }

        private void Repintar()
        {
            if (!_c.IsHandleCreated) return;
            if (ConOrilla) Orilla(); else _c.Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCPAINT && ConOrilla)
            {
                if (ConBarra) base.WndProc(ref m); // la barra de desplazamiento también va en la orilla
                Orilla();
                m.Result = IntPtr.Zero;
                return;
            }
            if (!ConOrilla && m.Msg == WM_ERASEBKGND) { m.Result = (IntPtr)1; return; }
            if (!ConOrilla && m.Msg == WM_PAINT)
            {
                PintorOscuro.EnBufer(_c, g => { g.Clear(Relleno(_c)); Trazar(g, _c, _adentro); });
                return;
            }
            base.WndProc(ref m);
            if (m.Msg == WM_NCDESTROY) ReleaseHandle();
        }

        private void Orilla()
        {
            if (_c.Width < 8 || _c.Height < 8) return;
            var dc = GetWindowDC(Handle);
            if (dc == IntPtr.Zero) return;
            try
            {
                int x = (_c.Width - _c.ClientSize.Width) / 2, y = (_c.Height - _c.ClientSize.Height) / 2;
                if (ConBarra) x = y = 2;
                if (x == 0) return; // sin orilla (las fechas, según el Windows): el borde ya va en su dibujo
                ExcludeClipRect(dc, x, y, _c.Width - x, _c.Height - y); // lo de adentro lo pinta Windows
                using (var b = BufferedGraphicsManager.Current.Allocate(dc, new Rectangle(0, 0, _c.Width, _c.Height)))
                {
                    b.Graphics.Clear(Relleno(_c));
                    Trazar(b.Graphics, _c, _adentro);
                    b.Render();
                }
            }
            finally { ReleaseDC(Handle, dc); }
        }

        private static Color Relleno(Control c) =>
            c is DateTimePicker ? Estilo.Campo : c.Enabled ? c.BackColor : Estilo.Oscuro ? Estilo.Fondo : c is ComboBox ? Estilo.Fondo : SystemColors.Control;

        /// <summary>Las puntas y el borde, sobre una casilla ya rellena.</summary>
        internal static void Trazar(Graphics g, Control c, bool adentro)
        {
            int radio = Estilo.Px(5);
            Formas.TaparPuntas(g, new Rectangle(0, 0, c.Width, c.Height), radio, Formas.Detras(c));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var camino = Formas.Redondo(new RectangleF(0, 0, c.Width - 1, c.Height - 1), radio))
            using (var p = new Pen(adentro ? Estilo.Acento : c.Enabled ? Estilo.BordeCampo : Estilo.Borde)) g.DrawPath(p, camino);
            g.SmoothingMode = SmoothingMode.Default;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetWindowDC(IntPtr h);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern int ExcludeClipRect(IntPtr dc, int x1, int y1, int x2, int y2);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr h, string tema, string partes);
    }
}
