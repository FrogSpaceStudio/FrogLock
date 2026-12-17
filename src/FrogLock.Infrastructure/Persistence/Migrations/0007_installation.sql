-- F0-25 (INST-002, INST-004, INST-005). Instalaciones elegidas y sus capacidades. Una instalación es una carpeta
-- física: physical_id (volumen e ID de carpeta) no cambia con la forma de escribir la ruta. Otra carpeta física en la
-- misma ruta es otra instalación, con otro id: los recibos de deployment_receipt se ligan a ese id y nunca se
-- reutilizan en otra raíz.
CREATE TABLE game_installation (
    id TEXT PRIMARY KEY NOT NULL,
    root TEXT NOT NULL COLLATE NOCASE UNIQUE,
    physical_id TEXT NOT NULL UNIQUE,
    client TEXT NOT NULL CHECK (client IN ('native')),
    library TEXT NOT NULL,
    build_id INTEGER NOT NULL,
    selected_at INTEGER NOT NULL
) STRICT;

-- Recalculable (ARQ §6): la última evaluación, para mostrarla con su motivo y su fecha antes de evaluar de nuevo.
CREATE TABLE installation_capability (
    installation_id TEXT NOT NULL REFERENCES game_installation (id) ON DELETE CASCADE,
    key TEXT NOT NULL,
    state TEXT NOT NULL CHECK (state IN ('available', 'read_only', 'unsupported', 'pending_validation', 'temporarily_blocked')),
    reason TEXT NOT NULL,
    evidence TEXT NOT NULL,
    checked_at INTEGER NOT NULL,
    PRIMARY KEY (installation_id, key)
) STRICT;
