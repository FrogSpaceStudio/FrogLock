-- F1.0-14 (LIB-014, LIB-016; ARQ §8, «Actualizar un mod»). La versión nueva de una entrada instalada desde un proveedor,
-- ya descargada, inspeccionada y extraída, mientras espera que el usuario apruebe sus bytes y decida usarla. No toca lo
-- instalado: installed_release, installed_file, los conjuntos y la selección siguen igual hasta aceptarla, y entonces se
-- sustituyen en un lote; descartarla («Conservar los archivos actuales») borra estas filas. La entrada retiene estos bytes
-- con sus propias referencias en artifact_ref.
CREATE TABLE staged_release (
    entry_id TEXT PRIMARY KEY NOT NULL REFERENCES installed_release (entry_id),
    version TEXT,
    offer_hash TEXT NOT NULL CHECK (length(offer_hash) = 64),
    staged_at INTEGER NOT NULL
) STRICT;

-- Cada archivo de la versión nueva y sus conjuntos completos. sets: los conjuntos en JSON, cada uno con su ID y sus
-- miembros (etiqueta, trozo, huella y tamaño), como los miembros de una revisión de perfil.
CREATE TABLE staged_file (
    entry_id TEXT NOT NULL REFERENCES staged_release (entry_id),
    file_id INTEGER NOT NULL CHECK (file_id > 0),
    name TEXT NOT NULL,
    size INTEGER NOT NULL CHECK (size >= 0),
    md5 TEXT CHECK (md5 IS NULL OR length(md5) = 32),
    sha256 TEXT NOT NULL REFERENCES package_artifact (sha256),
    sets TEXT NOT NULL,
    PRIMARY KEY (entry_id, file_id, sha256)
) STRICT;
