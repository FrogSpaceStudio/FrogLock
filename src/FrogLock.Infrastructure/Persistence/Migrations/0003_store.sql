-- F0-14 (SEC-021, LIB-019). Almacén por contenido. El archivo manda (ARQ §11): una fila sin blob es «Falta
-- contenido»; un blob sin fila es candidato del recolector.
CREATE TABLE package_artifact (
    sha256 TEXT PRIMARY KEY NOT NULL CHECK (length(sha256) = 64),
    size INTEGER NOT NULL CHECK (size >= 0),
    stored_at INTEGER NOT NULL,
    -- Marca de la primera pasada del recolector que lo vio sin titulares. NULL si tiene titulares o nadie lo ha mirado.
    unreferenced_since INTEGER
) STRICT;

-- Deduplicar bytes conserva todos los orígenes.
CREATE TABLE artifact_provenance (
    sha256 TEXT NOT NULL REFERENCES package_artifact (sha256),
    origin TEXT NOT NULL,
    obtained_at INTEGER NOT NULL,
    PRIMARY KEY (sha256, origin)
) STRICT;

-- Quién retiene cada artefacto: tipo e ID del titular, sin conocer su módulo (ARQ §4).
CREATE TABLE artifact_ref (
    sha256 TEXT NOT NULL REFERENCES package_artifact (sha256),
    holder_kind TEXT NOT NULL,
    holder_id TEXT NOT NULL,
    PRIMARY KEY (sha256, holder_kind, holder_id)
) STRICT;

CREATE INDEX artifact_ref_by_holder ON artifact_ref (holder_kind, holder_id);
