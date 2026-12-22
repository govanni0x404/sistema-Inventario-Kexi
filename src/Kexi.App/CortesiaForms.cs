using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Regalar lo que está en la pantalla de venta: pide el motivo y, si hace falta, la autorización.</summary>
    internal class CortesiaForm : Ventana
    {
        public CortesiaForm(Cortesia c)
        {
            Ui.EstiloDialogo(this, "Regalar (cortesía)", 520, 300);
            var t = Ui.Tabla(120);
            Ui.Completo(t, new Label { Text = "Regalar " + Clp.Formatear(c.Lineas.Sum(l => l.ValorVenta)), Font = Estilo.Titulo, ForeColor = Estilo.Acento, AutoSize = true });
            Ui.Completo(t, new Label
            {
                Text = $"{c.Lineas.Select(l => l.ProductoId).Distinct().Count()} producto(s)" + (c.ClienteNombre == null ? "" : " para " + c.ClienteNombre) + ". No se cobra y no suma a las ventas.",
                ForeColor = Estilo.TextoSuave, AutoSize = true, UseMnemonic = false
            });
            var motivo = Ui.Campo(t, "Motivo:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            Ui.Intentar(this, () => { foreach (var m in CortesiaRepo.Motivos()) motivo.Items.Add(new Opcion(m.id, m.nombre)); });
            var nota = Ui.Campo(t, "Nota:", Ui.Texto(300));
            if (!Sesion.Usuario.Puede(Permisos.Cortesia)) Ui.Completo(t, new Label { Text = "Lo debe autorizar un administrador.", ForeColor = Estilo.TextoSuave, AutoSize = true });
            Ui.Completo(t, new Label { AutoSize = true });
            var btnOk = Ui.Boton("Regalar", 130);
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnOk, btnCancelar));
            btnOk.Aspecto = Aspecto.Principal;
            AcceptButton = btnOk;
            CancelButton = btnCancelar;
            Shown += (s, e) => motivo.Focus();
            btnOk.Click += (s, e) =>
            {
                if (!(motivo.SelectedItem is Opcion m)) { Ui.Aviso(this, "Elija el motivo."); motivo.Focus(); return; }
                c.MotivoId = m.Id.Value;
                c.Nota = nota.Text;
                c.AutorizaId = null;
                if (!Sesion.Usuario.Puede(Permisos.Cortesia))
                    using (var f = new AutorizarForm(Permisos.Cortesia, "Regalar productos lo debe autorizar un administrador."))
                    {
                        if (f.ShowDialog(this) != DialogResult.OK) return;
                        c.AutorizaId = f.Autoriza.Id;
                    }
                btnOk.Enabled = false; // evita guardar dos veces con doble Enter
                if (Ui.Intentar(this, () => CortesiaRepo.Registrar(c, Sesion.Usuario.Id))) DialogResult = DialogResult.OK;
                else btnOk.Enabled = true;
            };
        }
    }
}
