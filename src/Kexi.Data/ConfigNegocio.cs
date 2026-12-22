using System;
using FirebirdSql.Data.FirebirdClient;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>Lee y guarda la configuración del negocio (tabla CONFIGURACION, compartida por todos los equipos).</summary>
    public static class ConfigNegocio
    {
        public static string Obtener(string clave, string porDefecto = "")
        {
            using (var cn = Db.Abrir())
            using (var cmd = new FbCommand("SELECT VALOR FROM CONFIGURACION WHERE CLAVE = @c", cn))
            {
                cmd.Parameters.AddWithValue("@c", clave);
                var v = cmd.ExecuteScalar();
                return v == null || v is DBNull ? porDefecto : (string)v;
            }
        }

        /// <summary>Datos para el encabezado y el pie del comprobante.</summary>
        public static DatosNegocio Datos() => new DatosNegocio
        {
            Nombre = Obtener("NEGOCIO_NOMBRE", "Mi Negocio"), Rut = Obtener("NEGOCIO_RUT"), Giro = Obtener("NEGOCIO_GIRO"),
            Direccion = Obtener("NEGOCIO_DIRECCION"), Telefono = Obtener("NEGOCIO_TELEFONO"), MensajePie = Obtener("MENSAJE_PIE_COMPROBANTE"),
            Logo = LogoRepo.ParaTicket(LogoRepo.Obtener())
        };

        public static void Guardar(string clave, string valor)
        {
            using (var cn = Db.Abrir())
            using (var cmd = new FbCommand(
                "UPDATE OR INSERT INTO CONFIGURACION (CLAVE, VALOR) VALUES (@c, @v) MATCHING (CLAVE)", cn))
            {
                cmd.Parameters.AddWithValue("@c", clave);
                cmd.Parameters.AddWithValue("@v", valor);
                cmd.ExecuteNonQuery();
            }
        }
    }
}
