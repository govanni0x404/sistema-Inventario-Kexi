using System.Reflection;

namespace Kexi.Core
{
    public static class VersionApp
    {
        /// <summary>Versión en formato corto, ej: "v0.1.0".</summary>
        public static string Texto
        {
            get
            {
                var v = (Assembly.GetEntryAssembly() ?? typeof(VersionApp).Assembly).GetName().Version;
                return $"v{v.Major}.{v.Minor}.{v.Build}";
            }
        }
    }
}
