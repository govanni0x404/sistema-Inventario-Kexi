using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Kexi.Core
{
    /// <summary>Pedido a un proveedor.</summary>
    public class Pedido
    {
        public int Id { get; set; }
        public int Numero { get; set; }
        public DateTime Fecha { get; set; }
        public int ProveedorId { get; set; }
        public string ProveedorNombre { get; set; }
        public string UsuarioNombre { get; set; }
        public string Nota { get; set; }
        /// <summary>Se dejó de esperar lo que faltaba.</summary>
        public DateTime? CerradoEn { get; set; }
        public List<LineaPedido> Lineas { get; set; } = new List<LineaPedido>();

        // Para el listado
        public int Productos { get; set; }
        /// <summary>Productos que todavía no llegan completos.</summary>
        public int Faltan { get; set; }
        public bool AlgoRecibido { get; set; }
        public decimal TotalNeto { get; set; }

        public bool Pendiente => CerradoEn == null && Faltan > 0;
        public string Estado => Faltan == 0 ? "Recibido" : CerradoEn != null ? (AlgoRecibido ? "Cerrado (llegó una parte)" : "Anulado") : AlgoRecibido ? "Llegó una parte" : "Esperando";
    }

    public class LineaPedido
    {
        public int ProductoId { get; set; }
        public string CodigoBarras { get; set; }
        public string Nombre { get; set; }
        public bool EsPeso { get; set; }
        public decimal Cantidad { get; set; }
        /// <summary>Neto (sin IVA) por unidad o kilo; null = no se sabe.</summary>
        public long? CostoUnitario { get; set; }
        public decimal Recibido { get; set; }
        public decimal PorLlegar => Math.Max(0, Cantidad - Recibido);
        public long Total => (long)Math.Round(Cantidad * (CostoUnitario ?? 0), MidpointRounding.AwayFromZero);
    }

    /// <summary>Producto que llegó a su stock mínimo.</summary>
    public class Faltante
    {
        public int ProductoId { get; set; }
        public string CodigoBarras { get; set; }
        public string Nombre { get; set; }
        public bool EsPeso { get; set; }
        public int? ProveedorId { get; set; }
        public string ProveedorNombre { get; set; }
        public decimal Stock { get; set; }
        public decimal StockMinimo { get; set; }
        public long Costo { get; set; }
        /// <summary>Lo que ya se pidió y no ha llegado.</summary>
        public decimal YaPedido { get; set; }
        /// <summary>Para quedar con el doble del mínimo.</summary>
        public decimal Sugerido => Math.Max(0, EsPeso ? StockMinimo * 2 - Stock - YaPedido : Math.Ceiling(StockMinimo * 2 - Stock - YaPedido));
    }

    public class PorVencer
    {
        public int ProductoId { get; set; }
        public string CodigoBarras { get; set; }
        public string Nombre { get; set; }
        public bool EsPeso { get; set; }
        public DateTime Vence { get; set; }
        /// <summary>Aproximado: se supone que primero se vendió lo que vencía antes.</summary>
        public decimal Quedan { get; set; }
        public long Costo { get; set; }
        public int Dias => (Vence.Date - DateTime.Today).Days;

        /// <param name="entradas">Lo que ha entrado con fecha de vencimiento.</param>
        public static List<(DateTime vence, decimal quedan)> Repartir(decimal stock, IEnumerable<(DateTime vence, decimal cantidad)> entradas)
        {
            var r = new List<(DateTime, decimal)>();
            foreach (var g in entradas.GroupBy(e => e.vence.Date).OrderByDescending(g => g.Key))
            {
                if (stock <= 0) break;
                var quedan = Math.Min(stock, g.Sum(e => e.cantidad));
                if (quedan > 0) r.Add((g.Key, quedan));
                stock -= quedan;
            }
            r.Reverse();
            return r;
        }
    }

    public static class Fechas
    {
        private static readonly string[] Formatos = { "d-M-yyyy", "d/M/yyyy", "d.M.yyyy", "d-M-yy", "d/M/yy", "d.M.yy", "ddMMyyyy", "ddMMyy" };

        /// <summary>Lee una fecha escrita a mano, siempre como día-mes-año aunque Windows esté en otro idioma.</summary>
        public static bool Leer(string texto, out DateTime fecha) =>
            DateTime.TryParseExact((texto ?? "").Trim(), Formatos, CultureInfo.InvariantCulture, DateTimeStyles.None, out fecha);
    }
}
