using System;
using System.Collections.Generic;

namespace Kexi.Core
{
    /// <summary>Roles del sistema (se guardan como texto en USUARIOS.ROL).</summary>
    public static class Roles
    {
        public const string Admin = "ADMIN";
        public const string Cajero = "CAJERO";
        public const string Bodeguero = "BODEGUERO";

        public static readonly string[] Todos = { Admin, Cajero, Bodeguero };

        public static string Nombre(string rol)
        {
            switch (rol)
            {
                case Admin: return "Administrador";
                case Cajero: return "Cajero";
                case Bodeguero: return "Bodeguero";
                default: return rol;
            }
        }
    }

    public class Usuario
    {
        public int Id { get; set; }
        public string NombreUsuario { get; set; }
        public string Nombre { get; set; }
        public string HashClave { get; set; }
        public string Rol { get; set; }
        public bool DebeCambiarClave { get; set; }
        public bool Activo { get; set; } = true;
        public DateTime CreadoEn { get; set; }

        /// <summary>Permisos que tiene hoy: los de su rol más sus excepciones. null = al guardar no se tocan.</summary>
        public HashSet<string> Permisos { get; set; }
        /// <param name="permiso">Uno de la clase Permisos.</param>
        public bool Puede(string permiso) => EsAdmin || (Permisos?.Contains(permiso) ?? false);

        public bool EsAdmin => Rol == Roles.Admin;
        public bool PuedeVender => Rol == Roles.Admin || Rol == Roles.Cajero;
        /// <summary>Puede crear y editar productos, categorías y proveedores.</summary>
        public bool PuedeEditarCatalogo => Rol == Roles.Admin || Rol == Roles.Bodeguero;
    }

    public class Categoria
    {
        public int Id { get; set; }
        public string Nombre { get; set; }
        public bool Activo { get; set; } = true;
        public override string ToString() => Nombre;
    }

    public class Proveedor
    {
        public int Id { get; set; }
        public string Rut { get; set; }
        public string Nombre { get; set; }
        public string Contacto { get; set; }
        public string Telefono { get; set; }
        public string Email { get; set; }
        public string Direccion { get; set; }
        public bool Activo { get; set; } = true;
        public override string ToString() => Nombre;
    }

    public static class TiposVenta
    {
        public const string Unidad = "UNIDAD";
        public const string Peso = "PESO";
    }

    public class Producto
    {
        public int Id { get; set; }
        /// <summary>Código de barras principal (el de la unidad). Vacío al guardar = se genera un EAN-13.</summary>
        public string CodigoBarras { get; set; }
        public string Nombre { get; set; }
        public int? CategoriaId { get; set; }
        public int? ProveedorId { get; set; }
        public string TipoVenta { get; set; } = TiposVenta.Unidad;
        /// <summary>Costo neto (sin IVA) por unidad o por kilo.</summary>
        public long Costo { get; set; }
        /// <summary>Precio de venta con IVA incluido, por unidad o por kilo.</summary>
        public long PrecioVenta { get; set; }
        /// <summary>Precio propio en la lista que se pidió; null = no tiene. Lo completa PrecioRepo.Cargar.</summary>
        public long? PrecioLista { get; set; }
        /// <summary>El de la oferta vigente más barata; null = hoy no está en oferta.</summary>
        public long? PrecioOferta { get; set; }
        public bool AfectoIva { get; set; } = true;
        /// <summary>De todas las bodegas, o solo de la que se pidió al leerlo.</summary>
        public decimal Stock { get; set; }
        public decimal StockMinimo { get; set; }
        /// <summary>Se muestra como botón en el punto de venta.</summary>
        public bool BotonVenta { get; set; }
        /// <summary>Al recibirlo se puede anotar su fecha de vencimiento.</summary>
        public bool ControlaVencimiento { get; set; }
        public bool Activo { get; set; } = true;

        // Solo lectura, para mostrar en listados
        public string CategoriaNombre { get; set; }
        public string ProveedorNombre { get; set; }

        /// <summary>Códigos adicionales (ej: el de la caja o pack). No incluye el principal.</summary>
        public List<ProductoCodigo> Codigos { get; set; } = new List<ProductoCodigo>();

        public bool EsPeso => TipoVenta == TiposVenta.Peso;
        public bool StockBajo => Activo && Stock <= StockMinimo && StockMinimo > 0;
    }

    /// <summary>Código de barras. FACTOR = unidades que descuenta (1 = unidad, 6 = pack de 6).</summary>
    public class ProductoCodigo
    {
        public int Id { get; set; }
        public int ProductoId { get; set; }
        public string CodigoBarras { get; set; }
        public decimal Factor { get; set; } = 1;
        public long? PrecioPack { get; set; }
        public string Descripcion { get; set; }
    }
}
