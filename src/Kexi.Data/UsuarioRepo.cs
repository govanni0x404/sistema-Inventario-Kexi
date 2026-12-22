using System.Collections.Generic;
using System.Data;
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
                if (u == null || !ClaveHasher.Verificar(clave, u.HashClave)) return null;
                u.Permisos = new HashSet<string>(cn.Query<string>(SelectPermisos, new { id = u.Id }));
                return u;
            }
        }

        public static List<Usuario> Listar()
        {
            using (var cn = Db.Abrir())
            {
                var r = cn.Query<Usuario>($"SELECT {Campos} FROM USUARIOS ORDER BY ACTIVO DESC, NOMBRE").ToList();
                var delRol = cn.Query<(string rol, string permiso)>("SELECT ROL, PERMISO FROM ROL_PERMISOS").ToLookup(x => x.rol, x => x.permiso);
                var propios = cn.Query<(int id, string permiso, bool permitido)>("SELECT USUARIO_ID, PERMISO, PERMITIDO FROM USUARIO_PERMISOS").ToLookup(x => x.id);
                foreach (var u in r)
                {
                    u.Permisos = new HashSet<string>(delRol[u.Rol]);
                    foreach (var x in propios[u.Id])
                        if (x.permitido) u.Permisos.Add(x.permiso); else u.Permisos.Remove(x.permiso);
                }
                return r;
            }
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

            int idAntes = u.Id;
            Db.EnTransaccion((cn, tx) =>
            {
                u.Id = idAntes; // si hubo que repetir
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM USUARIOS WHERE USUARIO = @u AND ID <> @id",
                        new { u = u.NombreUsuario, id = u.Id }, tx) > 0)
                    throw new ValidacionException($"Ya existe el usuario \"{u.NombreUsuario}\".");

                if (u.Id == 0)
                {
                    u.Id = cn.ExecuteScalar<int>(
                        "INSERT INTO USUARIOS (USUARIO, NOMBRE, HASH_CLAVE, ROL, DEBE_CAMBIAR_CLAVE, ACTIVO) " +
                        "VALUES (@NombreUsuario, @Nombre, @hash, @Rol, @DebeCambiarClave, @Activo) RETURNING ID",
                        new { u.NombreUsuario, u.Nombre, hash = ClaveHasher.Hashear(claveNueva), u.Rol, u.DebeCambiarClave, u.Activo }, tx);
                    var permisos = GuardarPermisos(cn, tx, u);
                    AuditoriaRepo.Registrar(cn, tx, "USUARIO_NUEVO", u.Id, u.Nombre, new Cambios { { "Usuario", null, u.NombreUsuario }, { "Rol", null, Roles.Nombre(u.Rol) }, { "Permisos", null, permisos.despues } });
                    return;
                }

                if (!u.EsAdmin || !u.Activo) ValidarNoEsUltimoAdmin(cn, tx, u.Id);
                var antes = cn.QueryFirstOrDefault<Usuario>($"SELECT {Campos} FROM USUARIOS WHERE ID = @Id", new { u.Id }, tx);
                if (antes == null) throw new ValidacionException("El usuario ya no existe.");
                cn.Execute("UPDATE USUARIOS SET USUARIO = @NombreUsuario, NOMBRE = @Nombre, ROL = @Rol, DEBE_CAMBIAR_CLAVE = @DebeCambiarClave, ACTIVO = @Activo WHERE ID = @Id",
                    new { u.NombreUsuario, u.Nombre, u.Rol, u.DebeCambiarClave, u.Activo, u.Id }, tx);
                if (!string.IsNullOrEmpty(claveNueva))
                {
                    cn.Execute("UPDATE USUARIOS SET HASH_CLAVE = @h WHERE ID = @Id", new { h = ClaveHasher.Hashear(claveNueva), u.Id }, tx);
                    AuditoriaRepo.Registrar(cn, tx, "USUARIO_CLAVE", u.Id, "De " + u.Nombre);
                }
                var (pAntes, pDespues) = GuardarPermisos(cn, tx, u);
                var cambios = new Cambios
                {
                    { "Usuario", antes.NombreUsuario, u.NombreUsuario }, { "Nombre", antes.Nombre, u.Nombre }, { "Rol", Roles.Nombre(antes.Rol), Roles.Nombre(u.Rol) },
                    { "Estado", Estado(antes.Activo), Estado(u.Activo) }, { "Permisos", pAntes, pDespues }
                };
                if (cambios.Count > 0) AuditoriaRepo.Registrar(cn, tx, "USUARIO_EDITA", u.Id, u.Nombre, cambios);
            });
        }

        private static string Estado(bool activo) => activo ? "Activo" : "Inactivo";

        /// <summary>Permisos que tiene un usuario (@id): los de su rol, cambiados por sus excepciones. El administrador los tiene todos.</summary>
        internal const string SelectPermisos =
            "SELECT p.CODIGO FROM USUARIOS u CROSS JOIN PERMISOS p LEFT JOIN ROL_PERMISOS r ON r.ROL = u.ROL AND r.PERMISO = p.CODIGO " +
            "LEFT JOIN USUARIO_PERMISOS x ON x.USUARIO_ID = u.ID AND x.PERMISO = p.CODIGO " +
            "WHERE u.ID = @id AND u.ACTIVO AND (u.ROL = 'ADMIN' OR COALESCE(x.PERMITIDO, r.PERMISO IS NOT NULL)) ORDER BY p.ORDEN";

        /// <summary>Todos los permisos que existen, y los que trae cada rol.</summary>
        public static List<Permiso> ListarPermisos(out ILookup<string, string> porRol)
        {
            using (var cn = Db.Abrir())
            {
                porRol = cn.Query<(string rol, string permiso)>("SELECT ROL, PERMISO FROM ROL_PERMISOS").ToLookup(x => x.rol, x => x.permiso);
                return cn.Query<Permiso>("SELECT CODIGO, NOMBRE FROM PERMISOS ORDER BY ORDEN").ToList();
            }
        }

        /// <summary>Guarda solo las diferencias con el rol. Devuelve los permisos de antes y de ahora, para la auditoría.</summary>
        private static (string antes, string despues) GuardarPermisos(IDbConnection cn, IDbTransaction tx, Usuario u)
        {
            string Texto()
            {
                var tiene = cn.Query<string>(SelectPermisos, new { id = u.Id }, tx).ToList();
                return string.Join(", ", cn.Query<Permiso>("SELECT CODIGO, NOMBRE FROM PERMISOS ORDER BY ORDEN", transaction: tx).Where(p => tiene.Contains(p.Codigo)).Select(p => p.Nombre));
            }
            if (u.Permisos == null || u.EsAdmin) return (null, null);
            var antes = Texto();
            cn.Execute("DELETE FROM USUARIO_PERMISOS WHERE USUARIO_ID = @Id", new { u.Id }, tx);
            var delRol = new HashSet<string>(cn.Query<string>("SELECT PERMISO FROM ROL_PERMISOS WHERE ROL = @Rol", new { u.Rol }, tx));
            foreach (var p in cn.Query<string>("SELECT CODIGO FROM PERMISOS", transaction: tx).Where(p => delRol.Contains(p) != u.Permisos.Contains(p)).ToList())
                cn.Execute("INSERT INTO USUARIO_PERMISOS (USUARIO_ID, PERMISO, PERMITIDO) VALUES (@Id, @p, @si)", new { u.Id, p, si = u.Permisos.Contains(p) }, tx);
            return (antes, Texto());
        }

        public static void CambiarClave(int usuarioId, string claveNueva, bool debeCambiar)
        {
            ValidarClave(claveNueva);
            Db.EnTransaccion((cn, tx) =>
            {
                cn.Execute("UPDATE USUARIOS SET HASH_CLAVE = @h, DEBE_CAMBIAR_CLAVE = @d WHERE ID = @id",
                    new { h = ClaveHasher.Hashear(claveNueva), d = debeCambiar, id = usuarioId }, tx);
                var nombre = cn.QueryFirstOrDefault<string>("SELECT NOMBRE FROM USUARIOS WHERE ID = @usuarioId", new { usuarioId }, tx);
                AuditoriaRepo.Registrar(cn, tx, "USUARIO_CLAVE", usuarioId, "De " + nombre, usuarioId: Sesion.Usuario?.Id ?? usuarioId);
            });
        }

        public static void CambiarActivo(int usuarioId, bool activo)
        {
            if (!activo && Sesion.Usuario != null && Sesion.Usuario.Id == usuarioId)
                throw new ValidacionException("No puede desactivar su propio usuario.");
            Db.EnTransaccion((cn, tx) =>
            {
                if (!activo) ValidarNoEsUltimoAdmin(cn, tx, usuarioId);
                var antes = cn.QueryFirst<Usuario>("SELECT NOMBRE, ACTIVO FROM USUARIOS WHERE ID = @usuarioId", new { usuarioId }, tx);
                cn.Execute("UPDATE USUARIOS SET ACTIVO = @a WHERE ID = @id", new { a = activo, id = usuarioId }, tx);
                if (antes.Activo != activo) AuditoriaRepo.Registrar(cn, tx, "USUARIO_EDITA", usuarioId, antes.Nombre, new Cambios { { "Estado", Estado(!activo), Estado(activo) } });
            });
        }

        public static void ValidarClave(string clave)
        {
            if (clave == null || clave.Length < 4) throw new ValidacionException("La clave debe tener al menos 4 caracteres.");
        }

        /// <summary>Siempre debe quedar al menos un administrador activo.</summary>
        private static void ValidarNoEsUltimoAdmin(IDbConnection cn, IDbTransaction tx, int usuarioId)
        {
            var otrosAdmins = cn.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM USUARIOS WHERE ROL = 'ADMIN' AND ACTIVO AND ID <> @id", new { id = usuarioId }, tx);
            var esAdminActivo = cn.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM USUARIOS WHERE ROL = 'ADMIN' AND ACTIVO AND ID = @id", new { id = usuarioId }, tx) > 0;
            if (esAdminActivo && otrosAdmins == 0)
                throw new ValidacionException("Debe quedar al menos un administrador activo.");
        }
    }
}
