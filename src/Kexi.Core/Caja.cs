using System;
using System.Collections.Generic;

namespace Kexi.Core
{
    public class MotivoCaja
    {
        public int Id { get; set; }
        public string Nombre { get; set; }
        /// <summary>Los "otros": hay que escribir de qué se trata.</summary>
        public bool PideDetalle { get; set; }
        public override string ToString() => Nombre;
    }

    /// <summary>Ingreso o retiro de efectivo.</summary>
    public class MovimientoCaja
    {
        public int Id { get; set; }
        public DateTime Fecha { get; set; }
        public bool EsIngreso { get; set; }
        public long Monto { get; set; }
        /// <summary>El motivo y, si se escribió, su detalle.</summary>
        public string Motivo { get; set; }
        public string UsuarioNombre { get; set; }
        public string EquipoNombre { get; set; }
    }

    /// <summary>Una apertura de caja completa, abierta o ya cerrada.</summary>
    public class CierreCaja
    {
        public static readonly int[] Denominaciones = { 20000, 10000, 5000, 2000, 1000, 500, 100, 50, 10 };

        public int Id { get; set; }
        public string EquipoNombre { get; set; }
        public string UsuarioNombre { get; set; }
        public DateTime AbiertaEn { get; set; }
        /// <summary>null = sigue abierta.</summary>
        public DateTime? CerradaEn { get; set; }
        public string CerradaPor { get; set; }
        public long? Contado { get; set; }
        public string Observacion { get; set; }
        public ResumenCaja Resumen { get; set; }
        public List<MovimientoCaja> Movimientos { get; set; } = new List<MovimientoCaja>();
        /// <summary>Cuántos billetes o monedas de cada valor.</summary>
        public List<(int valor, int cantidad)> Conteo { get; set; } = new List<(int, int)>();
        public long Diferencia => (Contado ?? 0) - Resumen.EfectivoEsperado;
        public string TextoDiferencia => Contado == null ? "" : Diferencia == 0 ? "Cuadra" : Diferencia > 0 ? "Sobran " + Clp.Formatear(Diferencia) : "Faltan " + Clp.Formatear(-Diferencia);
    }
}
