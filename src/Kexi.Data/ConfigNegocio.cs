using System;
using System.Collections.Generic;
using Dapper;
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

        public const string ClaveLetrasBuscar = "VENTA_LETRAS_BUSCAR";

        /// <summary>Con cuántas letras se abre la lista de productos al vender (1 a 10; de fábrica, 3).</summary>
        public static int LetrasBuscar() => int.TryParse(Obtener(ClaveLetrasBuscar, "3"), out var n) ? Math.Max(1, Math.Min(10, n)) : 3;

        /// <summary>Datos para el encabezado y el pie del comprobante.</summary>
        public static DatosNegocio Datos() => new DatosNegocio
        {
            Nombre = Obtener("NEGOCIO_NOMBRE", "Mi Negocio"), Rut = Obtener("NEGOCIO_RUT"), Giro = Obtener("NEGOCIO_GIRO"),
            Direccion = Obtener("NEGOCIO_DIRECCION"), Telefono = Obtener("NEGOCIO_TELEFONO"), MensajePie = Obtener("MENSAJE_PIE_COMPROBANTE"),
            Logo = LogoRepo.ParaTicket(LogoRepo.Obtener())
        };

        /// <summary>Guarda varios datos juntos (todo o nada) y anota en la auditoría los que cambiaron.</summary>
        /// <param name="datos">Clave, nombre para mostrar y valor nuevo.</param>
        public static void Guardar(IEnumerable<(string clave, string nombre, string valor)> datos, byte[] logo, bool logoCambiado)
        {
            Db.EnTransaccion((cn, tx) =>
            {
                var cambios = new Cambios();
                foreach (var (clave, nombre, valor) in datos)
                {
                    cambios.Add(nombre, cn.QueryFirstOrDefault<string>("SELECT VALOR FROM CONFIGURACION WHERE CLAVE = @clave", new { clave }, tx), valor);
                    cn.Execute("UPDATE OR INSERT INTO CONFIGURACION (CLAVE, VALOR) VALUES (@clave, @valor) MATCHING (CLAVE)", new { clave, valor }, tx);
                }
                if (logoCambiado)
                {
                    cambios.Add("Logo", cn.ExecuteScalar<int>("SELECT COUNT(*) FROM IMAGENES WHERE CLAVE = 'LOGO'", transaction: tx) > 0 ? "El anterior" : null, logo == null ? null : "Uno nuevo");
                    LogoRepo.Guardar(cn, tx, logo);
                }
                if (cambios.Count > 0) AuditoriaRepo.Registrar(cn, tx, "CONFIGURACION", null, null, cambios);
            });
        }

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
