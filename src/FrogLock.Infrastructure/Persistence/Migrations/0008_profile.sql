-- F0-26 (PRF-001, PRF-002, PRF-003, LIB-008, LIB-013). El perfil único, su borrador y sus revisiones. Irremplazable
-- (ARQ §6). Las referencias de una revisión a sus bytes son de artifact_ref, con holder_kind ProfileRevision, y se
-- escriben en el mismo lote que la revisión (ARQ §4).
CREATE TABLE profile (
    id TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL COLLATE NOCASE UNIQUE CHECK (length(trim(name)) > 0),
    created_at INTEGER NOT NULL
) STRICT;

-- Lo elegido ahora, por posición: la 0 gana. Eliminar la entrada de la biblioteca la quita del borrador; el borrador no
-- retiene bytes. Una posición que queda libre así se renumera en la siguiente orden.
CREATE TABLE profile_draft_item (
    profile_id TEXT NOT NULL REFERENCES profile (id),
    entry_id TEXT NOT NULL REFERENCES library_entry (id) ON DELETE CASCADE,
    position INTEGER NOT NULL CHECK (position >= 0),
    PRIMARY KEY (profile_id, entry_id),
    UNIQUE (profile_id, position)
) STRICT;

-- Una foto inmutable del borrador. content_hash se recalcula al leer y debe coincidir. operation_id: la operación de
-- despliegue que la guardó al aplicar; su recibo, si existe, prueba que se aplicó.
CREATE TABLE profile_revision (
    id TEXT PRIMARY KEY NOT NULL,
    profile_id TEXT NOT NULL REFERENCES profile (id),
    sequence INTEGER NOT NULL CHECK (sequence >= 1),
    content_hash TEXT NOT NULL CHECK (length(content_hash) = 64),
    saved_at INTEGER NOT NULL,
    operation_id TEXT,
    UNIQUE (profile_id, sequence)
) STRICT;

-- Sin clave ajena hacia library_entry: la revisión reproduce lo elegido aunque la entrada se elimine. members: el
-- conjunto con el papel, la huella, el tamaño y la etiqueta de cada miembro, en JSON y por orden.
CREATE TABLE profile_revision_item (
    revision_id TEXT NOT NULL REFERENCES profile_revision (id),
    entry_id TEXT NOT NULL,
    position INTEGER NOT NULL CHECK (position >= 0),
    package_sha256 TEXT NOT NULL CHECK (length(package_sha256) = 64),
    set_id TEXT NOT NULL,
    members TEXT NOT NULL,
    PRIMARY KEY (revision_id, entry_id),
    UNIQUE (revision_id, position)
) STRICT;

-- ARQ §6, invariante 6: una revisión no cambia nunca.
CREATE TRIGGER profile_revision_is_immutable BEFORE UPDATE ON profile_revision
BEGIN
    SELECT RAISE(ABORT, 'Una revisión de perfil no cambia.');
END;

CREATE TRIGGER profile_revision_item_is_immutable BEFORE UPDATE ON profile_revision_item
BEGIN
    SELECT RAISE(ABORT, 'Una revisión de perfil no cambia.');
END;
