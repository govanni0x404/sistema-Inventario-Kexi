using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    /// <summary>Ventana principal: menú según el rol del usuario, resumen y barra de estado con la versión.</summary>
    internal class MainForm : Form
    {
        private readonly ConfigEquipo _cfg;
        private readonly ToolStripStatusLabel _lblConexion = new ToolStripStatusLabel();
        private readonly ToolStripStatusLabel _lblUsuario = new ToolStripStatusLabel();
        private readonly ToolStripStatusLabel _lblVersion = new ToolStripStatusLabel();
        private readonly ToolStripStatusLabel _lblRespaldo = new ToolStripStatusLabel { Margin = new Padding(20, 0, 0, 0) };
        private readonly Timer _timerRespaldo = new Timer { Interval = 3000 };
        private bool _respaldando, _probandoRed, _conRed = true;
        private readonly Timer _timerRed = new Timer { Interval = 15_000 };
        private readonly Label _lblNegocio = new Label();
        private readonly LinkLabel _lblStockBajo = new LinkLabel();

        /// <summary>true si el usuario eligió "Cerrar sesión" (volver al login en vez de salir).</summary>
        public bool CerrarSesionSolicitada { get; private set; }

        public MainForm(ConfigEquipo cfg)
        {
            _cfg = cfg;
            Text = "Kexi - Inventario y Ventas";
            Font = Estilo.Normal;
            WindowState = FormWindowState.Maximized;
            MinimumSize = new Size(800, 600);
            BackColor = Estilo.Fondo;
            KeyPreview = true;

            Controls.Add(CrearCentro());
            Controls.Add(CrearMenu());
            Controls.Add(CrearBarraEstado());

            Load += (s, e) => RefrescarDatos();
            Activated += (s, e) => RefrescarResumen();
            if (cfg.Modo == ModoEquipo.Caja)
            {
                // Poco después de abrir y luego cada 10 minutos: si Kexi queda abierto de noche, igual respalda al otro día
                _timerRespaldo.Tick += (s, e) => { _timerRespaldo.Interval = 600_000; RespaldoDiario(); };
                _timerRespaldo.Start();
            }
            _timerRed.Tick += (s, e) => ProbarRed();
            _timerRed.Start();
            FormClosed += (s, e) => { _timerRespaldo.Dispose(); _timerRed.Dispose(); };
        }

        private MenuStrip CrearMenu()
        {
            var u = Sesion.Usuario;
            var menu = new MenuStrip { Font = Estilo.Normal, Padding = new Padding(6, 4, 0, 4) };

            if (u.PuedeVender)
            {
                var ventas = new ToolStripMenuItem("Ventas");
                ventas.DropDownItems.Add(Item("Punto de venta", Keys.F2, AbrirVenta));
                ventas.DropDownItems.Add(Item("Ventas realizadas y devoluciones", Keys.F4, () => Abrir(new VentasForm())));
                ventas.DropDownItems.Add(new ToolStripSeparator());
                ventas.DropDownItems.Add(Item("Caja: abrir, ver y cerrar", Keys.F11, () => Abrir(new CajaForm())));
                menu.Items.Add(ventas);
                var clientes = new ToolStripMenuItem("Clientes");
                clientes.Click += (s, e) => Abrir(new ClientesForm());
                menu.Items.Add(clientes);
            }

            var productos = new ToolStripMenuItem("Productos");
            productos.DropDownItems.Add(Item("Productos", Keys.F3, () => Abrir(new ProductosForm())));
            productos.DropDownItems.Add(Item("Categorías", Keys.None, () => Abrir(new CategoriasForm())));
            productos.DropDownItems.Add(Item("Proveedores", Keys.None, () => Abrir(new ProveedoresForm())));
            if (u.PuedeEditarCatalogo)
            {
                productos.DropDownItems.Add(new ToolStripSeparator());
                productos.DropDownItems.Add(Item("Importar desde Excel...", Keys.None, () => Abrir(new ImportarForm(_cfg))));
                productos.DropDownItems.Add(Item("Exportar a Excel...", Keys.None, () => ImportarForm.Exportar(this)));
            }
            menu.Items.Add(productos);

            if (u.PuedeEditarCatalogo)
            {
                var inventario = new ToolStripMenuItem("Inventario");
                inventario.DropDownItems.Add(Item("Entrada de mercadería", Keys.F6, () => Abrir(new InventarioForm(ModoInventario.Entrada))));
                inventario.DropDownItems.Add(Item("Salida o merma", Keys.F8, () => Abrir(new InventarioForm(ModoInventario.Salida))));
                inventario.DropDownItems.Add(Item("Conteo y ajuste", Keys.F9, () => Abrir(new InventarioForm(ModoInventario.Conteo))));
                inventario.DropDownItems.Add(new ToolStripSeparator());
                inventario.DropDownItems.Add(Item("Historial de un producto", Keys.F7, () => Abrir(new KardexForm(null))));
                inventario.DropDownItems.Add(Item("Productos con stock bajo", Keys.None, () => Abrir(new ProductosForm(soloStockBajo: true))));
                menu.Items.Add(inventario);
            }

            if (u.EsAdmin) // muestran costos y ganancias
            {
                var reportes = new ToolStripMenuItem("Reportes");
                reportes.DropDownItems.Add(Item("Ventas por día", Keys.F5, () => Abrir(new ReportesForm(TipoReporte.VentasPorDia))));
                reportes.DropDownItems.Add(Item("Productos más vendidos", Keys.None, () => Abrir(new ReportesForm(TipoReporte.ProductosMasVendidos))));
                reportes.DropDownItems.Add(Item("Valor del inventario", Keys.None, () => Abrir(new ReportesForm(TipoReporte.ValorInventario))));
                menu.Items.Add(reportes);
            }

            var config = new ToolStripMenuItem("Configuración");
            if (u.EsAdmin)
            {
                config.DropDownItems.Add(Item("Datos del negocio...", Keys.None, () => Abrir(new NegocioForm(), refrescar: true)));
                config.DropDownItems.Add(Item("Usuarios...", Keys.None, () => Abrir(new UsuariosForm())));
                if (_cfg.Modo == ModoEquipo.Caja)
                {
                    config.DropDownItems.Add(Item("Respaldos...", Keys.None, AbrirRespaldos));
                    config.DropDownItems.Add(Item("Conectar otro equipo...", Keys.None, () => Abrir(new ConectarOtroForm(_cfg))));
                }
                config.DropDownItems.Add(Item("Conexión a la base de datos...", Keys.None, AbrirConfigConexion));
                config.DropDownItems.Add(new ToolStripSeparator());
            }
            config.DropDownItems.Add(Item("Cambiar mi clave...", Keys.None, () => Abrir(new CambiarClaveForm(u, forzado: false))));
            config.DropDownItems.Add(Item("Cerrar sesión", Keys.None, () => { CerrarSesionSolicitada = true; Close(); }));
            config.DropDownItems.Add(Item("Salir", Keys.None, Close));
            menu.Items.Add(config);

            MainMenuStrip = menu;
            return menu;
        }

        private static ToolStripMenuItem Item(string texto, Keys atajo, Action accion)
        {
            var i = new ToolStripMenuItem(texto) { ShortcutKeys = atajo };
            i.Click += (s, e) => accion();
            return i;
        }

        private void Abrir(Form f, bool refrescar = false)
        {
            using (f) f.ShowDialog(this);
            if (refrescar) RefrescarDatos();
            else RefrescarResumen();
        }

        private void AbrirVenta()
        {
            var sesion = CajaForm.ObtenerParaVender(this);
            if (sesion != null) Abrir(new VentaForm(sesion));
        }

        private Control CrearCentro()
        {
            var panel = new Panel { Dock = DockStyle.Fill };
            var titulo = new Label
            {
                Text = "Kexi", Font = Estilo.Titulo, ForeColor = Estilo.Primario,
                AutoSize = false, TextAlign = ContentAlignment.BottomCenter, Dock = DockStyle.Top, Height = 200
            };
            _lblNegocio.Font = Estilo.Subtitulo;
            _lblNegocio.ForeColor = Estilo.TextoSuave;
            _lblNegocio.AutoSize = false;
            _lblNegocio.TextAlign = ContentAlignment.TopCenter;
            _lblNegocio.Dock = DockStyle.Top;
            _lblNegocio.Height = 70;

            _lblStockBajo.Dock = DockStyle.Top;
            _lblStockBajo.Height = 40;
            _lblStockBajo.TextAlign = ContentAlignment.MiddleCenter;
            _lblStockBajo.Font = Estilo.Negrita;
            _lblStockBajo.LinkColor = Estilo.Error;
            _lblStockBajo.LinkClicked += (s, e) => Abrir(new ProductosForm(soloStockBajo: true));

            var atajos = new Label
            {
                Text = (Sesion.Usuario.PuedeVender ? "F2 = Vender   ·   F4 = Ventas y devoluciones   ·   F11 = Caja   ·   " : "") + (Sesion.Usuario.PuedeEditarCatalogo
                    ? "F3 = Productos   ·   F6 = Entrada   ·   F7 = Historial   ·   F8 = Salida   ·   F9 = Conteo"
                    : "F3 = Productos") + (Sesion.Usuario.EsAdmin ? "   ·   F5 = Reportes" : ""),
                ForeColor = Estilo.TextoSuave, Dock = DockStyle.Top, Height = 30,
                TextAlign = ContentAlignment.MiddleCenter
            };

            panel.Controls.Add(atajos);
            panel.Controls.Add(_lblStockBajo);
            panel.Controls.Add(_lblNegocio);
            panel.Controls.Add(titulo);
            return panel;
        }

        private StatusStrip CrearBarraEstado()
        {
            var barra = new StatusStrip { Font = Estilo.Normal, SizingGrip = false, ShowItemToolTips = true };
            var espacio = new ToolStripStatusLabel { Spring = true };
            _lblUsuario.Text = $"Usuario: {Sesion.Usuario.Nombre} ({Roles.Nombre(Sesion.Usuario.Rol)})";
            _lblUsuario.Margin = new Padding(20, 0, 0, 0);
            // Versión del sistema en la esquina inferior derecha
            _lblVersion.Text = VersionApp.Texto;
            _lblVersion.ForeColor = Estilo.TextoSuave;
            barra.Items.AddRange(new ToolStripItem[] { _lblConexion, _lblUsuario, _lblRespaldo, espacio, _lblVersion });
            return barra;
        }

        private void RefrescarDatos()
        {
            var modo = _cfg.Modo == ModoEquipo.Caja ? "Caja principal" : "Equipo secundario";
            try
            {
                var negocio = ConfigNegocio.Obtener("NEGOCIO_NOMBRE", "Mi Negocio");
                _lblNegocio.Text = negocio + "\nInventario y Ventas";
                _conRed = true;
                _lblConexion.ForeColor = Estilo.Ok;
                _lblConexion.Text = $"● {_cfg.NombreEquipo} · {modo} · BD en {_cfg.Servidor}";
            }
            catch (Exception ex)
            {
                _conRed = false;
                _lblConexion.ForeColor = Estilo.Error;
                _lblConexion.Text = $"● {_cfg.NombreEquipo} · {modo} · " + (Db.EsRed(ex) ? $"Sin conexión con {_cfg.Servidor}" : "Error: " + ex.Message);
            }
            RefrescarResumen();
        }

        private void RefrescarResumen()
        {
            try
            {
                int n = ProductoRepo.ContarStockBajo();
                _lblStockBajo.Text = n == 0 ? "" : $"Atención: {n} producto(s) con stock bajo (clic para ver)";
                _lblStockBajo.Visible = n > 0;
            }
            catch
            {
                _lblStockBajo.Visible = false; // sin conexión: lo indica la barra de estado
            }
        }

        /// <summary>Avisa en la barra de abajo si se pierde o vuelve la conexión, sin congelar la ventana.</summary>
        private async void ProbarRed()
        {
            if (_probandoRed || Db.Pausada) return;
            _probandoRed = true;
            bool ok = await Task.Run(() =>
            {
                try { using (Db.Abrir()) return true; }
                catch (Exception) { return false; }
            });
            _probandoRed = false;
            if (!IsDisposed && ok != _conRed) RefrescarDatos();
        }

        private void AbrirRespaldos()
        {
            bool restaurado;
            using (var f = new RespaldosForm())
            {
                f.ShowDialog(this);
                restaurado = f.Restaurado;
            }
            if (restaurado)
            {
                CerrarSesionSolicitada = true; // los usuarios pueden ser otros: se vuelve al login
                Close();
            }
            else RespaldoDiario();
        }

        /// <summary>Respaldo automático en segundo plano: se puede seguir vendiendo mientras tanto.</summary>
        private async void RespaldoDiario()
        {
            var cfg = ConfigEquipo.Actual;
            if (_respaldando) return;
            if (!cfg.RespaldoAutomatico) { MostrarRespaldo("Respaldo automático desactivado", true); return; }
            _respaldando = true;
            string texto;
            bool error = false;
            try
            {
                var r = await Task.Run(() => RespaldoRepo.Diario(cfg.CarpetaRespaldos, cfg.CarpetaCopia));
                texto = $"Respaldo de hoy: {r.Fecha:HH:mm}";
            }
            catch (ValidacionException ex) { texto = ex.Message; error = true; }
            catch (Exception ex) { texto = "No se pudo hacer el respaldo de hoy: " + ex.Message; error = true; }
            _respaldando = false;
            if (!IsDisposed) MostrarRespaldo(texto, error);
        }

        private void MostrarRespaldo(string texto, bool error)
        {
            texto = texto.Replace("\r", "").Replace("\n", " ");
            _lblRespaldo.ToolTipText = texto;
            _lblRespaldo.Text = texto.Length > 90 ? texto.Substring(0, 90) + "..." : texto;
            _lblRespaldo.ForeColor = error ? Estilo.Error : Estilo.TextoSuave;
        }

        private void AbrirConfigConexion()
        {
            using (var f = new ConfigForm(_cfg))
            {
                if (f.ShowDialog(this) == DialogResult.OK)
                    Ui.Info(this, "Configuración guardada. Reinicie Kexi para aplicar los cambios.");
            }
        }
    }
}
