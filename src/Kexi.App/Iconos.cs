using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Kexi.App
{
    internal enum Icono
    {
        Ninguno, Inicio, Carrito, Caja, Lista, Persona, Producto, Bodega, Grafico, Ajustes, Salir, Guardar, Cerrar, Mas, Editar, Lupa,
        Quitar, Activar, Imprimir, Documento, Volver, Entrada, Salida, Reloj, Alerta, Carpeta, Porcentaje, Ok, Candado, Conectar, Herramienta, Estrella
    }

    /// <summary>
    /// Íconos dibujados con líneas en una cuadrícula de 24 x 24. Windows 7 no trae una fuente de íconos,
    /// y así se ven nítidos en cualquier escala. Cada uno se dibuja una vez y queda guardado.
    /// </summary>
    internal static class Iconos
    {
        private static readonly Dictionary<string, Bitmap> Listos = new Dictionary<string, Bitmap>();

        public static Bitmap Obtener(Icono icono, Color color, int lado)
        {
            var clave = $"{icono}|{color.ToArgb()}|{lado}";
            if (Listos.TryGetValue(clave, out var b)) return b;
            b = new Bitmap(lado, lado);
            using (var g = Graphics.FromImage(b))
            using (var p = new Pen(color, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(lado / 24f, lado / 24f);
                Dibujar(g, p, icono);
            }
            return Listos[clave] = b;
        }

        /// <summary>El ícono que corresponde al texto de un botón, para que la misma acción se vea igual en todas las ventanas.</summary>
        public static Icono Para(string texto)
        {
            foreach (var (inicio, icono) in PorTexto)
                if (texto.StartsWith(inicio, StringComparison.OrdinalIgnoreCase)) return icono;
            return Icono.Ninguno;
        }

        // Los más específicos van primero
        private static readonly (string, Icono)[] PorTexto =
        {
            ("Cerrar caja", Icono.Candado), ("Cerrar sesión", Icono.Salir), ("Cerrar", Icono.Cerrar), ("Cancelar", Icono.Cerrar),
            ("Guardar en Excel", Icono.Grafico), ("Guardar PDF", Icono.Documento), ("Guardar", Icono.Guardar), ("Registrar", Icono.Guardar),
            ("Nuev", Icono.Mas), ("Agregar", Icono.Mas), ("Editar", Icono.Editar), ("Buscar", Icono.Lupa), ("Favoritos", Icono.Estrella), ("Quitar", Icono.Quitar),
            ("Desactivar", Icono.Quitar), ("Activar", Icono.Activar), ("Imprimir", Icono.Imprimir), ("Ver documento", Icono.Documento),
            ("Volver", Icono.Volver), ("Devolver", Icono.Volver), ("Hacer devolución", Icono.Volver), ("Historial", Icono.Reloj),
            ("Elegir archivo", Icono.Carpeta), ("Elegir producto", Icono.Lupa), ("Elegir", Icono.Ok), ("Abrir carpeta", Icono.Carpeta),
            ("Abrir caja", Icono.Caja), ("Abrir o cerrar", Icono.Caja), ("Copiar", Icono.Lista), ("Ingreso", Icono.Entrada), ("Retiro", Icono.Salida), ("Importar", Icono.Entrada),
            ("Crear plantilla", Icono.Documento), ("Respaldar", Icono.Guardar), ("Restaurar", Icono.Volver), ("Descuento", Icono.Porcentaje),
            ("Aplicar", Icono.Ok), ("Anular", Icono.Quitar), ("Poner en 0", Icono.Quitar),
            ("Historial", Icono.Reloj), ("Ver (Enter)", Icono.Documento), ("Ver etiquetas", Icono.Documento), ("Cambiar", Icono.Editar), ("Hacer pedido", Icono.Documento), ("Recibir", Icono.Entrada), ("Agregar lo que falta", Icono.Mas), ("No esperar", Icono.Cerrar), ("Regalar", Icono.Producto), ("Abonar", Icono.Entrada), ("Pagar todo", Icono.Ok), ("Estado de cuenta", Icono.Documento), ("Ver cuenta", Icono.Lista), ("GUARDAR", Icono.Guardar), ("Pendientes", Icono.Reloj), ("Abrir", Icono.Ok), ("Precios", Icono.Porcentaje), ("Listas e historial", Icono.Reloj),
            ("Cliente", Icono.Persona), ("Salir", Icono.Salir), ("Probar", Icono.Conectar),
            ("Aceptar", Icono.Ok), ("Confirmar", Icono.Ok), ("Continuar", Icono.Ok), ("Autorizar", Icono.Ok), ("COBRAR", Icono.Ok)
        };

        private static void Dibujar(Graphics g, Pen p, Icono icono)
        {
            void L(params float[] v) // línea quebrada: x1, y1, x2, y2...
            {
                var pts = new PointF[v.Length / 2];
                for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(v[i * 2], v[i * 2 + 1]);
                g.DrawLines(p, pts);
            }
            void C(float x, float y, float r) => g.DrawEllipse(p, x - r, y - r, r * 2, r * 2);
            void R(float x, float y, float w, float h) => g.DrawRectangle(p, x, y, w, h);

            switch (icono)
            {
                case Icono.Inicio: L(3, 12, 12, 4, 21, 12); L(6, 10, 6, 20, 18, 20, 18, 10); L(10, 20, 10, 14, 14, 14, 14, 20); break;
                case Icono.Carrito: L(2, 4, 5, 4, 8, 15, 18, 15, 21, 7, 6, 7); C(9, 19.5f, 1.4f); C(17, 19.5f, 1.4f); break;
                case Icono.Caja: R(3, 11, 18, 9); L(6, 11, 6, 4, 14, 4, 14, 11); L(9, 15.5f, 15, 15.5f); L(18, 11, 18, 7); break;
                case Icono.Lista: L(5, 3, 5, 21, 8, 19, 12, 21, 16, 19, 19, 21, 19, 3, 5, 3); L(9, 8, 15, 8); L(9, 13, 15, 13); break;
                case Icono.Persona: C(12, 8, 4); g.DrawArc(p, 4, 14, 16, 14, 180, 180); break;
                case Icono.Producto: L(12, 3, 20, 7, 20, 17, 12, 21, 4, 17, 4, 7, 12, 3); L(4, 7, 12, 11, 20, 7); L(12, 11, 12, 21); break;
                case Icono.Bodega: L(3, 21, 3, 9, 12, 4, 21, 9, 21, 21); L(7, 21, 7, 13, 17, 13, 17, 21); L(7, 17, 17, 17); break;
                case Icono.Grafico: L(3, 3, 3, 21, 21, 21); L(8, 17, 8, 12); L(13, 17, 13, 7); L(18, 17, 18, 10); break;
                case Icono.Ajustes: L(4, 7, 13, 7); L(19, 7, 20, 7); C(16, 7, 2.5f); L(4, 17, 5, 17); L(11, 17, 20, 17); C(8, 17, 2.5f); break;
                case Icono.Salir: L(10, 4, 4, 4, 4, 20, 10, 20); L(9, 12, 20, 12); L(16, 8, 20, 12, 16, 16); break;
                case Icono.Guardar: L(4, 4, 16, 4, 20, 8, 20, 20, 4, 20, 4, 4); L(8, 4, 8, 9, 15, 9, 15, 4); L(8, 20, 8, 14, 16, 14, 16, 20); break;
                case Icono.Cerrar: L(6, 6, 18, 18); L(18, 6, 6, 18); break;
                case Icono.Mas: L(12, 5, 12, 19); L(5, 12, 19, 12); break;
                case Icono.Herramienta: L(4.5f, 19.5f, 12.5f, 11.5f); L(16.5f, 3.6f, 12.6f, 5.5f, 11.6f, 9.4f, 14.6f, 12.4f, 18.5f, 11.4f, 20.4f, 7.5f, 17, 9, 15, 7, 16.5f, 3.6f); break;
                case Icono.Editar: L(4, 20, 5, 15, 16, 4, 20, 8, 9, 19, 4, 20); break;
                case Icono.Estrella: L(12, 3, 14.7f, 8.8f, 21, 9.5f, 16.3f, 13.8f, 17.6f, 20, 12, 16.9f, 6.4f, 20, 7.7f, 13.8f, 3, 9.5f, 9.3f, 8.8f, 12, 3); break;
                case Icono.Lupa: C(10.5f, 10.5f, 6); L(15, 15, 20, 20); break;
                case Icono.Quitar: L(5, 12, 19, 12); break;
                case Icono.Activar: case Icono.Ok: L(5, 13, 10, 18, 19, 7); break;
                case Icono.Imprimir: L(7, 9, 7, 3, 17, 3, 17, 9); L(7, 17, 4, 17, 4, 9, 20, 9, 20, 17, 17, 17); R(7, 14, 10, 7); break;
                case Icono.Documento: L(6, 3, 14, 3, 19, 8, 19, 21, 6, 21, 6, 3); L(14, 3, 14, 8, 19, 8); L(9, 13, 16, 13); L(9, 17, 16, 17); break;
                case Icono.Volver: L(8, 5, 4, 9, 8, 13); L(4, 9, 15, 9); g.DrawArc(p, 10, 9, 10, 10, -90, 180); L(15, 19, 8, 19); break;
                case Icono.Entrada: L(12, 3, 12, 14); L(7, 9, 12, 14, 17, 9); L(4, 15, 4, 20, 20, 20, 20, 15); break;
                case Icono.Salida: L(12, 14, 12, 3); L(7, 8, 12, 3, 17, 8); L(4, 15, 4, 20, 20, 20, 20, 15); break;
                case Icono.Reloj: C(12, 12, 9); L(12, 7, 12, 12, 16, 14); break;
                case Icono.Alerta: L(12, 4, 21, 20, 3, 20, 12, 4); L(12, 10, 12, 14); L(12, 17, 12, 17.1f); break;
                case Icono.Carpeta: L(3, 19, 3, 5, 9, 5, 11, 8, 21, 8, 21, 19, 3, 19); break;
                case Icono.Porcentaje: L(6, 18, 18, 6); C(7, 7, 2.5f); C(17, 17, 2.5f); break;
                case Icono.Candado: R(5, 11, 14, 9); g.DrawArc(p, 8, 4, 8, 10, 180, 180); L(8, 9, 8, 11); L(16, 9, 16, 11); break;
                case Icono.Conectar: C(6, 12, 3); C(18, 6, 3); C(18, 18, 3); L(9, 11, 15, 7); L(9, 13, 15, 17); break;
            }
        }
    }
}
