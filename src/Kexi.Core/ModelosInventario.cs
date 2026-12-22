using System;
using System.Collections.Generic;

namespace Kexi.Core
{
    /// <summary>Motivo de un movimiento. Signo: 1 = entra, -1 = sale, 0 = conteo físico.</summary>
    public class TipoInventario
    {
        public const string Compra = "COMPRA";
        public const string Inicial = "INICIAL";
        public const string Devolucion = "DEVOLUCION";
        public const string Conteo = "CONTEO";

        public string Codigo { get; set; }
        public string Nombre { get; set; }
        public int Signo { get; set; }
        /// <summary>Compra y devolución llevan proveedor y número de documento.</summary>
        public bool UsaProveedor => Codigo == Compra || Codigo == Devolucion;
        public override string ToString() => Nombre;
    }

    public class Bodega
    {
        public int Id { get; set; }
        public string Nombre { get; set; }
        /// <summary>La que usan los equipos que no tienen otra asignada.</summary>
        public bool EsPrincipal { get; set; }
        public bool Activo { get; set; } = true;
        /// <summary>Solo lectura: nombres de los equipos que venden de aquí.</summary>
        public string Equipos { get; set; }
        public override string ToString() => Nombre;
    }

    public class DocumentoInventario
    {
        public int Id { get; set; }
        public string Tipo { get; set; }
        /// <summary>null = la bodega de este equipo.</summary>
        public int? BodegaId { get; set; }
        public int? ProveedorId { get; set; }
        public string NumeroDocumento { get; set; }
        public string Observacion { get; set; }
        /// <summary>En entradas: deja el costo ingresado como nuevo costo del producto.</summary>
        public bool ActualizarCosto { get; set; }
        public List<LineaInventario> Lineas { get; set; } = new List<LineaInventario>();
    }

    public class LineaInventario
    {
        public int ProductoId { get; set; }
        /// <summary>Siempre positiva. En un conteo es la cantidad contada (puede ser 0).</summary>
        public decimal Cantidad { get; set; }
        /// <summary>Costo neto (sin IVA) por unidad o kilo; solo en entradas.</summary>
        public long? CostoUnitario { get; set; }
    }

    public class MovimientoKardex
    {
        public DateTime Fecha { get; set; }
        public string Movimiento { get; set; }
        public decimal Cantidad { get; set; }
        /// <summary>Stock que quedó después de este movimiento.</summary>
        public decimal Saldo { get; set; }
        public long? CostoUnitario { get; set; }
        public string Documento { get; set; }
        public string ProveedorNombre { get; set; }
        public string UsuarioNombre { get; set; }
        public string BodegaNombre { get; set; }
        public string Observacion { get; set; }
    }
}
