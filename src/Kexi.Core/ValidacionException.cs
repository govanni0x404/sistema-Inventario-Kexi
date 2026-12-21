using System;

namespace Kexi.Core
{
    /// <summary>Error de datos ingresados por el usuario: se muestra tal cual, como aviso (no como falla).</summary>
    public class ValidacionException : Exception
    {
        public ValidacionException(string mensaje) : base(mensaje) { }
    }

    /// <summary>Usuario que inició sesión en este equipo.</summary>
    public static class Sesion
    {
        public static Usuario Usuario { get; set; }
    }
}
