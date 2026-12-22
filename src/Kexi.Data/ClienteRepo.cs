using System.Collections.Generic;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    public static class ClienteRepo
    {
        /// <summary>Busca por nombre o por RUT (con o sin puntos y guion).</summary>
        public static List<Cliente> Listar(string filtro = null, bool incluirInactivos = false, int max = 300)
        {
            var sql = $"SELECT FIRST {max} ID, RUT, NOMBRE, GIRO, TELEFONO, EMAIL, DIRECCION, COMUNA, LISTA_ID, CREDITO_LIMITE, CREDITO_DIAS, ACTIVO FROM CLIENTES WHERE 1=1 ";
            if (!incluirInactivos) sql += "AND ACTIVO ";
            filtro = (filtro ?? "").Trim();
            if (filtro.Length > 150) filtro = filtro.Substring(0, 150);
            var rut = filtro.All(c => char.IsDigit(c) || ".-kK ".IndexOf(c) >= 0) ? Rut.Limpiar(filtro) : "";
            if (filtro.Length > 0)
                sql += rut.Length > 0 && rut.Length <= 9
                    ? "AND (NOMBRE COLLATE UNICODE_CI_AI CONTAINING @filtro OR REPLACE(REPLACE(RUT, '.', ''), '-', '') STARTING WITH @rut) "
                    : "AND NOMBRE COLLATE UNICODE_CI_AI CONTAINING @filtro ";
            using (var cn = Db.Abrir())
                return cn.Query<Cliente>(sql + "ORDER BY NOMBRE", new { filtro, rut }).ToList();
        }

        public static Cliente Obtener(int id)
        {
            using (var cn = Db.Abrir())
                return cn.QueryFirstOrDefault<Cliente>("SELECT ID, RUT, NOMBRE, GIRO, TELEFONO, EMAIL, DIRECCION, COMUNA, LISTA_ID, CREDITO_LIMITE, CREDITO_DIAS, ACTIVO FROM CLIENTES WHERE ID = @id", new { id });
        }

        public static void Guardar(Cliente c)
        {
            c.Nombre = (c.Nombre ?? "").Trim();
            if (!Rut.EsValido(c.Rut)) throw new ValidacionException("El RUT del cliente no es válido.");
            c.Rut = Rut.Formatear(c.Rut);
            if (c.Nombre.Length == 0) throw new ValidacionException("Ingrese el nombre del cliente.");
            if (c.CreditoLimite < 0 || c.CreditoLimite > CajaRepo.MontoMaximo) throw new ValidacionException("El límite de crédito no es válido.");
            if (c.CreditoDias < 0 || c.CreditoDias > 365) throw new ValidacionException("El plazo debe ser entre 0 y 365 días.");
            int id = c.Id;
            Db.EnTransaccion((cn, tx) =>
            {
                c.Id = id;
                var otro = cn.QueryFirstOrDefault<string>("SELECT NOMBRE FROM CLIENTES WHERE RUT = @Rut AND ID <> @Id", new { c.Rut, c.Id }, tx);
                if (otro != null) throw new ValidacionException($"El RUT {c.Rut} ya está registrado a nombre de \"{otro}\".");
                var antes = c.Id == 0 ? new Cliente() : cn.QueryFirstOrDefault<Cliente>("SELECT LISTA_ID, CREDITO_LIMITE, CREDITO_DIAS FROM CLIENTES WHERE ID = @Id", new { c.Id }, tx);
                string Limite(Cliente x) => x.CreditoLimite.HasValue ? Clp.Formatear(x.CreditoLimite.Value) : "Sin crédito";
                var credito = new Cambios { { "Límite", Limite(antes), Limite(c) } };
                if (c.CreditoLimite.HasValue || antes.CreditoLimite.HasValue) credito.Add("Plazo", antes.CreditoDias + " días", c.CreditoDias + " días");
                if (credito.Count > 0 && Sesion.Usuario != null) AuditoriaRepo.Exigir(cn, tx, Sesion.Usuario.Id, Permisos.Credito, "Su usuario no tiene permiso para dar crédito a los clientes.");
                if (antes.ListaId != c.ListaId && Sesion.Usuario != null) AuditoriaRepo.Exigir(cn, tx, Sesion.Usuario.Id, Permisos.Precio, "Su usuario no tiene permiso para cambiar la lista de precios de un cliente.");
                if (c.Id == 0)
                    c.Id = cn.ExecuteScalar<int>(
                        "INSERT INTO CLIENTES (RUT, NOMBRE, GIRO, TELEFONO, EMAIL, DIRECCION, COMUNA, LISTA_ID, CREDITO_LIMITE, CREDITO_DIAS, ACTIVO) " +
                        "VALUES (@Rut, @Nombre, @Giro, @Telefono, @Email, @Direccion, @Comuna, @ListaId, @CreditoLimite, @CreditoDias, @Activo) RETURNING ID", c, tx);
                else
                    cn.Execute("UPDATE CLIENTES SET RUT = @Rut, NOMBRE = @Nombre, GIRO = @Giro, TELEFONO = @Telefono, EMAIL = @Email, " +
                               "DIRECCION = @Direccion, COMUNA = @Comuna, LISTA_ID = @ListaId, CREDITO_LIMITE = @CreditoLimite, CREDITO_DIAS = @CreditoDias, ACTIVO = @Activo WHERE ID = @Id", c, tx);
                if (credito.Count > 0) AuditoriaRepo.Registrar(cn, tx, "CLIENTE_CREDITO", c.Id, c.Nombre, credito);
            });
        }

        public static void CambiarActivo(int id, bool activo)
        {
            using (var cn = Db.Abrir())
                cn.Execute("UPDATE CLIENTES SET ACTIVO = @activo WHERE ID = @id", new { activo, id });
        }
    }
}
