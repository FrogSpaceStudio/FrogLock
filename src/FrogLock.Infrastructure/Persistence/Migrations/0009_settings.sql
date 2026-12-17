-- F1.0-02 (CAT-007, SET-011). Ajustes y consentimientos: irremplazables (ARQ §6). Los ajustes que requieren reiniciar
-- no están aquí sino en bootstrap.json, que se lee antes de abrir esta base (ARQ §5).

-- Un valor por clave de SettingsRegistry, como texto. Una clave que esta versión no conoce, escrita por una más nueva,
-- se conserva.
CREATE TABLE setting (
    key TEXT PRIMARY KEY NOT NULL CHECK (length(key) > 0),
    value TEXT NOT NULL,
    saved_at INTEGER NOT NULL
) STRICT;

-- La decisión vigente sobre cada flujo de datos, uno por fila: ninguna fila autoriza a otra (SET-011). Un flujo sin fila
-- no está decidido y no está permitido. Sin CHECK sobre flow: los flujos crecen con cada fase, y uno desconocido se
-- conserva sin leerse.
CREATE TABLE consent (
    flow TEXT PRIMARY KEY NOT NULL CHECK (length(flow) > 0),
    granted INTEGER NOT NULL CHECK (granted IN (0, 1)),
    decided_at INTEGER NOT NULL
) STRICT;
