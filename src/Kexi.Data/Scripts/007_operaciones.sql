-- Clave única de cada operación (venta, devolución, caja, inventario), guardada en su misma transacción.
-- Si la red se corta justo al guardar, el equipo busca su clave aquí y sabe si la operación quedó o no.
-- ANULADA: el equipo reservó la clave al comprobar, para que la operación perdida ya no pueda aparecer después.
-- Se limpia sola: solo se conservan los últimos días.
EXECUTE BLOCK AS BEGIN IF (NOT EXISTS(SELECT 1 FROM RDB$RELATIONS WHERE RDB$RELATION_NAME = 'OPERACIONES')) THEN EXECUTE STATEMENT 'CREATE TABLE OPERACIONES (CLAVE CHAR(32) CHARACTER SET ASCII NOT NULL PRIMARY KEY, FECHA TIMESTAMP DEFAULT CURRENT_TIMESTAMP NOT NULL, ANULADA BOOLEAN DEFAULT FALSE NOT NULL)'; END;
