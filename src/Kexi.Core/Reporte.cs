using System;
using System.Collections.Generic;
using System.Linq;

namespace Kexi.Core
{
    public enum TipoColumna { Texto, Fecha, Entero, Cantidad, Pesos, Porcentaje, FechaHora }

    public class ColumnaReporte
    {
        public string Titulo { get; }
        public TipoColumna Tipo { get; }
        /// <summary>Ancho aproximado en letras.</summary>
        public int Ancho { get; }

        public ColumnaReporte(string titulo, TipoColumna tipo, int ancho) { Titulo = titulo; Tipo = tipo; Ancho = ancho; }
    }

    /// <summary>Un reporte listo para mostrar en pantalla o exportar. En las filas, null = celda vacía.</summary>
    public class Reporte
    {
        public string Titulo { get; set; }
        public string Periodo { get; set; }
        public List<ColumnaReporte> Columnas { get; } = new List<ColumnaReporte>();
        public List<object[]> Filas { get; } = new List<object[]>();
        public object[] Totales { get; set; }
        /// <summary>Aclaraciones para leer bien los números.</summary>
        public List<string> Notas { get; } = new List<string>();
    }

    /// <summary>De qué forma se juntan las ventas en el reporte "Ventas por...".</summary>
    public enum AgruparVentas { Cajero, Vendedor, Hora, DiaSemana, Bodega, Lista, Cliente, Categoria, Proveedor, Caja }

    /// <summary>Un producto vendido (positivo) o devuelto (negativo), con todos los descuentos ya aplicados.</summary>
    public class MovimientoVenta
    {
        public DateTime Fecha { get; set; }
        public bool EsNota { get; set; }
        /// <summary>Venta o nota de crédito a la que pertenece.</summary>
        public int DocumentoId { get; set; }
        /// <summary>La venta; en una nota de crédito, la venta original.</summary>
        public int VentaId { get; set; }
        public int ProductoId { get; set; }
        public decimal Unidades { get; set; }
        public bool AfectoIva { get; set; }
        /// <summary>Con IVA incluido.</summary>
        public long Total { get; set; }
        public long Iva { get; set; }
        /// <summary>Costo neto. Si la devolución no volvió al stock es 0: esa mercadería se perdió.</summary>
        public long Costo { get; set; }
        /// <summary>El producto no tenía costo al venderse: no se puede saber su ganancia.</summary>
        public bool SinCosto { get; set; }

        public long SinIva => Total - Iva;
        public long Ganancia => SinCosto ? 0 : SinIva - Costo;

        /// <summary>
        /// Reparte el IVA del documento entre sus líneas, sin perder un peso: la suma es
        /// exactamente el IVA que muestra el comprobante.
        /// </summary>
        public static void RepartirIva(IEnumerable<MovimientoVenta> lineasDelDocumento, decimal ivaPorcentaje)
        {
            long acumulado = 0, repartido = 0;
            foreach (var m in lineasDelDocumento.Where(x => x.AfectoIva))
            {
                acumulado += m.Total;
                Clp.DesglosarIva(acumulado, ivaPorcentaje, out _, out var iva);
                m.Iva = iva - repartido;
                repartido = iva;
            }
        }
    }

    /// <summary>Lo vendido en un día; Total ya tiene descontadas las devoluciones.</summary>
    public class TotalDia
    {
        public DateTime Dia { get; set; }
        public int Ventas { get; set; }
        public long Devuelto { get; set; }
        public long Total { get; set; }
    }
}
