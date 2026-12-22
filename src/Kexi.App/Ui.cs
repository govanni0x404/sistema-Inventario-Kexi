using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Ayudas comunes para las ventanas: mensajes, campos y botones con el mismo estilo.</summary>
    internal static class Ui
    {
        public static void Aviso(IWin32Window w, string msg) =>
            MessageBox.Show(w, msg, "Kexi", MessageBoxButtons.OK, MessageBoxIcon.Warning);

        public static void Info(IWin32Window w, string msg) =>
            MessageBox.Show(w, msg, "Kexi", MessageBoxButtons.OK, MessageBoxIcon.Information);

        public static bool Confirmar(IWin32Window w, string msg) =>
            MessageBox.Show(w, msg, "Kexi", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        /// <summary>Ejecuta una acción: los errores de validación se muestran como aviso, el resto como error.</summary>
        public static bool Intentar(IWin32Window w, Action accion)
        {
            var cursor = Cursor.Current;
            try
            {
                Cursor.Current = Cursors.WaitCursor;
                accion();
                return true;
            }
            catch (ValidacionException ex)
            {
                Cursor.Current = cursor;
                Aviso(w, ex.Message);
            }
            catch (Exception ex) when (Db.EsRed(ex))
            {
                Cursor.Current = cursor;
                Db.OlvidarConexiones(); // al reintentar se conecta de nuevo
                MessageBox.Show(w, (ex is SinConexionException ? ex.Message : "No hay conexión con la Caja principal.") +
                    "\n\nRevise el cable o el wifi, y que la Caja esté encendida. Lo que tiene en pantalla no se pierde.",
                    "Kexi - Sin conexión", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                Cursor.Current = cursor;
                MessageBox.Show(w, "No se pudo completar la operación:\n\n" + ex.Message, "Kexi",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor.Current = cursor;
            }
            return false;
        }

        public static void EstiloDialogo(Form f, string titulo, int ancho, int alto)
        {
            f.Text = titulo;
            f.Font = Estilo.Normal;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MaximizeBox = f.MinimizeBox = false;
            f.ShowInTaskbar = false;
            f.StartPosition = FormStartPosition.CenterParent;
            f.ClientSize = new Size(ancho, alto);
            f.BackColor = Estilo.Fondo;
            f.KeyPreview = true;
        }

        public static TableLayoutPanel Tabla(int anchoEtiquetas = 150)
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 12, 16, 8), ColumnCount = 2, AutoScroll = true };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, anchoEtiquetas));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return t;
        }

        /// <summary>Agrega una fila "Etiqueta: [control]" al final de la tabla.</summary>
        public static T Campo<T>(TableLayoutPanel t, string etiqueta, T control) where T : Control
        {
            int fila = t.RowCount++;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.Controls.Add(new Label { Text = etiqueta, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) }, 0, fila);
            control.Dock = DockStyle.Fill;
            control.Margin = new Padding(3, 4, 3, 4);
            t.Controls.Add(control, 1, fila);
            return control;
        }

        /// <summary>Control que ocupa las dos columnas de la tabla.</summary>
        public static T Completo<T>(TableLayoutPanel t, T control) where T : Control
        {
            int fila = t.RowCount++;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            control.Dock = DockStyle.Fill;
            t.Controls.Add(control, 0, fila);
            t.SetColumnSpan(control, 2);
            return control;
        }

        public static NumericUpDown Pesos() => new NumericUpDown
        {
            Maximum = 999_999_999, Minimum = 0, DecimalPlaces = 0, ThousandsSeparator = true, TextAlign = HorizontalAlignment.Right
        };

        public static NumericUpDown Cantidad(int decimales = 3) => new NumericUpDown
        {
            Maximum = 9_999_999, Minimum = 0, DecimalPlaces = decimales, ThousandsSeparator = true, TextAlign = HorizontalAlignment.Right
        };

        /// <summary>Casilla para pesos: solo deja escribir números (y puntos de miles).</summary>
        public static TextBox TextoPesos()
        {
            var t = new TextBox { MaxLength = 11, TextAlign = HorizontalAlignment.Right };
            t.KeyPress += (s, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar) && e.KeyChar != '.') e.Handled = true; };
            return t;
        }

        public static TextBox Texto(int maximo) => new TextBox { MaxLength = maximo };

        /// <param name="ancho">Ancho mínimo: crece si el ícono y el texto no caben.</param>
        public static BotonKexi Boton(string texto, int ancho = 120)
        {
            var b = new BotonKexi(texto) { Height = 34, Margin = new Padding(6, 3, 0, 3), Font = Estilo.Normal };
            // El texto se mide en pixeles reales; el ancho va al 100 % porque la ventana lo agranda al abrirse
            int real = TextRenderer.MeasureText(texto, Estilo.Normal).Width + (b.Image?.Width ?? 0);
            b.Width = Math.Max(ancho, real * 100 / Estilo.Px(100) + 22);
            return b;
        }

        private static readonly string[] AccionesPrincipales =
        {
            "Guardar", "Aceptar", "Registrar", "Importar", "Elegir", "Autorizar", "Restaurar", "Continuar", "Confirmar", "Hacer", "Abrir caja",
            "Cerrar caja", "Nuev", "Respaldar", "Aplicar", "Poner en 0", "Copiar"
        };

        /// <summary>Barra inferior de botones alineados a la derecha.</summary>
        public static FlowLayoutPanel BarraBotones(params Button[] botones)
        {
            var p = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 52,
                Padding = new Padding(10, 5, 10, 5), BackColor = Estilo.Superficie
            };
            p.Paint += (s, e) => { using (var l = new Pen(Estilo.Borde)) e.Graphics.DrawLine(l, 0, 0, p.Width, 0); };
            p.Controls.AddRange(botones);
            // Uno solo va destacado: lo que normalmente se viene a hacer en la ventana
            var principal = botones.OfType<BotonKexi>().FirstOrDefault(b => AccionesPrincipales.Any(a => b.Text.StartsWith(a)));
            if (principal != null) principal.Aspecto = Aspecto.Principal;
            return p;
        }

        /// <summary>Etiqueta con la versión, para la esquina inferior derecha de una ventana.</summary>
        public static Label EtiquetaVersion() => new Label
        {
            Text = VersionApp.Texto, Dock = DockStyle.Bottom, Height = 26, ForeColor = Estilo.TextoSuave,
            TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(0, 0, 6, 0)
        };

        /// <summary>
        /// Da a las casillas de Windows el aspecto de Kexi: bordes redondeados y, en el tema oscuro, sus colores.
        /// Lo que se agregue después a la ventana también queda vestido.
        /// </summary>
        public static void Vestir(Control c)
        {
            if (Estilo.Oscuro) Oscurecer(c);
            else if (c is ComboBox l)
            {
                l.FlatStyle = FlatStyle.Flat;
                PintorOscuro.Pintar(l);
            }
            else if (c is NumericUpDown n)
                foreach (Control parte in n.Controls)
                    if (!(parte is TextBoxBase)) parte.Paint += PintorOscuro.Flechas;
            if (c is GroupBox) c.Paint += Grupo.Pintar;
            if (c is TextBoxBase || c is ComboBox || c is NumericUpDown || c is DateTimePicker || c is ListBox) BordeSuave.Poner(c);
            if (c is NumericUpDown || c is DateTimePicker || c is DataGridView) return; // por dentro tienen sus propias piezas
            foreach (Control hijo in c.Controls) Vestir(hijo);
            c.ControlAdded += (s, e) => Vestir(e.Control);
        }

        private static void Oscurecer(Control c)
        {
            switch (c)
            {
                case TextBoxBase t:
                    t.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case NumericUpDown n:
                    n.BorderStyle = BorderStyle.FixedSingle;
                    n.BackColor = Estilo.Campo;
                    n.ForeColor = Estilo.Texto;
                    foreach (Control parte in n.Controls)
                        if (parte is TextBoxBase) PintorOscuro.Pintar(parte); else parte.Paint += PintorOscuro.Flechas;
                    return; // por dentro tiene su propia casilla
                case ComboBox l:
                    l.FlatStyle = FlatStyle.Flat;
                    break;
                case ListBox lista:
                    lista.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case GroupBox g:
                    g.ForeColor = Estilo.Texto;
                    break;
                case CheckBox _:
                case RadioButton _:
                    c.Paint += PintorOscuro.OpcionApagada;
                    break;
                case DateTimePicker _:
                    PintorOscuro.Pintar(c);
                    return;
                case DataGridView _:
                    foreach (Control barra in c.Controls)
                        if (barra is ScrollBar) PintorOscuro.Desplazamiento(barra);
                    return;
            }
            if (c is TextBoxBase || c is ComboBox || c is ListBox) { c.BackColor = Estilo.Campo; c.ForeColor = Estilo.Texto; }
            if (c is TextBoxBase || c is ComboBox) PintorOscuro.Pintar(c);
            if (c is ListBox || c is ScrollableControl s0 && s0.AutoScroll) PintorOscuro.Desplazamiento(c);
        }

        /// <summary>Imagen guardada en la base de datos; null si no hay o no se puede leer.</summary>
        public static Image Imagen(byte[] datos)
        {
            if (datos == null) return null;
            try { return new Bitmap(new MemoryStream(datos)); }
            catch (ArgumentException) { return null; }
        }

        /// <summary>Evita el parpadeo de las grillas en equipos lentos.</summary>
        public static void DobleBuffer(Control c)
        {
            typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(c, true, null);
        }

        public static DataGridView Grilla()
        {
            var g = new DataGridView
            {
                Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
                RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Estilo.Superficie, BorderStyle = BorderStyle.None, StandardTab = true,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing, ColumnHeadersHeight = Estilo.Px(34),
                EnableHeadersVisualStyles = false, GridColor = Estilo.LineaTabla,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None
            };
            g.RowTemplate.Height = Estilo.Px(30);
            g.ColumnHeadersDefaultCellStyle.Font = Estilo.Negrita;
            g.ColumnHeadersDefaultCellStyle.BackColor = Estilo.Suave;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Estilo.Suave; // el título no se pinta al elegir una fila
            g.ColumnHeadersDefaultCellStyle.ForeColor = g.ColumnHeadersDefaultCellStyle.SelectionForeColor = Estilo.Texto;
            g.Font = g.DefaultCellStyle.Font = Estilo.Normal;
            g.DefaultCellStyle.BackColor = Estilo.Superficie;
            g.DefaultCellStyle.ForeColor = Estilo.Texto;
            g.DefaultCellStyle.SelectionForeColor = Color.White;
            g.DefaultCellStyle.SelectionBackColor = Estilo.Primario;
            g.AlternatingRowsDefaultCellStyle.BackColor = Estilo.FilaAlterna;
            g.DefaultCellStyle.Padding = g.ColumnHeadersDefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
            // El título de las columnas de números va a la derecha, sobre sus números
            g.ColumnAdded += (s, e) => e.Column.HeaderCell.Style.Alignment = e.Column.DefaultCellStyle.Alignment;
            DobleBuffer(g);
            // Las puntas de arriba siguen al recuadro que la rodea
            g.Paint += (s, e) =>
            {
                if (!g.ColumnHeadersVisible || !(g.Parent is Recuadro)) return;
                int barra = g.Controls.OfType<VScrollBar>().Any(b => b.Visible) ? SystemInformation.VerticalScrollBarWidth : 0;
                e.Graphics.SetClip(new Rectangle(0, 0, g.Width, g.ColumnHeadersHeight / 2));
                Formas.TaparPuntas(e.Graphics, new Rectangle(0, 0, g.Width - barra, g.Height), Estilo.Px(7), g.Parent.BackColor);
                e.Graphics.ResetClip();
            };
            return g;
        }

        /// <summary>Acepta "1.5" o "1,5" como 1,5 (sin separador de miles).</summary>
        public static bool LeerDecimal(string texto, out decimal valor) =>
            decimal.TryParse((texto ?? "").Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out valor);

        /// <summary>Lee pesos enteros: acepta "1500", "1.500" y "$1.500"; rechaza decimales y letras.</summary>
        public static bool LeerPesos(string texto, out long valor) =>
            long.TryParse((texto ?? "").Replace("$", "").Replace(".", "").Trim(), NumberStyles.None,
                CultureInfo.InvariantCulture, out valor);

        public static string FormatoCantidad(decimal valor, bool esPeso) =>
            esPeso ? valor.ToString("N3") + " kg" : valor.ToString(valor == Math.Floor(valor) ? "N0" : "N3");
    }
}
