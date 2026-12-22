using System;
using System.Collections.Generic;

namespace Kexi.Core
{
    public class ListaPrecios
    {
        public int Id { get; set; }
        public string Nombre { get; set; }
        /// <summary>Sobre el precio normal: -10 = 10 % más barato.</summary>
        public decimal Porcentaje { get; set; }
        public bool Activo { get; set; } = true;
        /// <summary>Solo lectura: cuántos productos tienen un precio propio en esta lista.</summary>
        public int Fijos { get; set; }
        public override string ToString() => Nombre;
    }

    public class Oferta
    {
        public int Id { get; set; }
        public string Nombre { get; set; }
        public DateTime Desde { get; set; } = DateTime.Today;
        public DateTime Hasta { get; set; } = DateTime.Today.AddDays(7);
        public bool Activo { get; set; } = true;
        public int Productos { get; set; }
        public string Estado => !Activo ? "Detenida" : DateTime.Today < Desde ? "Programada" : DateTime.Today > Hasta ? "Terminada" : "Vigente";
        public override string ToString() => Nombre;
    }

    /// <summary>Un producto con su precio propio dentro de una lista o una oferta.</summary>
    public class PrecioProducto
    {
        public int ProductoId { get; set; }
        public string CodigoBarras { get; set; }
        public string Nombre { get; set; }
        public long Normal { get; set; }
        public long Precio { get; set; }
    }

    /// <summary>Un producto dentro de un cambio de precios por grupo.</summary>
    public class CambioPrecio
    {
        public int ProductoId { get; set; }
        public string Nombre { get; set; }
        public long Costo { get; set; }
        public long Antes { get; set; }
        public long Despues { get; set; }
    }

    public class HistorialPrecio
    {
        public DateTime Fecha { get; set; }
        public string Quien { get; set; }
        public string Antes { get; set; }
        public string Despues { get; set; }
    }

    public static class Precios
    {
        /// <summary>Los precios calculados quedan terminados en 0, para que den justo en efectivo. Bajo $100 se redondea al peso.</summary>
        public static long Redondear(decimal precio) =>
            precio < 100 ? Math.Max(1, (long)Math.Round(precio, MidpointRounding.AwayFromZero)) : (long)Math.Round(precio / 10m, MidpointRounding.AwayFromZero) * 10;

        public static long Aplicar(long precio, decimal porcentaje) => porcentaje == 0 || precio <= 0 ? precio : Redondear(precio * (1 + porcentaje / 100m));

        /// <summary>
        /// Precio de la unidad, del kilo o del pack (si se escaneó uno). Con una oferta vigente se cobra el más barato.
        /// El producto debe traer PrecioLista y PrecioOferta de esa misma lista.
        /// </summary>
        public static long Calcular(Producto p, ProductoCodigo pack, ListaPrecios lista)
        {
            decimal factor = p.EsPeso ? 1 : pack?.Factor ?? 1;
            long Por(long unidad) => (long)Math.Round(unidad * factor, MidpointRounding.AwayFromZero);
            long? delPack = factor != 1 ? pack.PrecioPack : null;
            long normal = delPack ?? Por(p.PrecioVenta);
            long precio = lista == null ? normal
                : p.PrecioLista.HasValue ? Math.Min(Por(p.PrecioLista.Value), delPack ?? long.MaxValue)
                : Aplicar(normal, lista.Porcentaje);
            return p.PrecioOferta.HasValue && precio > 0 ? Math.Min(precio, Por(p.PrecioOferta.Value)) : precio;
        }
    }
}
