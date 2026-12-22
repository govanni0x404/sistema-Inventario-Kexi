using System;
using System.Threading;
using System.Windows.Forms;
using Kexi.Core;
using Kexi.Data;

namespace Kexi.App
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => MostrarError(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => MostrarError(e.ExceptionObject as Exception);

            if (Instalacion.Atender(args) is int codigo) return codigo;
            Iniciar();
            return 0;
        }

        private static void Iniciar()
        {
            // Solo una instancia de Kexi abierta por equipo
            using (var mutex = new Mutex(true, "Kexi_Instancia_Unica", out bool esPrimera))
            {
                if (!esPrimera)
                {
                    MessageBox.Show("Kexi ya está abierto en este equipo.", "Kexi",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                var cfg = ConfigEquipo.Cargar();
                if (!ConfigEquipo.Existe || string.IsNullOrEmpty(cfg.Clave))
                {
                    using (var f = new ConfigForm(cfg))
                        if (f.ShowDialog() != DialogResult.OK) return;
                    cfg = ConfigEquipo.Cargar();
                }

                Estilo.Usar(cfg.Colores, cfg.TemaOscuro, cfg.TamanoLetra);
                if (!Conectar(ref cfg)) return;
                ConfigEquipo.Actual = cfg;
                Db.EsperarResultado = ComprobandoForm.Esperar;

                // Login → ventana principal. "Cerrar sesión" vuelve al login; "Salir" cierra Kexi.
                while (true)
                {
                    string negocio;
                    try { negocio = ConfigNegocio.Obtener("NEGOCIO_NOMBRE", "Mi Negocio"); }
                    catch { negocio = ""; }
                    byte[] logo = null;
                    try { logo = LogoRepo.Obtener(); } catch { } // sin logo se entra igual

                    using (var login = new LoginForm(negocio, logo))
                    {
                        if (login.ShowDialog() != DialogResult.OK) return;
                        Sesion.Usuario = login.UsuarioIngresado;
                    }

                    MainForm principal;
                    do // al cambiar los colores se abre de nuevo, con el mismo usuario
                    {
                        principal = new MainForm(cfg);
                        Application.Run(principal);
                    } while (principal.ReabrirSolicitado);
                    Sesion.Usuario = null;
                    if (!principal.CerrarSesionSolicitada) return;
                }
            }
        }

        /// <summary>Conecta con la BD y la actualiza. Si falla, ofrece reintentar o cambiar la configuración.</summary>
        private static bool Conectar(ref ConfigEquipo cfg)
        {
            while (true)
            {
                Db.Configurar(cfg);
                var error = Db.ProbarConexion(cfg);
                if (error == null)
                {
                    try
                    {
                        if (cfg.Modo == ModoEquipo.Caja && !RespaldarAntesDeActualizar(cfg)) return false;
                        Migrador.Ejecutar(permitirCambios: cfg.Modo == ModoEquipo.Caja);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        error = ex.Message;
                    }
                }

                var lugar = cfg.Modo == ModoEquipo.Caja
                    ? "la base de datos de este equipo (Caja principal)"
                    : $"la Caja principal ({cfg.Servidor})";
                var r = MessageBox.Show(
                    $"No se pudo conectar con {lugar}.\n\nDetalle: {error}\n\n" +
                    "• Reintentar: vuelve a probar.\n• Ignorar: abre la configuración de conexión.\n• Anular: cierra Kexi.",
                    "Kexi - Sin conexión", MessageBoxButtons.AbortRetryIgnore, MessageBoxIcon.Warning);

                if (r == DialogResult.Abort) return false;
                if (r == DialogResult.Ignore)
                {
                    using (var f = new ConfigForm(cfg))
                        if (f.ShowDialog() == DialogResult.OK) cfg = ConfigEquipo.Cargar();
                }
            }
        }

        /// <summary>Una versión nueva puede cambiar la base de datos: antes se guarda una copia. false = la persona prefirió no seguir.</summary>
        private static bool RespaldarAntesDeActualizar(ConfigEquipo cfg)
        {
            int actual = Migrador.VersionActual();
            if (actual == 0 || actual >= Migrador.VersionPrograma) return true; // base nueva, o ya está al día
            try { RespaldoRepo.Crear(cfg.CarpetaRespaldos, TipoRespaldo.AntesDeActualizar); return true; }
            catch (Exception ex)
            {
                return MessageBox.Show("Kexi se va a actualizar, pero no pudo guardar una copia de seguridad antes:\n\n" + ex.Message + "\n\n¿Actualizar de todas formas?",
                    "Kexi", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            }
        }

        private static void MostrarError(Exception ex)
        {
            if (ex == null) return;
            MessageBox.Show("Ocurrió un error inesperado:\n\n" + ex.Message, "Kexi",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
