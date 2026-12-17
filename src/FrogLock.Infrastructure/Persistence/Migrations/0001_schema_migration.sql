-- F0-11 (OPS-003, OPS-004). Una fila por migración aplicada, en la misma transacción que su script.
-- Las horas de toda la base son milisegundos Unix en UTC.
CREATE TABLE schema_migration (
    version INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    checksum TEXT NOT NULL,
    applied_at INTEGER NOT NULL
) STRICT;
