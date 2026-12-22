using System;
using System.Collections.Generic;

namespace Kexi.Core
{
    /// <summary>Productos que se regalan: bajan el stock y no cuentan como venta.</summary>
    public class Cortesia
    {
        /// <summary>El del documento de inventario.</summary>
        public int Id { get; set; }
        public int Folio { get; set; }
        public DateTime Fecha { get; set; }
        public int BodegaId { get; set; }
        public int MotivoId { get; set; }
        public string MotivoNombre { get; set; }
        public int? ClienteId { get; set; }
        public string ClienteNombre { get; set; }
        public string ClienteRut { get; set; }
        public int? AutorizaId { get; set; }
        public string AutorizaNombre { get; set; }
        public string UsuarioNombre { get; set; }
        public string Nota { get; set; }
        /// <summary>La preventa que se termina regalando; queda anulada para que nadie la cobre.</summary>
        public int? PreventaId { get; set; }
        public int PreventaVersion { get; set; }
        public List<LineaCortesia> Lineas { get; set; } = new List<LineaCortesia>();
    }

    public class LineaCortesia
    {
        public int ProductoId { get; set; }
        public string Descripcion { get; set; }
        public bool EsPeso { get; set; }
        /// <summary>En unidades de stock (o kilos).</summary>
        public decimal Cantidad { get; set; }
        /// <summary>Lo que habría pagado el cliente.</summary>
        public long ValorVenta { get; set; }
    }
}
