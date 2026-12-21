-- El producto se identifica por su código de barras principal (y por su ID, de forma interna).
-- El antiguo código interno queda opcional y sin uso: no se borra, por si se retoma más adelante.
ALTER TABLE PRODUCTOS ALTER CODIGO DROP NOT NULL;

ALTER TABLE PRODUCTO_CODIGOS ADD ES_PRINCIPAL BOOLEAN DEFAULT FALSE NOT NULL;

-- En los productos existentes, el primer código de unidad pasa a ser el principal.
-- A los que no tienen ninguno, el programa les genera un EAN-13 al actualizar.
UPDATE PRODUCTO_CODIGOS SET ES_PRINCIPAL = TRUE
WHERE ID IN (SELECT MIN(ID) FROM PRODUCTO_CODIGOS WHERE FACTOR = 1 GROUP BY PRODUCTO_ID);
