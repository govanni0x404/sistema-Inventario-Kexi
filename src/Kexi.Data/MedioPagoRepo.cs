using System.Collections.Generic;
using System.Linq;
using Dapper;
using Kexi.Core;

namespace Kexi.Data
{
    /// <summary>Formas de pago de la caja. Nunca se borran: las ventas antiguas las siguen mostrando.</summary>
    public static class MedioPagoRepo
    {
        /// <summary>Una tecla para cada una al cobrar: F1 a F9.</summary>
        public const int MaximoActivas = 9;
        private const string Select = "SELECT CODIGO, NOMBRE, ACTIVO, ORDEN FROM MEDIOS_PAGO ";

        public static List<MedioPago> Listar(bool incluirInactivos = false)
        {
            using (var cn = Db.Abrir()) return cn.Query<MedioPago>(Select + (incluirInactivos ? "" : "WHERE ACTIVO ") + "ORDER BY ORDEN, CODIGO").ToList();
        }

        /// <summary>Las que mueven dinero: todas menos "A crédito".</summary>
        public static List<MedioPago> DeDinero() => Listar().Where(m => m.Codigo != MediosPago.ACredito).ToList();

        public static void Guardar(MedioPago m)
        {
            m.Nombre = (m.Nombre ?? "").Trim();
            if (m.Nombre.Length == 0) throw new ValidacionException("Ingrese el nombre de la forma de pago.");
            if (m.Nombre.Length > 40) throw new ValidacionException("El nombre no puede superar 40 caracteres.");
            var codigo = m.Codigo;
            Db.EnTransaccion((cn, tx) =>
            {
                m.Codigo = codigo;
                AuditoriaRepo.ExigirAdmin(cn, tx);
                if (m.EsFijo) throw new ValidacionException("Esta forma de pago es de Kexi: su nombre no se cambia.");
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM MEDIOS_PAGO WHERE UPPER(NOMBRE) = UPPER(@Nombre) AND CODIGO <> @codigo", new { m.Nombre, codigo = codigo ?? "" }, tx) > 0)
                    throw new ValidacionException($"Ya existe la forma de pago \"{m.Nombre}\".");
                string antes = null;
                if (codigo == null)
                {
                    ExigirLugar(cn, tx);
                    m.Codigo = "M" + (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM MEDIOS_PAGO", transaction: tx) + 1); // no se borran: no se repite
                    cn.Execute("INSERT INTO MEDIOS_PAGO (CODIGO, NOMBRE, ORDEN) VALUES (@Codigo, @Nombre, (SELECT MAX(ORDEN) + 1 FROM MEDIOS_PAGO))", new { m.Codigo, m.Nombre }, tx);
                }
                else
                {
                    antes = cn.ExecuteScalar<string>("SELECT NOMBRE FROM MEDIOS_PAGO WHERE CODIGO = @codigo", new { codigo }, tx);
                    cn.Execute("UPDATE MEDIOS_PAGO SET NOMBRE = @Nombre WHERE CODIGO = @codigo", new { m.Nombre, codigo }, tx);
                }
                var cambios = new Cambios { { "Nombre", antes, m.Nombre } };
                if (cambios.Count > 0) AuditoriaRepo.Registrar(cn, tx, "FORMA_PAGO", null, m.Nombre, cambios);
            });
        }

        public static void CambiarActivo(string codigo, bool activo)
        {
            Db.EnTransaccion((cn, tx) =>
            {
                AuditoriaRepo.ExigirAdmin(cn, tx);
                if (codigo == MediosPago.Efectivo && !activo) throw new ValidacionException("El efectivo siempre se puede usar: no se desactiva.");
                var m = cn.QueryFirst<MedioPago>(Select + "WHERE CODIGO = @codigo", new { codigo }, tx);
                if (m.Activo == activo) return;
                if (activo) ExigirLugar(cn, tx);
                cn.Execute("UPDATE MEDIOS_PAGO SET ACTIVO = @activo WHERE CODIGO = @codigo", new { activo, codigo }, tx);
                AuditoriaRepo.Registrar(cn, tx, "FORMA_PAGO", null, m.Nombre, new Cambios { { "Estado", activo ? "Inactiva" : "Activa", activo ? "Activa" : "Inactiva" } });
            });
        }

        private static void ExigirLugar(System.Data.IDbConnection cn, System.Data.IDbTransaction tx)
        {
            if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM MEDIOS_PAGO WHERE ACTIVO", transaction: tx) >= MaximoActivas)
                throw new ValidacionException($"Puede tener hasta {MaximoActivas} formas de pago activas. Desactive una que no use.");
        }

        /// <summary>Que todas existan y se sigan usando.</summary>
        internal static void ExigirActivas(System.Data.IDbConnection cn, System.Data.IDbTransaction tx, IEnumerable<string> codigos)
        {
            foreach (var codigo in codigos)
                if (cn.ExecuteScalar<int>("SELECT COUNT(*) FROM MEDIOS_PAGO WHERE CODIGO = @codigo AND ACTIVO", new { codigo = codigo ?? "" }, tx) == 0)
                    throw new ValidacionException("Esa forma de pago ya no está disponible. Elija otra.");
        }
    }
}
