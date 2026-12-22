using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;

namespace Kexi.App
{
    /// <summary>Colores, tema claro u oscuro y tamaño de letra de este equipo, con una muestra de cada combinación.</summary>
    internal class AparienciaForm : Ventana
    {
        private string _colores = Estilo.Actual.Clave;
        private bool _oscuro = Estilo.Oscuro;
        private int _letra = Estilo.Letra;

        public AparienciaForm()
        {
            Ui.EstiloDialogo(this, "Apariencia de Kexi en este equipo", 600, 400);
            var fila = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14, 14, 14, 4), ColumnCount = Estilo.Paletas.Length, RowCount = 2 };
            fila.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            fila.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var muestras = new List<PictureBox>();
            for (int i = 0; i < Estilo.Paletas.Length; i++)
            {
                var p = Estilo.Paletas[i];
                fila.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / Estilo.Paletas.Length));
                var opcion = new RadioButton { Text = p.Nombre, AutoSize = true, Checked = p == Estilo.Actual, Anchor = AnchorStyles.None };
                opcion.CheckedChanged += (s, e) => { if (opcion.Checked) _colores = p.Clave; };
                var muestra = new PictureBox { Dock = DockStyle.Fill, Margin = new Padding(6), Cursor = Cursors.Hand };
                muestra.Paint += (s, e) => Pintar(e.Graphics, muestra.ClientRectangle, p, _oscuro ? Estilo.Oscuros : Estilo.Claros);
                muestra.Click += (s, e) => opcion.Checked = true;
                muestras.Add(muestra);
                fila.Controls.Add(muestra, i, 0);
                fila.Controls.Add(opcion, i, 1);
            }

            var abajo = Ui.Tabla(130);
            abajo.Dock = DockStyle.Bottom;
            abajo.Height = 106;
            Ui.Campo(abajo, "Tema:", Opciones(new[] { ("Claro", !_oscuro), ("Oscuro", _oscuro) }, i =>
            {
                _oscuro = i == 1;
                foreach (var m in muestras) m.Invalidate();
            }));
            var tamanos = ConfigEquipo.TamanosLetra;
            Ui.Campo(abajo, "Tamaño de letra:", Opciones(tamanos.Select((t, i) => (new[] { "Normal", "Grande", "Muy grande" }[i], t == _letra)).ToArray(),
                i => _letra = tamanos[i]));

            var btnOk = Ui.Boton("Aceptar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(fila);
            Controls.Add(abajo);
            Controls.Add(Ui.BarraBotones(btnOk, btnCancelar));
            AcceptButton = btnOk;
            CancelButton = btnCancelar;
            btnOk.Click += (s, e) =>
            {
                if (_colores == Estilo.Actual.Clave && _oscuro == Estilo.Oscuro && _letra == Estilo.Letra) { DialogResult = DialogResult.Cancel; return; }
                if (!Ui.Intentar(this, () => ConfigEquipo.Modificar(c => { c.Colores = _colores; c.TemaOscuro = _oscuro; c.TamanoLetra = _letra; }))) return;
                Estilo.Usar(_colores, _oscuro, _letra);
                DialogResult = DialogResult.OK;
            };
        }

        private static FlowLayoutPanel Opciones((string texto, bool elegida)[] opciones, Action<int> alElegir)
        {
            var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            for (int i = 0; i < opciones.Length; i++)
            {
                int n = i;
                var r = new RadioButton { Text = opciones[i].texto, AutoSize = true, Checked = opciones[i].elegida, Margin = new Padding(3, 3, 16, 3) };
                r.CheckedChanged += (s, e) => { if (r.Checked) alElegir(n); };
                p.Controls.Add(r);
            }
            return p;
        }

        /// <summary>Una ventana de Kexi en miniatura.</summary>
        private static void Pintar(Graphics g, Rectangle r, Paleta p, Neutros n)
        {
            void Caja(Color c, float x, float y, float w, float h)
            {
                using (var b = new SolidBrush(c)) g.FillRectangle(b, r.Width * x, r.Height * y, r.Width * w, r.Height * h);
            }
            bool oscuro = n == Estilo.Oscuros;
            Caja(n.Fondo, 0, 0, 1, 1);
            Caja(p.Lateral, 0, 0, 0.3f, 1);
            Caja(p.LateralResalte, 0, 0.2f, 0.3f, 0.12f);
            for (int i = 0; i < 4; i++) Caja(i == 0 ? Color.White : p.LateralSuave, 0.05f, 0.24f + i * 0.13f, 0.18f, 0.03f);
            Caja(n.Superficie, 0.36f, 0.08f, 0.58f, 0.62f);
            Caja(oscuro ? p.SuaveOscuro : p.Suave, 0.36f, 0.08f, 0.58f, 0.1f);
            for (int i = 0; i < 5; i++)
            {
                float alto = new[] { 0.16f, 0.26f, 0.2f, 0.32f, 0.4f }[i];
                Caja(i == 4 ? (oscuro ? p.Acento : p.Primario) : oscuro ? p.Primario : p.Medio, 0.4f + i * 0.105f, 0.66f - alto, 0.07f, alto);
            }
            Caja(p.Primario, 0.68f, 0.78f, 0.26f, 0.13f);
            int radio = Estilo.Px(10);
            Formas.TaparPuntas(g, r, radio, Estilo.Superficie);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var camino = Formas.Redondo(new RectangleF(0, 0, r.Width - 1, r.Height - 1), radio))
            using (var l = new Pen(n.Borde)) g.DrawPath(l, camino);
        }
    }
}
