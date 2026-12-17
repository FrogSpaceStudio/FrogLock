-- F1.0-06 (LIB-001, LIB-006). De qué publicación y de qué oferta vino una entrada instalada desde un proveedor. Es la
-- copia en library.db de lo que el catálogo decía al instalar: catalog.db es desechable (ARQ §5). Una entrada por
-- publicación: proveedor + sección + ID. La oferta (offer_hash) identifica lo instalado; F1.0-14 la compara con la actual.
CREATE TABLE installed_release (
    entry_id TEXT PRIMARY KEY NOT NULL REFERENCES library_entry (id),
    provider TEXT NOT NULL,
    section TEXT NOT NULL,
    item_id INTEGER NOT NULL CHECK (item_id > 0),
    version TEXT,
    offer_hash TEXT NOT NULL CHECK (length(offer_hash) = 64),
    installed_at INTEGER NOT NULL,
    UNIQUE (provider, section, item_id)
) STRICT;

-- Cada archivo del proveedor que se instaló, con los bytes que se descargaron de él (ARQ §6: único por entrada + ID de
-- archivo + huella). El MD5 es el que declaró el proveedor; la huella, la que se calculó al guardarlo.
CREATE TABLE installed_file (
    entry_id TEXT NOT NULL REFERENCES installed_release (entry_id),
    file_id INTEGER NOT NULL CHECK (file_id > 0),
    name TEXT NOT NULL,
    size INTEGER NOT NULL CHECK (size >= 0),
    md5 TEXT CHECK (md5 IS NULL OR length(md5) = 32),
    sha256 TEXT NOT NULL REFERENCES package_artifact (sha256),
    PRIMARY KEY (entry_id, file_id, sha256)
) STRICT;
