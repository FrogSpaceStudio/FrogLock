-- PLAN P-27 (INST-004, CFG-009). El permiso del jugador para que FrogLock escriba en su autoexec, aparte del de los mods
-- (real_installation_writes): uno solo, sin caducidad y para cualquier instalación (decisión del propietario, 23-12-2026). Sin
-- fila no hay permiso; retirarlo es borrar la fila. Quien ya dio el de los mods no ha dado este.
CREATE TABLE config_writes (id INTEGER PRIMARY KEY NOT NULL CHECK (id = 1), granted_at INTEGER NOT NULL) STRICT;

-- CFG-007. Los comandos de cada instalación, no de un perfil. Uno apagado conserva su valor para cuando se vuelva a encender. El
-- juego no distingue mayúsculas en el nombre.
CREATE TABLE autoexec_command (
    installation_id TEXT NOT NULL REFERENCES game_installation (id) ON DELETE CASCADE,
    name TEXT NOT NULL COLLATE NOCASE CHECK (length(name) > 0),
    value TEXT NOT NULL,
    is_on INTEGER NOT NULL CHECK (is_on IN (0, 1)),
    position INTEGER NOT NULL,
    PRIMARY KEY (installation_id, name)
) STRICT;

-- CFG-008. Si FrogLock dejó su bloque en el archivo: así se distingue uno que desapareció de uno que nunca se escribió.
CREATE TABLE autoexec_file (
    installation_id TEXT PRIMARY KEY NOT NULL REFERENCES game_installation (id) ON DELETE CASCADE,
    has_block INTEGER NOT NULL CHECK (has_block IN (0, 1))
) STRICT;
