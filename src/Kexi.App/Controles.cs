using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Kexi.App
{
    internal enum Aspecto { Normal, Principal, Cobrar }

    /// <summary>
    /// Base de todas las ventanas menos la principal. Sus medidas se escriben para una pantalla al 100 %;
    /// al abrirse, si Windows usa 125 % o 150 %, crece todo junto y los textos no se cortan.
    /// </summary>
    internal class Ventana : Form
    {
        public Ventana()
        {
            BackColor = Estilo.Fondo;
            ForeColor = Estilo.Texto;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (Estilo.Oscuro) PintorOscuro.Titulo(this);
        }

        private const int AnchoPagina = 860;
        private Size _pagina; // vacío = el contenido ocupa toda la ventana

        /// <summary>Ocupa toda la pantalla, como la caja. Se llama antes de mostrarla.
        /// Las listas se estiran; las de tamaño fijo quedan como una página centrada, con su título arriba.</summary>
        public Ventana PantallaCompleta()
        {
            if (Paginar())
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                MaximizeBox = true; // sin este botón, Windows taparía también la barra de tareas
            }
            WindowState = FormWindowState.Maximized;
            return this;
        }

        /// <summary>La muestra dentro de un panel de otra ventana, ocupándolo entero.</summary>
        public void Incrustar(Panel destino)
        {
            Paginar();
            TopLevel = false;
            FormBorderStyle = FormBorderStyle.None;
            MinimumSize = Size.Empty;
            Dock = DockStyle.Fill;
            destino.Controls.Add(this);
        }

        /// <summary>Las de tamaño fijo pasan a ser una página centrada con su título.</summary>
        private bool Paginar()
        {
            if (FormBorderStyle != FormBorderStyle.FixedDialog) return false;
            const int altoTitulo = 50;
            _pagina = new Size(Math.Max(AnchoPagina, ClientSize.Width), ClientSize.Height + altoTitulo);
            Controls.Add(new Label
            {
                Text = Text, Font = Estilo.Titulo, ForeColor = Estilo.Acento, UseMnemonic = false, AutoSize = false,
                Dock = DockStyle.Top, Height = altoTitulo, Padding = new Padding(14, 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft
            });
            foreach (Control c in Controls) c.BackColor = Estilo.Superficie; // la página es un recuadro sobre el fondo
            SetStyle(ControlStyles.ResizeRedraw, true);
            return true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int orilla = Math.Min(Estilo.Px(16), Math.Min(Padding.Left, Padding.Top) - 1);
            if (_pagina.IsEmpty || orilla < Estilo.Px(6)) return;
            var r = new Rectangle(Padding.Left, Padding.Top, ClientSize.Width - Padding.Horizontal, ClientSize.Height - Padding.Vertical);
            Formas.Llenar(e.Graphics, Rectangle.Inflate(r, orilla, orilla), Estilo.Px(14), Estilo.Superficie, Estilo.Borde);
        }

        protected override void OnResize(EventArgs e)
        {
            CentrarPagina();
            base.OnResize(e);
        }

        private void CentrarPagina()
        {
            if (_pagina.IsEmpty || WindowState == FormWindowState.Minimized) return;
            int lado = Math.Max(0, (ClientSize.Width - _pagina.Width) / 2), alto = Math.Max(0, ClientSize.Height - _pagina.Height);
            int arriba = Math.Min(alto / 2, Estilo.Px(44));
            Padding = new Padding(lado, arriba, lado, alto - arriba);
        }

        protected override void OnLoad(EventArgs e)
        {
            EnmarcarTablas(this);
            if (TopLevel) Ui.Vestir(this); // dentro de otra ventana, ya lo hizo ella
            float f = Estilo.Px(100) / 100f;
            if (f > 1) Escalar(f);
            base.OnLoad(e);
        }

        /// <summary>Cada tabla queda dentro de un recuadro redondeado, separada de los bordes.</summary>
        private static void EnmarcarTablas(Control c)
        {
            foreach (var hijo in c.Controls.Cast<Control>().ToList())
            {
                bool sirve = hijo is DataGridView g && g.Dock == DockStyle.Fill && g.ColumnHeadersVisible && (c is Form || c.GetType() == typeof(Panel));
                if (!sirve) { if (!(hijo is DataGridView) && !(hijo is Form)) EnmarcarTablas(hijo); continue; }
                int lugar = c.Controls.GetChildIndex(hijo);
                var marco = new Recuadro(Estilo.Superficie, Estilo.Borde, c is Form ? new Padding(12, 2, 12, 10) : Padding.Empty) { Dock = DockStyle.Fill, TabIndex = hijo.TabIndex };
                c.Controls.Add(marco);
                c.Controls.SetChildIndex(marco, lugar);
                marco.Controls.Add(hijo);
            }
        }

        private void Escalar(float f)
        {
            SuspendLayout();
            var pantalla = Screen.FromControl(this).WorkingArea;
            Size Crecer(Size s) => new Size(Math.Min((int)(s.Width * f), pantalla.Width), Math.Min((int)(s.Height * f), pantalla.Height));
            var antes = Bounds;
            var borde = Size - ClientSize;
            if (WindowState == FormWindowState.Normal)
            {
                var minimo = Crecer(MinimumSize);
                Size = Crecer(new Size((int)(ClientSize.Width + borde.Width / f), (int)(ClientSize.Height + borde.Height / f)));
                MinimumSize = minimo;
                // Sigue centrada donde estaba, sin salirse de la pantalla
                Location = new Point(
                    Math.Max(pantalla.Left, Math.Min(antes.Left - (Width - antes.Width) / 2, pantalla.Right - Width)),
                    Math.Max(pantalla.Top, Math.Min(antes.Top - (Height - antes.Height) / 2, pantalla.Bottom - Height)));
            }
            foreach (Control c in Controls) c.Scale(new SizeF(f, f));
            _pagina = new Size((int)(_pagina.Width * f), (int)(_pagina.Height * f));
            CentrarPagina();
            ResumeLayout(true);
        }
    }

    /// <summary>Botón plano con ícono. Normal = blanco con borde; Principal = color del tema; Cobrar = verde.</summary>
    internal class BotonKexi : Button
    {
        private Aspecto _aspecto;
        private readonly int _icono;
        private readonly Icono _fijo;
        private bool _encima;

        /// <param name="altoIcono">0 = sin ícono.</param>
        /// <param name="fijo">Ícono a usar; si no se indica, sale del texto.</param>
        public BotonKexi(string texto, int altoIcono = 16, Icono fijo = Icono.Ninguno)
        {
            _fijo = fijo;
            _icono = altoIcono == 0 ? 0 : Estilo.Px(altoIcono);
            Text = texto;
            FlatStyle = FlatStyle.Flat;
            SetStyle(ControlStyles.ResizeRedraw, true);
            UseVisualStyleBackColor = false;
            TextImageRelation = TextImageRelation.ImageBeforeText;
            UseMnemonic = false; // un "&" en el nombre se ve tal cual
            Aplicar();
        }

        public Aspecto Aspecto
        {
            get => _aspecto;
            set { _aspecto = value; Aplicar(); }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Aplicar();
            base.OnEnabledChanged(e);
        }

        protected override void OnMouseEnter(EventArgs e) { _encima = true; base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _encima = false; base.OnMouseLeave(e); }

        /// <summary>
        /// Con ícono se dibuja aquí: Windows deja el ícono y el texto corridos a la izquierda si el botón es ancho.
        /// Apagado también: Windows le pone un gris que en el tema oscuro no se lee.
        /// </summary>
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int radio = Estilo.Px(7);
            g.Clear(Formas.Detras(this));
            var fondo = Enabled && _encima ? FlatAppearance.MouseOverBackColor : BackColor;
            bool normal = !Enabled || FlatAppearance.BorderSize > 0;
            Formas.Llenar(g, ClientRectangle, radio, fondo, !normal ? Color.Empty : Enabled && _encima ? Estilo.Acento : Enabled ? Estilo.BordeCampo : Estilo.Borde);
            if (Enabled && Focused && ShowFocusCues)
                Formas.Llenar(g, Rectangle.Inflate(ClientRectangle, -3, -3), radio - 2, fondo, _aspecto == Aspecto.Normal ? Estilo.Acento : Color.White);
            const TextFormatFlags f = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            if (Image == null && (Text.Contains("\n") || TextRenderer.MeasureText(g, Text, Font).Width > Width - 6)) { VariasLineas(g); return; }
            int icono = Image == null ? 0 : Image.Width + Estilo.Px(4), texto = Math.Min(TextRenderer.MeasureText(g, Text, Font).Width, Width - icono), x = (Width - icono - texto) / 2;
            if (Image != null) g.DrawImage(Image, x, (Height - Image.Height) / 2, Image.Width, Image.Height);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x + icono, 0, texto, Height), ForeColor, f);
        }

        /// <summary>Texto con saltos de línea: cada una se corta con "...". Uno largo sin saltos pasa solo a la línea siguiente.</summary>
        private void VariasLineas(Graphics g)
        {
            const TextFormatFlags f = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            int ancho = Width - 8;
            if (!Text.Contains("\n"))
            {
                int alto = Math.Min(Height - 4, TextRenderer.MeasureText(g, Text, Font, new Size(ancho, 1000), f | TextFormatFlags.WordBreak).Height);
                TextRenderer.DrawText(g, Text, Font, new Rectangle(4, (Height - alto) / 2, ancho, alto), ForeColor, f | TextFormatFlags.WordBreak);
                return;
            }
            var lineas = Text.Split('\n');
            int y = (Height - lineas.Length * Font.Height) / 2;
            foreach (var l in lineas)
            {
                TextRenderer.DrawText(g, l, Font, new Rectangle(4, y, ancho, Font.Height), ForeColor, f | TextFormatFlags.SingleLine);
                y += Font.Height;
            }
        }

        // Un mismo botón puede cambiar de texto (Activar / Desactivar)
        protected override void OnTextChanged(EventArgs e)
        {
            Aplicar();
            base.OnTextChanged(e);
        }

        private void Aplicar()
        {
            bool normal = _aspecto == Aspecto.Normal || !Enabled;
            BackColor = !Enabled ? Estilo.Fondo : _aspecto == Aspecto.Cobrar ? Estilo.OkFondo : normal ? Estilo.Superficie : Estilo.Primario;
            ForeColor = !Enabled ? Estilo.Apagado : normal ? Estilo.Texto : Color.White;
            FlatAppearance.BorderSize = normal ? 1 : 0;
            FlatAppearance.BorderColor = Estilo.Borde;
            FlatAppearance.MouseOverBackColor = _aspecto == Aspecto.Cobrar ? Estilo.OkResalte : normal ? Estilo.Suave : Estilo.Actual.PrimarioResalte;
            FlatAppearance.MouseDownBackColor = FlatAppearance.MouseOverBackColor;
            var icono = _icono == 0 ? Icono.Ninguno : _fijo != Icono.Ninguno ? _fijo : Iconos.Para(Text);
            Image = icono == Icono.Ninguno ? null
                : Iconos.Obtener(icono, !Enabled ? Estilo.Apagado : normal ? Estilo.Acento : Color.White, _icono);
        }
    }

    /// <summary>Opción del menú lateral: ícono, texto y, a la derecha, la tecla o la flecha de "hay más".</summary>
    internal class BotonMenu : Control
    {
        private readonly Icono _icono;
        private readonly string _derecha;
        private bool _encima;
        /// <summary>Lo principal: lleva el color del tema.</summary>
        public bool Destacado { get; set; }

        public BotonMenu(string texto, Icono icono, string derecha, Action accion)
        {
            Text = texto;
            _icono = icono;
            _derecha = derecha;
            Height = Estilo.Px(42);
            Dock = DockStyle.Top;
            Font = Estilo.Normal;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.MenuItem;
            AccessibleName = texto;
            SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Click += (s, e) => accion();
        }

        protected override void OnMouseEnter(EventArgs e) { _encima = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _encima = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { e.Handled = e.SuppressKeyPress = true; OnClick(EventArgs.Empty); }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = Estilo.Actual;
            bool resaltado = _encima || Focused;
            e.Graphics.Clear(p.Lateral);
            if (Destacado || resaltado)
                Formas.Llenar(e.Graphics, new Rectangle(Estilo.Px(8), Estilo.Px(1), Width - Estilo.Px(16), Height - Estilo.Px(2)), Estilo.Px(8),
                    Destacado ? resaltado ? p.PrimarioResalte : p.Primario : p.LateralResalte, Focused ? p.LateralSuave : Color.Empty);
            int lado = Estilo.Px(20), x = Estilo.Px(18);
            e.Graphics.DrawImage(Iconos.Obtener(_icono, Color.White, lado), x, (Height - lado) / 2, lado, lado);
            var resto = new Rectangle(x + lado + Estilo.Px(12), 0, Width - x - lado - Estilo.Px(28), Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, resto, Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(e.Graphics, _derecha, Estilo.Chica, resto, Destacado ? Color.White : p.LateralSuave, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }
    }

    /// <summary>Recuadro del inicio con un dato grande. Si tiene acción, se puede hacer clic.</summary>
    internal class Tarjeta : Control
    {
        private readonly Font _fuenteValor = Estilo.Fuente(18f, FontStyle.Bold);
        private readonly Icono _icono;
        private string _valor = "...", _detalle = "";
        private Color _color = Estilo.Texto;
        private bool _encima;

        public Tarjeta(string titulo, Icono icono, Action accion)
        {
            Text = titulo;
            _icono = icono;
            Dock = DockStyle.Fill;
            Margin = new Padding(0, 0, Estilo.Px(14), 0);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            if (accion == null) return;
            Cursor = Cursors.Hand;
            Click += (s, e) => accion();
            MouseEnter += (s, e) => { _encima = true; Invalidate(); };
            MouseLeave += (s, e) => { _encima = false; Invalidate(); };
        }

        public void Mostrar(string valor, string detalle, Color? color = null)
        {
            _valor = valor;
            _detalle = detalle;
            _color = color ?? Estilo.Texto;
            AccessibleName = $"{Text}: {valor}. {detalle}";
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Formas.Detras(this));
            Formas.Llenar(g, ClientRectangle, Estilo.Px(12), Estilo.Superficie, _encima ? Estilo.Acento : Estilo.Borde);
            int m = Estilo.Px(16), lado = Estilo.Px(20), ancho = Width - m * 2, placa = Width < Estilo.Px(190) ? 0 : Estilo.Px(32), px = Width - Estilo.Px(12) - placa, py = Estilo.Px(12);
            Formas.Llenar(g, new Rectangle(px, py, placa, placa), Estilo.Px(9), Estilo.Suave, Color.Empty); // el ícono, sobre una placa de color
            if (placa > 0) g.DrawImage(Iconos.Obtener(_icono, Estilo.Acento, lado), px + (placa - lado) / 2, py + (placa - lado) / 2, lado, lado);
            const TextFormatFlags f = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, Text, Estilo.Normal, new Rectangle(m, m, ancho - placa, Estilo.Px(22)), Estilo.TextoSuave, f);
            bool cabe = TextRenderer.MeasureText(g, _valor, _fuenteValor).Width <= ancho + 4; // un monto nunca se corta: antes se achica
            TextRenderer.DrawText(g, _valor, cabe ? _fuenteValor : Estilo.Seccion, new Rectangle(m - 2, Estilo.Px(44), ancho + 4, Estilo.Px(38)), _color, f);
            TextRenderer.DrawText(g, _detalle, Estilo.Chica, new Rectangle(m, Estilo.Px(82), ancho, Height - Estilo.Px(86)), Estilo.TextoSuave, f | TextFormatFlags.WordBreak);
        }
    }

    /// <summary>Barras de los últimos días. El monto va sobre cada barra; al pasar el mouse se ve cuántas ventas fueron.</summary>
    internal class GraficoDias : Control
    {
        public class Dia
        {
            public string Nombre, Monto, Detalle;
            public long Valor;
            public bool Hoy;
        }

        private readonly ToolTip _ayuda = new ToolTip();
        private List<Dia> _dias = new List<Dia>();
        private string _aviso = "Cargando...";
        private int _encima = -1;

        public GraficoDias(string titulo)
        {
            Text = titulo;
            Dock = DockStyle.Fill;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        /// <param name="aviso">Texto en vez del gráfico (sin conexión, sin ventas).</param>
        public void Mostrar(List<Dia> dias, string aviso)
        {
            _dias = dias;
            _aviso = aviso;
            _encima = -1;
            AccessibleName = Text + ". " + (aviso ?? string.Join("; ", dias.Select(d => $"{d.Nombre}: {d.Monto}")));
            Invalidate();
        }

        private Rectangle Area => new Rectangle(Estilo.Px(16), Estilo.Px(78), Width - Estilo.Px(32), Height - Estilo.Px(78 + 36));

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = _aviso != null || _dias.Count == 0 || e.X < Area.Left || e.X >= Area.Right ? -1 : (e.X - Area.Left) * _dias.Count / Area.Width;
            if (i == _encima) return;
            _encima = i;
            _ayuda.SetToolTip(this, i < 0 ? "" : $"{_dias[i].Nombre}: {_dias[i].Monto}\n{_dias[i].Detalle}");
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_encima >= 0) { _encima = -1; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Formas.Detras(this));
            Formas.Llenar(g, ClientRectangle, Estilo.Px(12), Estilo.Superficie, Estilo.Borde);
            TextRenderer.DrawText(g, Text, Estilo.Seccion, new Point(Estilo.Px(16), Estilo.Px(16)), Estilo.Texto, TextFormatFlags.NoPrefix);
            const TextFormatFlags centro = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            if (_aviso != null || Area.Height < Estilo.Px(20))
            {
                if (_aviso != null) TextRenderer.DrawText(g, _aviso, Estilo.Normal, ClientRectangle, Estilo.TextoSuave, centro);
                return;
            }

            var a = Area;
            long max = Math.Max(1, _dias.Max(d => d.Valor));
            float paso = a.Width / (float)_dias.Count;
            int barra = (int)Math.Min(paso * 0.6f, Estilo.Px(64));
            for (int i = 0; i < _dias.Count; i++)
            {
                var d = _dias[i];
                int centroX = (int)(a.Left + paso * (i + 0.5f));
                // Un día con más devoluciones que ventas queda sin barra; su monto se ve igual, en negativo
                int alto = d.Valor <= 0 ? 0 : Math.Max(2, (int)(a.Height * (d.Valor / (double)max)));
                if (alto > 0)
                {
                    int punta = Math.Min(Estilo.Px(6), alto);
                    g.SetClip(new Rectangle(centroX - barra / 2, a.Bottom - alto, barra, alto)); // redonda solo arriba
                    Formas.Llenar(g, new Rectangle(centroX - barra / 2, a.Bottom - alto, barra, alto + punta + 1), punta, d.Hoy || i == _encima ? Estilo.Acento : Estilo.Barra, Color.Empty);
                    g.ResetClip();
                }
                var celda = new Rectangle((int)(centroX - paso / 2), a.Bottom - alto - Estilo.Px(24), (int)paso, Estilo.Px(22));
                TextRenderer.DrawText(g, d.Monto, d.Hoy ? Estilo.Negrita : Estilo.Normal, celda, Estilo.Texto, centro);
                celda.Y = a.Bottom + Estilo.Px(6);
                TextRenderer.DrawText(g, d.Nombre, d.Hoy ? Estilo.Negrita : Estilo.Normal, celda, Estilo.TextoSuave, centro);
            }
            using (var p = new Pen(Estilo.Borde)) g.DrawLine(p, a.Left, a.Bottom, a.Right, a.Bottom);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _ayuda.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Listas del menú y barra de abajo, con los colores de Kexi.</summary>
    internal class MenuKexi : ToolStripRenderer
    {
        private static void Llenar(Graphics g, Color c, Rectangle r)
        {
            using (var b = new SolidBrush(c)) g.FillRectangle(b, r);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => Llenar(e.Graphics, e.ToolStrip is StatusStrip ? Estilo.Fondo : Estilo.Superficie, e.AffectedBounds);

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var p = new Pen(Estilo.Borde))
                if (e.ToolStrip is StatusStrip) e.Graphics.DrawLine(p, 0, 0, e.ToolStrip.Width, 0);
                else e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item.Selected) Formas.Llenar(e.Graphics, new Rectangle(4, 0, e.Item.Width - 8, e.Item.Height), Estilo.Px(6), Estilo.Primario, Color.Empty);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (e.Item is ToolStripMenuItem) e.TextColor = e.Item.Selected ? Color.White : Estilo.Texto;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var p = new Pen(Estilo.Borde)) e.Graphics.DrawLine(p, 4, e.Item.Height / 2, e.Item.Width - 4, e.Item.Height / 2);
        }
    }
}
