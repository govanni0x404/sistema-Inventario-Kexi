using System;
using System.Collections.Generic;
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
        private readonly InicioPanel _inicio;
        private readonly Dictionary<Keys, Action> _atajos = new Dictionary<Keys, Action>();
        private readonly Timer _timerInicio = new Timer { Interval = 60_000 }; // ventas de otros equipos

        /// <summary>true si el usuario eligió "Cerrar sesión" (volver al login en vez de salir).</summary>
        public bool CerrarSesionSolicitada { get; private set; }

        /// <summary>true si hay que abrir de nuevo esta ventana sin pedir la clave (cambió la apariencia).</summary>
        public bool ReabrirSolicitado { get; private set; }

        public MainForm(ConfigEquipo cfg)
        {
            _cfg = cfg;
            Text = "Kexi - Inventario y Ventas";
            Font = Estilo.Normal;
            WindowState = FormWindowState.Maximized;
            MinimumSize = new Size(800, 600);
            BackColor = Estilo.Fondo;
            ForeColor = Estilo.Texto;
            KeyPreview = true;

            _inicio = new InicioPanel(_cfg.NombreEquipo, () => Abrir(new CajaForm()), () => Abrir(new ProductosForm(soloStockBajo: true)),
                () => Abrir(new ReportesForm(TipoReporte.VentasPorDia)), Accesos());
            Controls.Add(_inicio);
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
            _timerInicio.Tick += (s, e) => { if (ActiveForm == this) RefrescarResumen(); };
            _timerInicio.Start();
            FormClosed += (s, e) => { _timerRespaldo.Dispose(); _timerRed.Dispose(); _timerInicio.Dispose(); };
        }

        private Control CrearMenu()
        {
            var u = Sesion.Usuario;
            var menu = new Panel { Dock = DockStyle.Left, Width = Estilo.Px(232), BackColor = Estilo.Actual.Lateral };
            var opciones = new List<Control>();

            _lblNegocio.Font = Estilo.Chica;
            _lblNegocio.ForeColor = Estilo.Actual.LateralSuave;
            _lblNegocio.Dock = DockStyle.Fill;
            _lblNegocio.AutoEllipsis = true;
            _lblNegocio.UseMnemonic = false;
            _lblNegocio.Padding = new Padding(Estilo.Px(18), 0, Estilo.Px(8), 0);
            var cabecera = new Panel { Dock = DockStyle.Top, Height = Estilo.Px(86) };
            cabecera.Controls.Add(_lblNegocio);
            cabecera.Controls.Add(new Label
            {
                Text = "Kexi", Font = Estilo.Titulo, ForeColor = Color.White, Dock = DockStyle.Top, Height = Estilo.Px(52),
                TextAlign = ContentAlignment.BottomLeft, Padding = new Padding(Estilo.Px(14), 0, 0, 0)
            });

            if (u.PuedeVender)
            {
                opciones.Add(Opcion(_cfg.SoloPreventa ? "Hacer preventa" : "Vender", Icono.Carrito, Keys.F2, AbrirVenta));
                if (!_cfg.SoloPreventa)
                {
                    opciones.Add(Opcion("Ventas y devoluciones", Icono.Lista, Keys.F4, () => Abrir(new VentasForm())));
                    opciones.Add(Opcion("Caja", Icono.Caja, Keys.F11, () => Abrir(new CajaForm())));
                }
                opciones.Add(Grupo("Clientes", Icono.Persona, new List<ToolStripItem>
                {
                    Item("Clientes", Keys.None, () => Abrir(new ClientesForm())),
                    Item("Cuentas por cobrar (ventas a crédito)", Keys.None, () => Abrir(new CuentasForm()))
                }));
            }

            var productos = new List<ToolStripItem>
            {
                Item("Productos", Keys.F3, () => Abrir(new ProductosForm())),
                Item("Categorías", Keys.None, () => Abrir(new CategoriasForm())),
                Item("Proveedores", Keys.None, () => Abrir(new ProveedoresForm()))
            };
            if (u.PuedeEditarCatalogo)
            {
                productos.Add(new ToolStripSeparator());
                if (u.Puede(Permisos.Precio))
                {
                    productos.Add(Item("Listas de precios", Keys.None, () => Abrir(new ListasPreciosForm())));
                    productos.Add(Item("Ofertas", Keys.None, () => Abrir(new OfertasForm())));
                    productos.Add(Item("Cambiar precios por categoría...", Keys.None, () => Abrir(new CambioPreciosForm())));
                    productos.Add(new ToolStripSeparator());
                }
                if (u.Puede(Permisos.Precio)) productos.Add(Item("Importar desde Excel...", Keys.None, () => Abrir(new ImportarForm(_cfg))));
                productos.Add(Item("Etiquetas de precio", Keys.None, () => Abrir(new EtiquetasForm())));
                productos.Add(Item("Exportar a Excel...", Keys.None, () => ImportarForm.Exportar(this)));
            }
            opciones.Add(Grupo("Productos", Icono.Producto, productos));

            var inventario = new List<ToolStripItem>();
            if (u.PuedeEditarCatalogo)
            {
                inventario.Add(Item("Entrada de mercadería", Keys.F6, () => Abrir(new InventarioForm(ModoInventario.Entrada))));
                inventario.Add(Item("Lo que falta comprar", Keys.None, () => Abrir(new FaltantesForm())));
                inventario.Add(Item("Pedidos a proveedores", Keys.None, () => Abrir(new PedidosForm())));
                inventario.Add(Item("Salida o merma", Keys.F8, () => Abrir(new InventarioForm(ModoInventario.Salida))));
            }
            if (u.Puede(Permisos.Ajuste)) inventario.Add(Item("Conteo y ajuste", Keys.F9, () => Abrir(new InventarioForm(ModoInventario.Conteo))));
            if (u.PuedeEditarCatalogo)
            {
                inventario.Add(Item("Toma de inventario", Keys.None, () => Abrir(new TomasForm())));
                inventario.Add(Item("Traslado entre bodegas", Keys.None, AbrirTraslado));
                inventario.Add(new ToolStripSeparator());
                inventario.Add(Item("Historial de un producto", Keys.F7, () => Abrir(new KardexForm(null))));
                inventario.Add(Item("Productos con stock bajo", Keys.None, () => Abrir(new ProductosForm(soloStockBajo: true))));
                inventario.Add(Item("Productos por vencer", Keys.None, () => Abrir(new VencimientosForm())));
            }
            if (u.EsAdmin && _cfg.Modo == ModoEquipo.Caja) inventario.Add(Item("Poner inventario en 0...", Keys.None, () => Abrir(new InventarioCeroForm(_cfg.CarpetaRespaldos)))); // solo ahí se guarda el respaldo
            if (u.EsAdmin) inventario.Add(Item("Bodegas...", Keys.None, () => Abrir(new BodegasForm(), refrescar: true)));
            if (inventario.Count > 0) opciones.Add(Grupo("Inventario", Icono.Bodega, inventario));

            if (u.Puede(Permisos.Reportes)) // muestran costos y ganancias
            {
                var reportes = new List<ToolStripItem>
                {
                    Item("Ventas por día", Keys.F5, () => Abrir(new ReportesForm(TipoReporte.VentasPorDia))),
                    Item("Ventas por cajero, vendedor, hora...", Keys.None, () => Abrir(new ReportesForm(TipoReporte.VentasPor))),
                    Item("Medios de pago", Keys.None, () => Abrir(new ReportesForm(TipoReporte.MediosDePago))),
                    Item("Productos más vendidos", Keys.None, () => Abrir(new ReportesForm(TipoReporte.ProductosMasVendidos))),
                    Item("Valor del inventario", Keys.None, () => Abrir(new ReportesForm(TipoReporte.ValorInventario))),
                    Item("Crédito de clientes", Keys.None, () => Abrir(new ReportesForm(TipoReporte.Creditos))),
                    Item("Mermas y pérdidas", Keys.None, () => Abrir(new ReportesForm(TipoReporte.Mermas))),
                    Item("Cortesías (regalos)", Keys.None, () => Abrir(new ReportesForm(TipoReporte.Cortesias)))
                };
                if (u.EsAdmin)
                {
                    reportes.Add(new ToolStripSeparator());
                    reportes.Add(Item("Auditoría: quién hizo qué", Keys.None, () => Abrir(new ReportesForm(TipoReporte.Auditoria))));
                }
                opciones.Add(Grupo("Reportes", Icono.Grafico, reportes));
            }

            var config = new List<ToolStripItem>();
            if (u.EsAdmin)
            {
                config.Add(Item("Datos del negocio...", Keys.None, () => Abrir(new NegocioForm(), refrescar: true)));
                config.Add(Item("Usuarios...", Keys.None, () => Abrir(new UsuariosForm())));
                if (_cfg.Modo == ModoEquipo.Caja)
                {
                    config.Add(Item("Respaldos...", Keys.None, AbrirRespaldos));
                    config.Add(Item("Conectar otro equipo...", Keys.None, () => Abrir(new ConectarOtroForm(_cfg))));
                }
                config.Add(Item("Conexión a la base de datos...", Keys.None, AbrirConfigConexion));
                config.Add(new ToolStripSeparator());
            }
            config.Add(Item("Apariencia...", Keys.None, ElegirApariencia));
            config.Add(Item("Cambiar mi clave...", Keys.None, () => Abrir(new CambiarClaveForm(u, forzado: false))));
            config.Add(Item("Salir de Kexi", Keys.None, Close));
            opciones.Add(Grupo("Configuración", Icono.Ajustes, config));

            var cerrar = Opcion("Cerrar sesión", Icono.Salir, Keys.None, () => { CerrarSesionSolicitada = true; Close(); });
            cerrar.Dock = DockStyle.Bottom;

            // Dock.Top apila al revés: lo último que se agrega queda arriba
            menu.Controls.Add(cerrar);
            for (int i = opciones.Count - 1; i >= 0; i--) { opciones[i].TabIndex = i; menu.Controls.Add(opciones[i]); }
            cerrar.TabIndex = opciones.Count;
            menu.Controls.Add(cabecera);
            return menu;
        }

        /// <summary>Lo que más usan el cajero y el bodeguero, a un clic en el inicio.</summary>
        private List<Tarjeta> Accesos()
        {
            var r = new List<Tarjeta>();
            if (Sesion.Usuario.EsAdmin) return r; // el administrador ve el gráfico de ventas
            void Agregar(string nombre, string detalle, Icono icono, Keys tecla, Action accion)
            {
                var t = new Tarjeta("Tecla " + tecla, icono, accion);
                t.Mostrar(nombre, detalle, Estilo.Acento);
                r.Add(t);
            }
            if (Sesion.Usuario.PuedeVender)
            {
                if (_cfg.SoloPreventa) Agregar("Preventa", "Armar un pedido para la caja", Icono.Carrito, Keys.F2, AbrirVenta);
                else Agregar("Vender", "Abrir el punto de venta", Icono.Carrito, Keys.F2, AbrirVenta);
                if (!_cfg.SoloPreventa) Agregar("Ventas", "Ver ventas y hacer devoluciones", Icono.Lista, Keys.F4, () => Abrir(new VentasForm()));
            }
            Agregar("Productos", "Buscar precios y stock", Icono.Producto, Keys.F3, () => Abrir(new ProductosForm()));
            if (Sesion.Usuario.PuedeEditarCatalogo)
            {
                Agregar("Entrada", "Registrar mercadería que llega", Icono.Entrada, Keys.F6, () => Abrir(new InventarioForm(ModoInventario.Entrada)));
                Agregar("Salida", "Registrar mermas y otras salidas", Icono.Salida, Keys.F8, () => Abrir(new InventarioForm(ModoInventario.Salida)));
                if (Sesion.Usuario.Puede(Permisos.Ajuste)) Agregar("Conteo", "Contar y corregir el stock", Icono.Lista, Keys.F9, () => Abrir(new InventarioForm(ModoInventario.Conteo)));
            }
            return r;
        }

        private BotonMenu Opcion(string texto, Icono icono, Keys atajo, Action accion)
        {
            if (atajo != Keys.None) _atajos[atajo] = accion;
            return new BotonMenu(texto, icono, atajo == Keys.None ? "" : atajo.ToString(), accion);
        }

        /// <summary>Opción que abre una lista al costado.</summary>
        private BotonMenu Grupo(string texto, Icono icono, List<ToolStripItem> items)
        {
            var lista = new ContextMenuStrip { Font = Estilo.Normal, ShowImageMargin = false };
            if (Estilo.Oscuro) lista.Renderer = new MenuOscuro();
            lista.Items.AddRange(items.ToArray());
            BotonMenu b = null;
            b = new BotonMenu(texto, icono, "›", () => lista.Show(b, new Point(b.Width, 0)));
            b.Disposed += (s, e) => lista.Dispose();
            return b;
        }

        private ToolStripMenuItem Item(string texto, Keys atajo, Action accion)
        {
            var i = new ToolStripMenuItem(texto) { Padding = new Padding(0, Estilo.Px(5), 0, Estilo.Px(5)) };
            if (atajo != Keys.None)
            {
                _atajos[atajo] = accion;
                i.ShortcutKeyDisplayString = atajo.ToString();
            }
            i.Click += (s, e) => accion();
            return i;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys tecla)
        {
            if (!_atajos.TryGetValue(tecla, out var accion)) return base.ProcessCmdKey(ref msg, tecla);
            accion();
            return true;
        }

        private void ElegirApariencia()
        {
            using (var f = new AparienciaForm())
                if (f.ShowDialog(this) != DialogResult.OK) return;
            ReabrirSolicitado = true;
            Close();
        }

        private void Abrir(Form f, bool refrescar = false)
        {
            using (f) f.ShowDialog(this);
            if (refrescar) RefrescarDatos();
            else RefrescarResumen();
        }

        private void AbrirTraslado()
        {
            int bodegas = 0;
            if (!Ui.Intentar(this, () => bodegas = BodegaRepo.Listar().Count)) return;
            if (bodegas < 2) { Ui.Aviso(this, "Hoy hay una sola bodega. Un administrador puede crear otra en Inventario > Bodegas."); return; }
            Abrir(new InventarioForm(ModoInventario.Traslado));
        }

        private void AbrirVenta()
        {
            if (_cfg.SoloPreventa) { Abrir(new VentaForm(null)); return; }
            var sesion = CajaForm.ObtenerParaVender(this);
            if (sesion != null) Abrir(new VentaForm(sesion));
        }

        private StatusStrip CrearBarraEstado()
        {
            var barra = new StatusStrip { Font = Estilo.Normal, SizingGrip = false, ShowItemToolTips = true };
            if (Estilo.Oscuro) { barra.Renderer = new MenuOscuro(); barra.BackColor = Estilo.Superficie; barra.ForeColor = Estilo.Texto; }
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
                _lblNegocio.Text = negocio;
                var bodega = BodegaRepo.Listar().Count > 1 ? " · " + BodegaRepo.DeEsteEquipo().Nombre : "";
                _conRed = true;
                _lblConexion.ForeColor = Estilo.Ok;
                _lblConexion.Text = $"● {_cfg.NombreEquipo} · {modo} · BD en {_cfg.Servidor}{bodega}";
            }
            catch (Exception ex)
            {
                _conRed = false;
                _lblConexion.ForeColor = Estilo.Error;
                _lblConexion.Text = $"● {_cfg.NombreEquipo} · {modo} · " + (Db.EsRed(ex) ? $"Sin conexión con {_cfg.Servidor}" : "Error: " + ex.Message);
            }
            RefrescarResumen();
        }

        private void RefrescarResumen() => _inicio.Actualizar();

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
