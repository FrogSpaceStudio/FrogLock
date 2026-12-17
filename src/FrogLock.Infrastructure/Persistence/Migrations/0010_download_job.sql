-- F1.0-05 (DL-001 a DL-009). Trabajos de descarga: lo que sobrevive al reinicio. El parcial y su validador viven en
-- downloads/partial/ y mandan sobre esta fila (ARQ §11): se reanuda desde el tamaño real del archivo. La operación que
-- ejecuta cada trabajo lleva su id como entrada.
CREATE TABLE download_job (
    id TEXT PRIMARY KEY NOT NULL,
    -- La publicación y el archivo, tal como estaban al elegirlos: proveedor + sección + ID, y proveedor + ID de archivo.
    provider TEXT NOT NULL,
    section TEXT NOT NULL,
    item_id INTEGER NOT NULL CHECK (item_id > 0),
    item_name TEXT NOT NULL CHECK (length(trim(item_name)) > 0),
    version TEXT,
    offer_hash TEXT NOT NULL CHECK (length(offer_hash) = 64),
    file_id INTEGER NOT NULL CHECK (file_id > 0),
    file_name TEXT NOT NULL,
    -- Lo que declaró el proveedor: lo descargado tiene que coincidir (DL-008).
    size INTEGER NOT NULL CHECK (size >= 0),
    md5 TEXT CHECK (md5 IS NULL OR length(md5) = 32),
    state TEXT NOT NULL CHECK (state IN ('queued', 'running', 'waiting', 'paused', 'verifying', 'completed', 'failed', 'cancelled')),
    retry_at INTEGER,
    failure TEXT,
    restarted INTEGER NOT NULL CHECK (restarted IN (0, 1)),
    -- La huella de lo descargado, ya en el almacén. Sin clave ajena: el recolector puede borrar el artefacto de un trabajo
    -- cancelado, que ya no lo retiene.
    content_sha256 TEXT CHECK (content_sha256 IS NULL OR length(content_sha256) = 64),
    created_at INTEGER NOT NULL,
    CHECK (state <> 'completed' OR content_sha256 IS NOT NULL)
) STRICT;

CREATE INDEX download_job_by_item ON download_job (provider, section, item_id);

CREATE INDEX download_job_by_state ON download_job (state);
