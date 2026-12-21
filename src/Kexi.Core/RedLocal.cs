using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Kexi.Core
{
    /// <summary>Errores de conexión con la Caja principal: los datos quedaron como estaban.</summary>
    public class SinConexionException : ValidacionException
    {
        public SinConexionException(string mensaje, System.Exception causa = null) : base(mensaje) { Causa = causa; }
        public System.Exception Causa { get; }
    }

    /// <summary>Se cortó la red justo al guardar y no se pudo averiguar si quedó guardado.</summary>
    public class ResultadoInciertoException : ValidacionException
    {
        public ResultadoInciertoException() : base(
            "No se sabe si la operación quedó guardada, porque la Caja no respondió.\n\n" +
            "NO la repita todavía: cuando vuelva la conexión, revise primero si aparece (las ventas, en Ventas realizadas, F4).") { }
    }

    public static class RedLocal
    {
        /// <summary>Direcciones IP de este equipo en la red local; primero las que tienen salida a un router.</summary>
        public static List<string> Direcciones()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .Select(n => n.GetIPProperties())
                    .OrderByDescending(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && g.Address.ToString() != "0.0.0.0"))
                    .SelectMany(p => p.UnicastAddresses)
                    .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && !u.Address.ToString().StartsWith("169.254."))
                    .Select(u => u.Address.ToString()).Distinct().ToList();
            }
            catch (NetworkInformationException) { return new List<string>(); }
        }
    }
}
