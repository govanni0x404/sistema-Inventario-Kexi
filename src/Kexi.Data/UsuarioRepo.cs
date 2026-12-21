using System.Collections.Generic;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    public static class UsuarioRepo
    {
        private const string Campos =
            "ID, USUARIO AS NOMBRE_USUARIO, NOMBRE, HASH_CLAVE, ROL, DEBE_CAMBIAR_CLAVE, ACTIVO, CREADO_EN";

        /// <summary>Devuelve el usuario si el nombre y la clave son correctos y está activo; si no, null.</summary>
        public static Usuario Login(string usuario, string clave)
        {
            usuario = (usuario ?? "").Trim();
            if (usuario.Length == 0 || usuario.Length > 40) return null;
            using (var cn = Db.Abrir())
            {
                var u = cn.QueryFirstOrDefault<Usuario>(
                    $"SELECT {Campos} FROM USUARIOS WHERE USUARIO = @u AND ACTIVO",
                    new { u = (usuario ?? "").Trim().ToLowerInvariant() });
                return u != null && ClaveHasher.Verificar(clave, u.HashClave) ? u : null;
            }
        }

        public static List<Usuario> Listar()
        {
            using (var cn = Db.Abrir())
                return cn.Query<Usuario>($"SELECT {Campos} FROM USUARIOS ORDER BY ACTIVO DESC, NOMBRE").ToList();
        }

        /// <summary>Crea o actualiza un usuario. Para uno nuevo, la clave es obligatoria.</summary>
        public static void Guardar(Usuario u, string claveNueva)
        {
            u.NombreUsuario = (u.NombreUsuario ?? "").Trim().ToLowerInvariant();
            u.Nombre = (u.Nombre ?? "").Trim();

            if (u.NombreUsuario.Length < 3 || u.NombreUsuario.Length > 40) throw new ValidacionException("El usuario debe tener entre 3 y 40 letras.");
            if (u.Nombre.Length > 100) throw new ValidacionException("El nombre no puede superar 100 caracteres.");
            if (u.NombreUsuario.Any(char.IsWhiteSpace)) throw new ValidacionException("El usuario no puede tener espacios.");
            if (u.Nombre.Length == 0) throw new ValidacionException("Ingrese el nombre de la persona.");
            if (!Roles.Todos.Contains(u.Rol)) throw new ValidacionException("Seleccione un rol.");
            if (u.Id == 0 && string.IsNullOrEmpty(claveNueva)) throw new ValidacionException("Ingrese una clave para el usuario nuevo.");
            if (!string.IsNullOrEmpty(claveNueva)) ValidarClave(claveNueva);

            using (var cn = Db.Abrir())
            {
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM USUARIOS WHERE USUARIO = @u AND ID <> @id",
                        new { u = u.NombreUsuario, id = u.Id }) > 0)
                    throw new ValidacionException($"Ya existe el usuario \"{u.NombreUsuario}\".");

                if (u.Id != 0 && (!u.EsAdmin || !u.Activo)) ValidarNoEsUltimoAdmin(cn, u.Id);

                if (u.Id == 0)
                {
                    u.Id = cn.ExecuteScalar<int>(
                        "INSERT INTO USUARIOS (USUARIO, NOMBRE, HASH_CLAVE, ROL, DEBE_CAMBIAR_CLAVE, ACTIVO) " +
                        "VALUES (@NombreUsuario, @Nombre, @hash, @Rol, @DebeCambiarClave, @Activo) RETURNING ID",
                        new { u.NombreUsuario, u.Nombre, hash = ClaveHasher.Hashear(claveNueva), u.Rol, u.DebeCambiarClave, u.Activo });
                }
                else
                {
                    cn.Execute("UPDATE USUARIOS SET USUARIO = @NombreUsuario, NOMBRE = @Nombre, ROL = @Rol, " +
                               "DEBE_CAMBIAR_CLAVE = @DebeCambiarClave, ACTIVO = @Activo WHERE ID = @Id", u);
                    if (!string.IsNullOrEmpty(claveNueva))
                        cn.Execute("UPDATE USUARIOS SET HASH_CLAVE = @h WHERE ID = @id",
                            new { h = ClaveHasher.Hashear(claveNueva), id = u.Id });
                }
            }
        }

        public static void CambiarClave(int usuarioId, string claveNueva, bool debeCambiar)
        {
            ValidarClave(claveNueva);
            using (var cn = Db.Abrir())
                cn.Execute("UPDATE USUARIOS SET HASH_CLAVE = @h, DEBE_CAMBIAR_CLAVE = @d WHERE ID = @id",
                    new { h = ClaveHasher.Hashear(claveNueva), d = debeCambiar, id = usuarioId });
        }

        public static void CambiarActivo(int usuarioId, bool activo)
        {
            if (!activo && Sesion.Usuario != null && Sesion.Usuario.Id == usuarioId)
                throw new ValidacionException("No puede desactivar su propio usuario.");
            using (var cn = Db.Abrir())
            {
                if (!activo) ValidarNoEsUltimoAdmin(cn, usuarioId);
                cn.Execute("UPDATE USUARIOS SET ACTIVO = @a WHERE ID = @id", new { a = activo, id = usuarioId });
            }
        }

        public static void ValidarClave(string clave)
        {
            if (clave == null || clave.Length < 4) throw new ValidacionException("La clave debe tener al menos 4 caracteres.");
        }

        /// <summary>Siempre debe quedar al menos un administrador activo.</summary>
        private static void ValidarNoEsUltimoAdmin(System.Data.IDbConnection cn, int usuarioId)
        {
            var otrosAdmins = cn.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM USUARIOS WHERE ROL = 'ADMIN' AND ACTIVO AND ID <> @id", new { id = usuarioId });
            var esAdminActivo = cn.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM USUARIOS WHERE ROL = 'ADMIN' AND ACTIVO AND ID = @id", new { id = usuarioId }) > 0;
            if (esAdminActivo && otrosAdmins == 0)
                throw new ValidacionException("Debe quedar al menos un administrador activo.");
        }
    }
}
