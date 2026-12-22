using System;

namespace Kexi.Core
{
    /// <summary>Cómo está la cuenta de un cliente hoy.</summary>
    public class EstadoCredito
    {
        public int ClienteId { get; set; }
        public string Rut { get; set; }
        public string Nombre { get; set; }
        public string Telefono { get; set; }
        /// <summary>null = no se le vende a crédito.</summary>
        public long? Limite { get; set; }
        public int Dias { get; set; }
        public long Deuda { get; set; }
        /// <summary>Todo lo vendido a crédito cuyo plazo ya pasó, pagado o no.</summary>
        public long CargosVencidos { get; set; }
        /// <summary>Todo lo abonado y devuelto.</summary>
        public long Pagado { get; set; }
        public DateTime? UltimoAbono { get; set; }
        /// <summary>Los pagos cubren primero lo más antiguo; lo vencido que no alcanzan a cubrir está atrasado.</summary>
        public long Vencido => Math.Max(0, CargosVencidos - Pagado);
        public long Disponible => Math.Max(0, (Limite ?? 0) - Deuda);
    }

    public class MovimientoCuenta
    {
        public DateTime Fecha { get; set; }
        /// <summary>1 venta a crédito, 2 abono, 3 devolución.</summary>
        public int Origen { get; set; }
        public int DocumentoId { get; set; }
        public int Folio { get; set; }
        public long Monto { get; set; }
        public DateTime? Vence { get; set; }
        /// <summary>Lo que quedó debiendo después de este movimiento.</summary>
        public long Saldo { get; set; }
        public string Detalle => (Origen == 1 ? "Compra a crédito N° " : Origen == 2 ? "Abono N° " : "Devolución N° ") + Folio.ToString("000000");
    }

    public class Abono
    {
        public int Id { get; set; }
        public int Folio { get; set; }
        public DateTime Fecha { get; set; }
        public int ClienteId { get; set; }
        public string ClienteNombre { get; set; }
        public string ClienteRut { get; set; }
        public string UsuarioNombre { get; set; }
        public string EquipoNombre { get; set; }
        public int? SesionCajaId { get; set; }
        public string MedioPago { get; set; }
        public string MedioNombre { get; set; }
        /// <summary>Cuánto baja la deuda.</summary>
        public long Monto { get; set; }
        /// <summary>Dinero que entró (en efectivo, redondeado a $10).</summary>
        public long Pagado { get; set; }
        public string Nota { get; set; }
        public DateTime? AnuladoEn { get; set; }
        /// <summary>Lo que quedó debiendo justo después de este abono.</summary>
        public long SaldoDespues { get; set; }
    }
}
