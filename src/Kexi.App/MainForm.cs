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
        private readonly ToolStripStatusLabel _lblPunto = new ToolStripStatusLabel("●"), _lblConexion = new ToolStripStatusLabel();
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

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (Estilo.Oscuro) PintorOscuro.Titulo(this);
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

            bool caja = u.PuedeVender && !_cfg.SoloPreventa, precios = u.PuedeEditarCatalogo && u.Puede(Permisos.Precio);

            // 1. Lo principal: vender
            if (u.PuedeVender)
            {
                var vender = Opcion(_cfg.SoloPreventa ? "Preventa" : "Caja", _cfg.SoloPreventa ? Icono.Carrito : Icono.Caja, Keys.F2, AbrirVenta);
                vender.Destacado = true;
                opciones.Add(vender);
            }

            // 2. Mantenedores: lo que se crea o se edita
            var crear = new List<ToolStripItem>
            {
                Titulo("Productos"),
                Item("Productos", Keys.F3, () => Abrir(new ProductosForm())),
                Item("Categorías", Keys.None, () => Abrir(new CategoriasForm())),
                Item("Proveedores", Keys.None, () => Abrir(new ProveedoresForm()))
            };
            if (u.PuedeEditarCatalogo)
            {
                if (precios) crear.Add(Item("Importar desde Excel...", Keys.None, () => Abrir(new ImportarForm(_cfg))));
                crear.Add(Item("Exportar a Excel...", Keys.None, () => ImportarForm.Exportar(this)));
                crear.Add(Titulo("Precios"));
                if (precios)
                {
                    crear.Add(Item("Listas de precios", Keys.None, () => Abrir(new ListasPreciosForm())));
                    crear.Add(Item("Ofertas", Keys.None, () => Abrir(new OfertasForm())));
                    crear.Add(Item("Cambiar precios por categoría...", Keys.None, () => Abrir(new CambioPreciosForm())));
                }
                crear.Add(Item("Etiquetas de precio", Keys.None, () => Abrir(new EtiquetasForm())));
            }
            if (u.PuedeVender) crear.AddRange(new[] { Titulo("Clientes"), Item("Clientes", Keys.None, () => Abrir(new ClientesForm())) });
            if (u.EsAdmin) crear.AddRange(new[] { Titulo("Caja"), Item("Formas de pago", Keys.None, () => Abrir(new FormasPagoForm())) });
            opciones.Add(Grupo("Mantenedores", Icono.Editar, crear));

            // 3. Bodega: lo que entra, sale o cambia de lugar
            if (u.PuedeEditarCatalogo)
            {
                var bodega = new List<ToolStripItem>();
                if (u.EsAdmin) bodega.Add(Item("Bodegas", Keys.None, () => Abrir(new BodegasForm(), refrescar: true)));
                bodega.Add(Item("Pedidos a proveedores", Keys.None, () => Abrir(new PedidosForm())));
                bodega.Add(Item("Entrada de mercadería", Keys.F6, () => Abrir(new InventarioForm(ModoInventario.Entrada))));
                bodega.Add(Item("Salida o merma", Keys.F8, () => Abrir(new InventarioForm(ModoInventario.Salida))));
                bodega.Add(Item("Traslado entre bodegas", Keys.None, AbrirTraslado));
                opciones.Add(Grupo("Bodega", Icono.Bodega, bodega));
            }

            // 4. Inventario: contar y corregir
            var inventario = new List<ToolStripItem>();
            if (u.Puede(Permisos.Ajuste)) inventario.Add(Item("Conteo y ajuste", Keys.F9, () => Abrir(new InventarioForm(ModoInventario.Conteo))));
            if (u.PuedeEditarCatalogo) inventario.Add(Item("Toma de inventario", Keys.None, () => Abrir(new TomasForm())));
            if (u.EsAdmin && _cfg.Modo == ModoEquipo.Caja) inventario.Add(Item("Poner inventario en 0...", Keys.None, () => Abrir(new InventarioCeroForm(_cfg.CarpetaRespaldos)))); // solo ahí se guarda el respaldo
            if (inventario.Count > 0) opciones.Add(Grupo("Inventario", Icono.Producto, inventario));

            // 5. Consultas: estados y reportes, solo para mirar
            var consultas = new List<ToolStripItem>();
            if (caja || u.PuedeVender) consultas.Add(Titulo("Caja y ventas"));
            if (caja)
            {
                consultas.Add(Item("Estado de la caja", Keys.None, () => Abrir(new CajaForm(soloVer: true))));
                consultas.Add(Item("Historial de cajas", Keys.None, () => Abrir(new CajaHistorialForm())));
                consultas.Add(Item("Ventas y devoluciones", Keys.F4, () => Abrir(new VentasForm())));
            }
            if (u.PuedeVender) consultas.Add(Item("Cuentas por cobrar (ventas a crédito)", Keys.None, () => Abrir(new CuentasForm())));
            if (u.PuedeEditarCatalogo)
            {
                consultas.Add(Titulo("Inventario"));
                consultas.Add(Item("Historial de un producto", Keys.F7, () => Abrir(new KardexForm(null))));
                consultas.Add(Item("Productos con stock bajo", Keys.None, () => Abrir(new ProductosForm(soloStockBajo: true))));
                consultas.Add(Item("Lo que falta comprar", Keys.None, () => Abrir(new FaltantesForm())));
                consultas.Add(Item("Productos por vencer", Keys.None, () => Abrir(new VencimientosForm())));
            }
            if (u.Puede(Permisos.Reportes)) // muestran costos y ganancias
            {
                consultas.Add(Titulo("Reportes"));
                consultas.Add(Item("Ventas por día", Keys.F5, () => Abrir(new ReportesForm(TipoReporte.VentasPorDia))));
                consultas.Add(Item("Ventas por cajero, vendedor, hora...", Keys.None, () => Abrir(new ReportesForm(TipoReporte.VentasPor))));
                consultas.Add(Item("Medios de pago", Keys.None, () => Abrir(new ReportesForm(TipoReporte.MediosDePago))));
                consultas.Add(Item("Productos más vendidos", Keys.None, () => Abrir(new ReportesForm(TipoReporte.ProductosMasVendidos))));
                consultas.Add(Item("Valor del inventario", Keys.None, () => Abrir(new ReportesForm(TipoReporte.ValorInventario))));
                consultas.Add(Item("Crédito de clientes", Keys.None, () => Abrir(new ReportesForm(TipoReporte.Creditos))));
                consultas.Add(Item("Mermas y pérdidas", Keys.None, () => Abrir(new ReportesForm(TipoReporte.Mermas))));
                consultas.Add(Item("Cortesías (regalos)", Keys.None, () => Abrir(new ReportesForm(TipoReporte.Cortesias))));
                if (u.EsAdmin) consultas.Add(Item("Auditoría: quién hizo qué", Keys.None, () => Abrir(new ReportesForm(TipoReporte.Auditoria))));
            }
            if (consultas.Count > 0) opciones.Add(Grupo("Consultas", Icono.Grafico, consultas));

            // 6. Herramientas: solo control
            var herramientas = new List<ToolStripItem>();
            if (caja || u.EsAdmin) herramientas.Add(Item("Control de caja", Keys.F11, () => Abrir(u.EsAdmin ? new CajasForm() : (Ventana)new CajaForm())));
            if (u.EsAdmin) herramientas.Add(Item("Usuarios y privilegios", Keys.None, () => Abrir(new UsuariosForm())));
            if (u.EsAdmin && _cfg.Modo == ModoEquipo.Caja) herramientas.Add(Item("Respaldos", Keys.None, AbrirRespaldos));
            if (herramientas.Count > 0) opciones.Add(Grupo("Herramientas", Icono.Herramienta, herramientas));

            // 7. Configuración
            var config = new List<ToolStripItem>();
            if (u.EsAdmin)
            {
                config.Add(Item("Empresa...", Keys.None, () => Abrir(new EmpresaForm(), refrescar: true)));
                config.Add(Item("Configuraciones generales...", Keys.None, () => Abrir(new GeneralForm())));
                if (_cfg.Modo == ModoEquipo.Caja) config.Add(Item("Conectar otro equipo...", Keys.None, () => Abrir(new ConectarOtroForm(_cfg))));
                config.Add(Item("Conexión a la base de datos...", Keys.None, AbrirConfigConexion));
                config.Add(new ToolStripSeparator());
            }
            config.Add(Item("Apariencia...", Keys.None, ElegirApariencia));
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
            if (items.Count > 14) // que una lista larga quepa entera en pantallas chicas
                foreach (var i in items)
                    if (i is ToolStripMenuItem) i.Padding = new Padding(0, Estilo.Px(3), 0, Estilo.Px(3));
            lista.Items.AddRange(items.ToArray());
            BotonMenu b = null;
            b = new BotonMenu(texto, icono, "›", () => lista.Show(b, new Point(b.Width, 0)));
            b.Disposed += (s, e) => lista.Dispose();
            return b;
        }

        /// <summary>Nombre de una parte de la lista: ordena, no se puede elegir.</summary>
        private static ToolStripItem Titulo(string texto) => new ToolStripLabel(texto.ToUpper()) { Font = Estilo.Fuente(8f, FontStyle.Bold), ForeColor = Estilo.TextoSuave, Margin = new Padding(Estilo.Px(2), Estilo.Px(6), 0, 0) };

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
                if (f.PantallaCompleta().ShowDialog(this) != DialogResult.OK) return;
            ReabrirSolicitado = true;
            Close();
        }

        /// <summary>Cada sección del menú ocupa la pantalla completa.</summary>
        private void Abrir(Ventana f, bool refrescar = false)
        {
            using (f) f.PantallaCompleta().ShowDialog(this);
            if (refrescar) RefrescarDatos();
            else RefrescarResumen();
        }

        private void AbrirTraslado()
        {
            int bodegas = 0;
            if (!Ui.Intentar(this, () => bodegas = BodegaRepo.Listar().Count)) return;
            if (bodegas < 2) { Ui.Aviso(this, "Hoy hay una sola bodega. Un administrador puede crear otra en Bodega > Bodegas."); return; }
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
            var barra = new StatusStrip { Font = Estilo.Chica, SizingGrip = false, ShowItemToolTips = true, Renderer = new MenuOscuro(), BackColor = Estilo.Fondo, ForeColor = Estilo.TextoSuave };
            var espacio = new ToolStripStatusLabel { Spring = true };
            _lblUsuario.Text = Sesion.Usuario.Nombre;
            _lblUsuario.ToolTipText = "Rol: " + Roles.Nombre(Sesion.Usuario.Rol);
            _lblUsuario.Margin = new Padding(20, 0, 0, 0);
            // Versión del sistema en la esquina inferior derecha
            _lblVersion.Text = VersionApp.Texto;
            _lblVersion.ForeColor = Estilo.TextoSuave;
            barra.Items.AddRange(new ToolStripItem[] { _lblPunto, _lblConexion, _lblUsuario, _lblRespaldo, espacio, _lblVersion });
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
                _lblPunto.ForeColor = Estilo.Ok;
                _lblConexion.ForeColor = Estilo.TextoSuave;
                _lblConexion.Text = $"{_cfg.NombreEquipo} · {modo}{bodega}";
                _lblConexion.ToolTipText = "Conectado a la base de datos en " + _cfg.Servidor;
            }
            catch (Exception ex)
            {
                _conRed = false;
                _lblPunto.ForeColor = _lblConexion.ForeColor = Estilo.Error;
                _lblConexion.ToolTipText = "";
                _lblConexion.Text = $"{_cfg.NombreEquipo} · {modo} · " + (Db.EsRed(ex) ? $"Sin conexión con {_cfg.Servidor}" : "Error: " + ex.Message);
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
                f.PantallaCompleta().ShowDialog(this);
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
                if (f.PantallaCompleta().ShowDialog(this) == DialogResult.OK)
                    Ui.Info(this, "Configuración guardada. Reinicie Kexi para aplicar los cambios.");
            }
        }
    }
}
