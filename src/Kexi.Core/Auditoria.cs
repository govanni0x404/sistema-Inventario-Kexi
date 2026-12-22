using System.Collections;
using System.Collections.Generic;

namespace Kexi.Core
{
    /// <summary>Lo que se le puede permitir o quitar a cada usuario (tabla PERMISOS).</summary>
    public static class Permisos
    {
        public const string Descuento = "DESCUENTO";
        public const string Devolucion = "DEVOLUCION";
        public const string MovimientoCaja = "CAJA_MOVIMIENTO";
        public const string Precio = "PRECIO";
        public const string Ajuste = "AJUSTE";
        /// <summary>Regalar productos.</summary>
        public const string Cortesia = "CORTESIA";
        /// <summary>Dar crédito a un cliente, cambiar su límite o pasarse de él.</summary>
        public const string Credito = "CREDITO";
        public const string Reportes = "REPORTES";
    }

    public class Permiso
    {
        public string Codigo { get; set; }
        public string Nombre { get; set; }
    }

    /// <summary>Lista de "campo: antes → después". Solo guarda lo que de verdad cambió.</summary>
    public class Cambios : IEnumerable<(string campo, string antes, string despues)>
    {
        private readonly List<(string, string, string)> _lista = new List<(string, string, string)>();
        public int Count => _lista.Count;

        public void Add(string campo, string antes, string despues)
        {
            antes = Limpiar(antes);
            despues = Limpiar(despues);
            if (antes != despues) _lista.Add((campo, antes, despues));
        }

        private static string Limpiar(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Length > 200 ? s.Substring(0, 197) + "..." : s;

        public IEnumerator<(string campo, string antes, string despues)> GetEnumerator() => _lista.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
