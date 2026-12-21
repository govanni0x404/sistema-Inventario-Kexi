-- Secuencia para generar códigos internos de producto automáticamente (P00001, P00002, ...)
CREATE SEQUENCE SEQ_CODIGO_PRODUCTO;

-- Búsqueda rápida de productos activos por categoría
CREATE INDEX IX_PRODUCTOS_CATEGORIA ON PRODUCTOS (CATEGORIA_ID);
