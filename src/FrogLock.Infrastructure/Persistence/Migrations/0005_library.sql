-- F0-18 (LIB-001, LIB-009, LIB-010, LIB-019). Entradas de la biblioteca y sus conjuntos VPK. Los bytes y quién los
-- retiene son de package_artifact y artifact_ref: la entrada escribe y retira sus referencias en el mismo lote que sus
-- filas (ARQ §4).
CREATE TABLE library_entry (
    id TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL CHECK (length(trim(name)) > 0),
    -- El archivo que eligió el usuario, tal como está en el almacén: lo inspeccionado y lo que se aprueba.
    package_sha256 TEXT NOT NULL REFERENCES package_artifact (sha256),
    origin TEXT NOT NULL,
    imported_at INTEGER NOT NULL
) STRICT;

CREATE INDEX library_entry_by_name ON library_entry (name COLLATE NOCASE);

-- La unidad mínima de montaje. ordinal: orden del informe dentro de la entrada. set_digest se calcula sobre las
-- huellas de sus miembros que calculó el supervisor (ARQ §9).
CREATE TABLE vpk_set (
    id TEXT PRIMARY KEY NOT NULL,
    entry_id TEXT NOT NULL REFERENCES library_entry (id),
    ordinal INTEGER NOT NULL CHECK (ordinal >= 0),
    set_digest TEXT NOT NULL CHECK (length(set_digest) = 64),
    UNIQUE (entry_id, ordinal)
) STRICT;

CREATE INDEX vpk_set_by_digest ON vpk_set (set_digest);

-- ordinal 0 es el directorio o el VPK suelto (chunk NULL); después, los trozos por índice. label: el nombre original
-- en cada nivel de anidación, en un array JSON. Es una etiqueta, nunca una ruta.
CREATE TABLE vpk_set_member (
    set_id TEXT NOT NULL REFERENCES vpk_set (id),
    ordinal INTEGER NOT NULL CHECK (ordinal >= 0),
    chunk INTEGER CHECK (chunk >= 0),
    sha256 TEXT NOT NULL REFERENCES package_artifact (sha256),
    size INTEGER NOT NULL CHECK (size >= 0),
    label TEXT NOT NULL,
    PRIMARY KEY (set_id, ordinal),
    CHECK ((ordinal = 0) = (chunk IS NULL))
) STRICT;
