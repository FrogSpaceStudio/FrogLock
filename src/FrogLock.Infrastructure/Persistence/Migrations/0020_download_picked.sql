-- DL-006. Si el archivo de una descarga lo eligió FrogLock: si el autor lo cambia, elige otra vez. Lo pedido antes de esta versión
-- cuenta como elegido por el jugador.
ALTER TABLE download_job ADD COLUMN picked INTEGER NOT NULL DEFAULT 0 CHECK (picked IN (0, 1));

-- DL-016. Cuándo se quitó un fallo de la lista de lo que requiere atención. No borra nada: la operación sigue en el historial.
ALTER TABLE operation ADD COLUMN removed_at INTEGER;

-- Hasta ahora, un fallo dejaba de verse al quedar fuera de las 100 operaciones más recientes. Los que ya estaban fuera no vuelven,
-- tampoco los del juego, que no se pueden quitar de la lista: siguen en el historial.
UPDATE operation SET removed_at = coalesce(finished_at, created_at)
WHERE state IN ('failed', 'interrupted')
    AND rowid NOT IN (SELECT rowid FROM operation ORDER BY rowid DESC LIMIT 100);

-- Lo que sustituye a un fallo es otra operación de su clase con su entrada o en su instalación: se busca por ahí.
CREATE INDEX operation_by_key ON operation (kind, coalesce(installation_id, input));
