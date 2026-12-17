-- PLAN P-16 (INST-004). El permiso del jugador para que FrogLock escriba en sus instalaciones de Deadlock que lista Steam:
-- uno solo, sin caducidad y para cualquier instalación, aunque Steam la mueva o la reinstale (decisión del propietario,
-- 16-12-2026). Sin fila no hay permiso; retirarlo es borrar la fila. Sustituye al archivo de autorización del propietario,
-- que caducaba en un día y no se migra: el jugador lo da en la app.
CREATE TABLE real_installation_writes (
    id INTEGER PRIMARY KEY NOT NULL CHECK (id = 1),
    granted_at INTEGER NOT NULL
) STRICT;
