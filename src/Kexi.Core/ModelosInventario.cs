using System;
using System.Collections.Generic;

namespace Kexi.Core
{
    /// <summary>Motivo de un movimiento. Signo: 1 = entra, -1 = sale, 0 = conteo físico.</summary>
    public class TipoInventario
    {
        public const string Compra = "COMPRA";
        /// <summary>Solo desde la pantalla de venta (CortesiaRepo).</summary>
        public const string Cortesia = "CORTESIA";
        public const string Inicial = "INICIAL";
        public const string Devolucion = "DEVOLUCION";
        public const string Conteo = "CONTEO";
        public const string Toma = "TOMA";
        public const string Cero = "CERO";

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

    /// <summary>Toma de inventario: abierta mientras no tenga fecha de cierre.</summary>
    public class Toma
    {
        public int Id { get; set; }
        public DateTime Fecha { get; set; }
        public int BodegaId { get; set; }
        public string BodegaNombre { get; set; }
        /// <summary>null = todas.</summary>
        public int? CategoriaId { get; set; }
        public string CategoriaNombre { get; set; }
        public string UsuarioNombre { get; set; }
        public string Observacion { get; set; }
        public DateTime? CerradaEn { get; set; }
        public string CerradaPor { get; set; }
        public bool Anulada { get; set; }
        public int? DocumentoId { get; set; }
        public int Contados { get; set; }
        public bool Cerrada => CerradaEn.HasValue;
        public string Estado => !Cerrada ? "Abierta" : $"{(Anulada ? "Anulada" : "Aplicada")} el {CerradaEn:dd-MM-yyyy} por {CerradaPor}";
    }

    public class LineaToma
    {
        public int ProductoId { get; set; }
        public string CodigoBarras { get; set; }
        public string Nombre { get; set; }
        public bool EsPeso { get; set; }
        public long Costo { get; set; }
        /// <summary>El que hay ahora en la bodega.</summary>
        public decimal Stock { get; set; }
        /// <summary>null = nadie lo ha contado.</summary>
        public decimal? Contado { get; set; }
        /// <summary>El stock que había en el momento de contarlo.</summary>
        public decimal? Sistema { get; set; }
        public decimal? Diferencia { get; set; }
        public DateTime? Ultimo { get; set; }
        public string Quien { get; set; }
        /// <summary>Después de contarlo en la toma se corrigió con un conteo aparte: ese es el que vale.</summary>
        public bool YaCorregido { get; set; }
        public long ValorDiferencia => (long)Math.Round((Diferencia ?? 0) * Costo, MidpointRounding.AwayFromZero);
    }

    public class DocumentoInventario
    {
        public int Id { get; set; }
        public string Tipo { get; set; }
        /// <summary>null = la bodega de este equipo.</summary>
        public int? BodegaId { get; set; }
        public int? ProveedorId { get; set; }
        public string NumeroDocumento { get; set; }
        /// <summary>El pedido que se está recibiendo.</summary>
        public int? PedidoId { get; set; }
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
        /// <summary>Solo en entradas, si se sabe.</summary>
        public System.DateTime? Vence { get; set; }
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
