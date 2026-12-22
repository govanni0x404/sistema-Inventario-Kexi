using System.Collections.Generic;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    public static class CategoriaRepo
    {
        public static List<Categoria> Listar(bool incluirInactivas = false)
        {
            using (var cn = Db.Abrir())
                return cn.Query<Categoria>(
                    "SELECT ID, NOMBRE, ACTIVO FROM CATEGORIAS " +
                    (incluirInactivas ? "" : "WHERE ACTIVO ") + "ORDER BY NOMBRE").ToList();
        }

        public static void Guardar(Categoria c)
        {
            c.Nombre = (c.Nombre ?? "").Trim();
            if (c.Nombre.Length == 0) throw new ValidacionException("Ingrese el nombre de la categoría.");
            if (c.Nombre.Length > 80) throw new ValidacionException("El nombre de la categoría no puede superar 80 caracteres.");
            using (var cn = Db.Abrir())
            {
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM CATEGORIAS WHERE UPPER(NOMBRE) = UPPER(@n) AND ID <> @id",
                        new { n = c.Nombre, id = c.Id }) > 0)
                    throw new ValidacionException($"Ya existe la categoría \"{c.Nombre}\".");
                if (c.Id == 0)
                    c.Id = cn.ExecuteScalar<int>("INSERT INTO CATEGORIAS (NOMBRE, ACTIVO) VALUES (@Nombre, @Activo) RETURNING ID", c);
                else
                    cn.Execute("UPDATE CATEGORIAS SET NOMBRE = @Nombre, ACTIVO = @Activo WHERE ID = @Id", c);
            }
        }

        public static void CambiarActivo(int id, bool activo)
        {
            using (var cn = Db.Abrir())
                cn.Execute("UPDATE CATEGORIAS SET ACTIVO = @a WHERE ID = @id", new { a = activo, id });
        }
    }

    public static class ProveedorRepo
    {
        public static List<Proveedor> Listar(string filtro = null, bool incluirInactivos = false)
        {
            var sql = "SELECT ID, RUT, NOMBRE, CONTACTO, TELEFONO, EMAIL, DIRECCION, ACTIVO FROM PROVEEDORES WHERE 1=1 ";
            if (!incluirInactivos) sql += "AND ACTIVO ";
            if (!string.IsNullOrWhiteSpace(filtro))
            {
                filtro = filtro.Trim();
                if (filtro.Length > 150) filtro = filtro.Substring(0, 150);
                sql += filtro.Length <= 12 ? "AND (NOMBRE COLLATE UNICODE_CI_AI CONTAINING @f OR RUT CONTAINING @f) " : "AND NOMBRE COLLATE UNICODE_CI_AI CONTAINING @f ";
            }
            using (var cn = Db.Abrir())
                return cn.Query<Proveedor>(sql + "ORDER BY NOMBRE", new { f = filtro }).ToList();
        }

        public static void Guardar(Proveedor p)
        {
            p.Nombre = (p.Nombre ?? "").Trim();
            if (p.Nombre.Length == 0) throw new ValidacionException("Ingrese el nombre del proveedor.");
            if (!string.IsNullOrWhiteSpace(p.Rut))
            {
                if (!Rut.EsValido(p.Rut)) throw new ValidacionException("El RUT del proveedor no es válido.");
                p.Rut = Rut.Formatear(p.Rut);
            }
            else p.Rut = null;

            using (var cn = Db.Abrir())
            {
                if (p.Rut != null && cn.ExecuteScalar<int>("SELECT COUNT(*) FROM PROVEEDORES WHERE RUT = @Rut AND ID <> @Id", p) > 0)
                    throw new ValidacionException($"Ya existe un proveedor con el RUT {p.Rut}.");
                if (p.Id == 0)
                    p.Id = cn.ExecuteScalar<int>(
                        "INSERT INTO PROVEEDORES (RUT, NOMBRE, CONTACTO, TELEFONO, EMAIL, DIRECCION, ACTIVO) " +
                        "VALUES (@Rut, @Nombre, @Contacto, @Telefono, @Email, @Direccion, @Activo) RETURNING ID", p);
                else
                    cn.Execute("UPDATE PROVEEDORES SET RUT = @Rut, NOMBRE = @Nombre, CONTACTO = @Contacto, TELEFONO = @Telefono, " +
                               "EMAIL = @Email, DIRECCION = @Direccion, ACTIVO = @Activo WHERE ID = @Id", p);
            }
        }

        public static void CambiarActivo(int id, bool activo)
        {
            using (var cn = Db.Abrir())
                cn.Execute("UPDATE PROVEEDORES SET ACTIVO = @a WHERE ID = @id", new { a = activo, id });
        }
    }
}
