-- F0-13 (DL-005). Trabajos de fondo que muestra Actividad. Una fila es un intento: un estado terminal no cambia.
-- El orden de llegada es el rowid.
CREATE TABLE operation (
    id TEXT PRIMARY KEY NOT NULL,
    kind TEXT NOT NULL,
    installation_id TEXT,
    input TEXT NOT NULL,
    state TEXT NOT NULL CHECK (state IN ('queued', 'running', 'succeeded', 'failed', 'cancelled', 'interrupted')),
    failure TEXT,
    created_at INTEGER NOT NULL,
    started_at INTEGER,
    finished_at INTEGER
) STRICT;

CREATE INDEX operation_by_state ON operation (state);
