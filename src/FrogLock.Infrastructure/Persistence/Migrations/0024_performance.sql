-- PLAN P-27 (CFG-011, CFG-013). La config de la comunidad en uso en cada instalación, no en un perfil. Sin fila, nunca se aplicó ninguna;
-- quitarla deja la fila con config_id nulo: así se sabe que el aviso de la primera vez ya se dio y que un bloque de FrogLock es suyo.
CREATE TABLE performance_choice (
    installation_id TEXT PRIMARY KEY NOT NULL REFERENCES game_installation (id) ON DELETE CASCADE,
    config_id TEXT CHECK (length(config_id) > 0),
    commit_sha TEXT,
    CHECK ((config_id IS NULL) = (commit_sha IS NULL))
) STRICT;

-- CFG-012. Una copia de cada valor, en el orden de la config: un catálogo nuevo no cambia lo que se escribe hasta que el jugador la
-- actualiza. El juego no distingue mayúsculas en el nombre. Lo escrito no se apunta: se lee del archivo.
CREATE TABLE performance_value (
    installation_id TEXT NOT NULL REFERENCES performance_choice (installation_id) ON DELETE CASCADE,
    position INTEGER NOT NULL,
    name TEXT NOT NULL COLLATE NOCASE CHECK (length(name) > 0),
    value TEXT NOT NULL,
    is_on INTEGER NOT NULL CHECK (is_on IN (0, 1)),
    PRIMARY KEY (installation_id, position),
    UNIQUE (installation_id, name)
) STRICT;
