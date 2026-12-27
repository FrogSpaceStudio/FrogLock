-- PLAN P-27 (CFG-013). Lo elegido en cada instalación, no en un perfil, para la sección ConVars de gameinfo.gi. Apagado conserva su valor
-- para cuando se vuelva a encender. El juego no distingue mayúsculas en el nombre. Lo escrito no se apunta: se lee del archivo.
CREATE TABLE convar_choice (
    installation_id TEXT NOT NULL REFERENCES game_installation (id) ON DELETE CASCADE,
    name TEXT NOT NULL COLLATE NOCASE CHECK (length(name) > 0),
    value TEXT NOT NULL,
    is_on INTEGER NOT NULL CHECK (is_on IN (0, 1)),
    PRIMARY KEY (installation_id, name)
) STRICT;

-- CFG-009. El permiso de Config que guardó 0022 se pidió nombrando solo autoexec.cfg, y desde aquí abre también gameinfo.gi: se olvida y
-- Config lo vuelve a pedir con los dos. El de los mods (real_installation_writes) sigue.
DELETE FROM config_writes;
