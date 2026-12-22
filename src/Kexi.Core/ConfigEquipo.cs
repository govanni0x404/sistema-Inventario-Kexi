using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Kexi.Core
{
    public enum ModoEquipo { Caja, Secundario }

    /// <summary>
    /// Configuración local de cada equipo (dónde está la base de datos).
    /// Se guarda en C:\ProgramData\Kexi\kexi.ini; la clave de la BD va cifrada con DPAPI.
    /// </summary>
    public class ConfigEquipo
    {
        public ModoEquipo Modo { get; set; } = ModoEquipo.Caja;
        public string Servidor { get; set; } = "localhost";
        public int Puerto { get; set; } = 3055;
        public string RutaBd { get; set; } = "kexi";
        public string Usuario { get; set; } = "KEXI";
        public string Clave { get; set; } = "";
        public string NombreEquipo { get; set; } = Environment.MachineName;

        /// <summary>Este equipo solo arma preventas: no cobra ni ve la caja.</summary>
        public bool SoloPreventa { get; set; }

        /// <summary>Ancho del papel del comprobante en este equipo: 58 u 80 mm.</summary>
        public int AnchoPapel { get; set; } = 80;

        /// <summary>Combinación de colores de este equipo (ver Estilo.Paletas).</summary>
        public string Colores { get; set; } = "AZUL";
        public bool TemaOscuro { get; set; }
        /// <summary>Tamaño de letra y de todo lo demás, en porcentaje: uno de <see cref="TamanosLetra"/>.</summary>
        public int TamanoLetra { get; set; } = 100;
        public static readonly int[] TamanosLetra = { 100, 110, 120 };

        /// <summary>Respaldo diario; solo lo hace la Caja principal.</summary>
        public bool RespaldoAutomatico { get; set; } = true;
        public string CarpetaRespaldos { get; set; } = Path.Combine(Carpeta, "Respaldos");
        /// <summary>Segunda copia de cada respaldo (pendrive, otro disco). Vacía = no se copia.</summary>
        public string CarpetaCopia { get; set; } = "";

        /// <summary>Configuración en uso mientras el programa está abierto.</summary>
        public static ConfigEquipo Actual { get; set; }

        public static string Carpeta { get; set; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Kexi");

        public static string RutaArchivo => Path.Combine(Carpeta, "kexi.ini");

        public static bool Existe => File.Exists(RutaArchivo);

        /// <summary>
        /// Cambia algo de la configuración en uso y lo guarda. Parte de lo que hay en el archivo, para no
        /// pisar una conexión recién cambiada que todavía espera el reinicio.
        /// </summary>
        public static void Modificar(Action<ConfigEquipo> cambio)
        {
            cambio(Actual);
            var guardada = Existe ? Cargar() : Actual;
            cambio(guardada);
            guardada.Guardar();
        }

        public static ConfigEquipo Cargar()
        {
            var cfg = new ConfigEquipo();
            if (!Existe) return cfg;
            var valores = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var linea in File.ReadAllLines(RutaArchivo, Encoding.UTF8))
            {
                var l = linea.Trim();
                if (l.Length == 0 || l.StartsWith("#") || l.StartsWith(";")) continue;
                int i = l.IndexOf('=');
                if (i > 0) valores[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }
            if (valores.TryGetValue("Modo", out var m) && Enum.TryParse(m, true, out ModoEquipo modo)) cfg.Modo = modo;
            if (valores.TryGetValue("Servidor", out var s)) cfg.Servidor = s;
            if (valores.TryGetValue("Puerto", out var p) && int.TryParse(p, out var puerto)) cfg.Puerto = puerto;
            if (valores.TryGetValue("RutaBd", out var r)) cfg.RutaBd = r;
            if (valores.TryGetValue("Usuario", out var u)) cfg.Usuario = u;
            if (valores.TryGetValue("Clave", out var c)) cfg.Clave = Descifrar(c);
            if (valores.TryGetValue("NombreEquipo", out var n) && n.Length > 0) cfg.NombreEquipo = n;
            if (valores.TryGetValue("SoloPreventa", out var sp)) cfg.SoloPreventa = sp == "SI";
            if (valores.TryGetValue("AnchoPapel", out var a) && a == "58") cfg.AnchoPapel = 58;
            if (valores.TryGetValue("Colores", out var co) && co.Length > 0) cfg.Colores = co;
            if (valores.TryGetValue("Tema", out var te)) cfg.TemaOscuro = te == "OSCURO";
            if (valores.TryGetValue("TamanoLetra", out var tl) && int.TryParse(tl, out var letra) && Array.IndexOf(TamanosLetra, letra) >= 0) cfg.TamanoLetra = letra;
            if (valores.TryGetValue("RespaldoAutomatico", out var ra)) cfg.RespaldoAutomatico = ra != "NO";
            if (valores.TryGetValue("CarpetaRespaldos", out var cr) && cr.Length > 0) cfg.CarpetaRespaldos = cr;
            if (valores.TryGetValue("CarpetaCopia", out var cc)) cfg.CarpetaCopia = cc;
            return cfg;
        }

        public void Guardar()
        {
            Directory.CreateDirectory(Carpeta);
            var sb = new StringBuilder();
            sb.AppendLine("# Configuración de Kexi para este equipo");
            sb.AppendLine($"Modo={Modo}");
            sb.AppendLine($"Servidor={Servidor}");
            sb.AppendLine($"Puerto={Puerto}");
            sb.AppendLine($"RutaBd={RutaBd}");
            sb.AppendLine($"Usuario={Usuario}");
            sb.AppendLine($"Clave={Cifrar(Clave)}");
            sb.AppendLine($"NombreEquipo={NombreEquipo}");
            sb.AppendLine($"SoloPreventa={(SoloPreventa ? "SI" : "NO")}");
            sb.AppendLine($"AnchoPapel={AnchoPapel}");
            sb.AppendLine($"Colores={Colores}");
            sb.AppendLine($"Tema={(TemaOscuro ? "OSCURO" : "CLARO")}");
            sb.AppendLine($"TamanoLetra={TamanoLetra}");
            sb.AppendLine($"RespaldoAutomatico={(RespaldoAutomatico ? "SI" : "NO")}");
            sb.AppendLine($"CarpetaRespaldos={CarpetaRespaldos}");
            sb.AppendLine($"CarpetaCopia={CarpetaCopia}");
            File.WriteAllText(RutaArchivo, sb.ToString(), Encoding.UTF8);
        }

        private static string Cifrar(string texto)
        {
            if (string.IsNullOrEmpty(texto)) return "";
            var datos = ProtectedData.Protect(Encoding.UTF8.GetBytes(texto), null, DataProtectionScope.LocalMachine);
            return Convert.ToBase64String(datos);
        }

        private static string Descifrar(string base64)
        {
            if (string.IsNullOrEmpty(base64)) return "";
            try
            {
                var datos = ProtectedData.Unprotect(Convert.FromBase64String(base64), null, DataProtectionScope.LocalMachine);
                return Encoding.UTF8.GetString(datos);
            }
            catch (Exception)
            {
                return ""; // archivo copiado desde otro equipo: hay que volver a ingresar la clave
            }
        }
    }
}
