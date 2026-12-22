using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Control de caja del administrador: todas las cajas, en qué equipo están, y si están abiertas.</summary>
    internal class CajasForm : ListaBaseForm<Caja>
    {
        public CajasForm() : base("Control de caja", Sesion.Usuario.EsAdmin)
        {
            Size = new Size(1080, 540);
            var abrir = Ui.Boton("Abrir o cerrar caja (F11)", 200);
            abrir.Click += (s, e) => AbrirCaja();
            AgregarBoton(abrir);
            KeyDown += (s, e) => { if (e.KeyCode == Keys.F11) { AbrirCaja(); e.Handled = true; } };
        }

        private void AbrirCaja()
        {
            if (Seleccionado == null) return;
            using (var f = new CajaForm(caja: Seleccionado)) f.ShowDialog(this);
            Recargar();
        }

        protected override IEnumerable<Columna<Caja>> Columnas() => new[]
        {
            new Columna<Caja>("Caja", c => c.Nombre, 130),
            new Columna<Caja>("Equipo", c => c.EquipoNombre, 110),
            new Columna<Caja>("Bodega", c => c.BodegaNombre ?? "La del equipo", 110),
            new Columna<Caja>("Lista de precios", c => c.ListaNombre ?? "Normal", 110),
            new Columna<Caja>("La usan", c => c.Usuarios ?? "Todos", 160),
            new Columna<Caja>("Estado", c => !c.Activo ? "Inactiva" : c.AbiertaPor == null ? "Cerrada" : "Abierta por " + c.AbiertaPor, 150)
        };

        protected override List<Caja> Cargar(string filtro, bool inactivos)
        {
            if (!ConfigEquipo.Actual.SoloPreventa) CajaRepo.Asegurar(ConfigEquipo.Actual.NombreEquipo);
            return CajaRepo.Listar(inactivos).FindAll(c => filtro.Length == 0 || (c.Nombre + " " + c.EquipoNombre).IndexOf(filtro, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        protected override bool Nuevo() => Editar(new Caja());
        protected override bool Editar(Caja c)
        {
            using (var f = new CajaEditForm(c)) return f.ShowDialog(this) == DialogResult.OK;
        }
        protected override bool EsActivo(Caja c) => c.Activo;
        protected override void CambiarActivo(Caja c, bool activo) => CajaRepo.CambiarActivo(c.Id, activo);
        protected override bool MismoItem(Caja a, Caja b) => a.Id == b.Id;
        protected override void FormatearCelda(Caja c, DataGridViewCellFormattingEventArgs e)
        {
            if (e.ColumnIndex == 5 && c.AbiertaPor != null) e.CellStyle.ForeColor = Estilo.Ok;
        }
    }

    internal class CajaEditForm : Ventana
    {
        public CajaEditForm(Caja c)
        {
            Ui.EstiloDialogo(this, c.Id == 0 ? "Nueva caja" : "Editar caja", 540, 510);
            var t = Ui.Tabla(150);
            var nombre = Ui.Campo(t, "Nombre:", Ui.Texto(60));
            nombre.Text = c.Nombre;
            var equipo = Ui.Campo(t, "Equipo donde está:", Lista());
            var bodega = Ui.Campo(t, "Vende de la bodega:", Lista());
            var lista = Ui.Campo(t, "Lista de precios:", Lista());
            Ui.Campo(t, "Folios de documentos:", new TextBox { Text = "Próximamente", Enabled = false });
            Ui.Completo(t, new Label
            {
                Text = "Quiénes la usan. Si no marca a nadie, la usa cualquiera que pueda vender. Si marca a alguien, en ese equipo se le abrirá esta caja.",
                ForeColor = Estilo.TextoSuave, AutoSize = true, Margin = new Padding(3, 8, 3, 3)
            });
            var quienes = Ui.Completo(t, new CheckedListBox { Height = 150, CheckOnClick = true, IntegralHeight = false });

            var usuarios = new List<Usuario>();
            Ui.Intentar(this, () =>
            {
                int este = CajaRepo.Asegurar(ConfigEquipo.Actual.NombreEquipo);
                Llenar(equipo, BodegaRepo.Equipos().Select(e => new Opcion(e.id, e.nombre)), c.Id == 0 ? este : c.EquipoId);
                Llenar(bodega, new[] { new Opcion(null, "La del equipo") }.Concat(BodegaRepo.Listar().Select(b => new Opcion(b.Id, b.Nombre))), c.BodegaId);
                Llenar(lista, new[] { new Opcion(null, "Normal") }.Concat(PrecioRepo.Listas().Select(l => new Opcion(l.Id, l.Nombre))), c.ListaId);
                var suyos = c.Id == 0 ? new List<int>() : CajaRepo.UsuariosDe(c.Id);
                usuarios = UsuarioRepo.Listar().FindAll(u => u.PuedeVender && u.Activo || suyos.Contains(u.Id));
                foreach (var u in usuarios) quienes.Items.Add(u.Nombre, suyos.Contains(u.Id));
            });

            var btnGuardar = Ui.Boton("Guardar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar));
            AcceptButton = btnGuardar;
            CancelButton = btnCancelar;
            btnGuardar.Click += (s, e) =>
            {
                var nueva = new Caja { Id = c.Id, Nombre = nombre.Text, EquipoId = Elegido(equipo) ?? 0, BodegaId = Elegido(bodega), ListaId = Elegido(lista) };
                var marcados = quienes.CheckedIndices.Cast<int>().Select(i => usuarios[i].Id).ToList();
                if (Ui.Intentar(this, () => CajaRepo.Guardar(nueva, marcados))) DialogResult = DialogResult.OK;
            };
        }

        private static ComboBox Lista() => new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private static int? Elegido(ComboBox c) => (c.SelectedItem as Opcion)?.Id;

        private static void Llenar(ComboBox c, IEnumerable<Opcion> opciones, int? elegida)
        {
            foreach (var o in opciones) { c.Items.Add(o); if (o.Id == elegida) c.SelectedItem = o; }
        }
    }

    // ======================= FORMAS DE PAGO =======================
    internal class FormasPagoForm : ListaBaseForm<MedioPago>
    {
        public FormasPagoForm() : base("Formas de pago", Sesion.Usuario.EsAdmin) { Size = new Size(780, 500); }

        protected override IEnumerable<Columna<MedioPago>> Columnas() => new[]
        {
            new Columna<MedioPago>("Nombre", m => m.Nombre, 220),
            new Columna<MedioPago>("Cómo funciona", m => m.Codigo == MediosPago.Efectivo ? "Da vuelto y se cuenta al cerrar la caja" : m.Codigo == MediosPago.ACredito ? "El cliente lo queda debiendo" : "Se anota el monto", 260),
            new Columna<MedioPago>("Estado", m => m.Activo ? "Activa" : "Inactiva", 70)
        };

        protected override List<MedioPago> Cargar(string filtro, bool inactivos) =>
            MedioPagoRepo.Listar(inactivos).FindAll(m => filtro.Length == 0 || m.Nombre.IndexOf(filtro, StringComparison.OrdinalIgnoreCase) >= 0);
        protected override bool Nuevo() => Editar(new MedioPago());
        protected override bool Editar(MedioPago m)
        {
            if (m.EsFijo) { Ui.Info(this, $"\"{m.Nombre}\" es de Kexi y su nombre no se cambia."); return false; }
            using (var f = new FormaPagoEditForm(m)) return f.ShowDialog(this) == DialogResult.OK;
        }
        protected override bool EsActivo(MedioPago m) => m.Activo;
        protected override void CambiarActivo(MedioPago m, bool activo) => MedioPagoRepo.CambiarActivo(m.Codigo, activo);
        protected override bool MismoItem(MedioPago a, MedioPago b) => a.Codigo == b.Codigo;
    }

    internal class FormaPagoEditForm : Ventana
    {
        public FormaPagoEditForm(MedioPago m)
        {
            Ui.EstiloDialogo(this, m.Codigo == null ? "Nueva forma de pago" : "Editar forma de pago", 460, 190);
            var t = Ui.Tabla(90);
            var nombre = Ui.Campo(t, "Nombre:", Ui.Texto(40));
            nombre.Text = m.Nombre;
            Ui.Completo(t, new Label { Text = "Ejemplos: Cheque, Vale de alimentación, Mercado Pago. Aparece al cobrar, al recibir abonos, al devolver y en el cierre de caja.", ForeColor = Estilo.TextoSuave, AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
            var btnGuardar = Ui.Boton("Guardar");
            var btnCancelar = Ui.Boton("Cancelar");
            btnCancelar.DialogResult = DialogResult.Cancel;
            Controls.Add(t);
            Controls.Add(Ui.BarraBotones(btnGuardar, btnCancelar));
            AcceptButton = btnGuardar;
            CancelButton = btnCancelar;
            btnGuardar.Click += (s, e) =>
            {
                if (Ui.Intentar(this, () => MedioPagoRepo.Guardar(new MedioPago { Codigo = m.Codigo, Nombre = nombre.Text }))) DialogResult = DialogResult.OK;
            };
        }
    }
}
