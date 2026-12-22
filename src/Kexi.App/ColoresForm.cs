using System.Drawing;
using System.Windows.Forms;
using Kexi.Core;

namespace Kexi.App
{
    /// <summary>Elige los colores de este equipo mirando una muestra de cada combinación.</summary>
    internal class ColoresForm : Ventana
    {
        private string _elegida = Estilo.Actual.Clave;

        public ColoresForm()
        {
            Ui.EstiloDialogo(this, "Colores de Kexi en este equipo", 600, 290);
            var fila = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = Estilo.Paletas.Length, RowCount = 2 };
            fila.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            fila.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            for (int i = 0; i < Estilo.Paletas.Length; i++)
            {
                var p = Estilo.Paletas[i];
                fila.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / Estilo.Paletas.Length));
                var opcion = new RadioButton { Text = p.Nombre, AutoSize = true, Checked = p == Estilo.Actual, Anchor = AnchorStyles.None };
                opcion.CheckedChanged += (s, e) => { if (opcion.Checked) _elegida = p.Clave; };
                var muestra = new PictureBox { Dock = DockStyle.Fill, Margin = new Padding(6), Cursor = Cursors.Hand };
                muestra.Paint += (s, e) => Pintar(e.Graphics, muestra.ClientRectangle, p);
                muestra.Click += (s, e) => opcion.Checked = true;
                fila.Controls.Add(muestra, i, 0);
                fila.Controls.Add(opcion, i, 1);
            }

            var btnOk = Ui.Boton("Aceptar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(fila);
            Controls.Add(Ui.BarraBotones(btnOk, btnCancelar));
            AcceptButton = btnOk;
            CancelButton = btnCancelar;
            btnOk.Click += (s, e) =>
            {
                if (_elegida == Estilo.Actual.Clave) { DialogResult = DialogResult.Cancel; return; }
                if (!Ui.Intentar(this, () => ConfigEquipo.Modificar(c => c.Colores = _elegida))) return;
                Estilo.Usar(_elegida);
                DialogResult = DialogResult.OK;
            };
        }

        /// <summary>Una ventana de Kexi en miniatura.</summary>
        private static void Pintar(Graphics g, Rectangle r, Paleta p)
        {
            void Caja(Color c, float x, float y, float w, float h)
            {
                using (var b = new SolidBrush(c)) g.FillRectangle(b, r.Width * x, r.Height * y, r.Width * w, r.Height * h);
            }
            Caja(Estilo.Fondo, 0, 0, 1, 1);
            Caja(p.Lateral, 0, 0, 0.3f, 1);
            Caja(p.LateralResalte, 0, 0.2f, 0.3f, 0.12f);
            for (int i = 0; i < 4; i++) Caja(i == 0 ? Color.White : p.LateralSuave, 0.05f, 0.24f + i * 0.13f, 0.18f, 0.03f);
            Caja(Color.White, 0.36f, 0.08f, 0.58f, 0.62f);
            Caja(p.Suave, 0.36f, 0.08f, 0.58f, 0.1f);
            for (int i = 0; i < 5; i++)
            {
                float alto = new[] { 0.16f, 0.26f, 0.2f, 0.32f, 0.4f }[i];
                Caja(i == 4 ? p.Primario : p.Medio, 0.4f + i * 0.105f, 0.66f - alto, 0.07f, alto);
            }
            Caja(p.Primario, 0.68f, 0.78f, 0.26f, 0.13f);
            using (var l = new Pen(Estilo.Borde)) g.DrawRectangle(l, 0, 0, r.Width - 1, r.Height - 1);
        }
    }
}
