-- CAT-015, CAT-017. Una colección descargada es un perfil: cuál es el suyo, para seguir donde se quedó en lugar de crear otro.
CREATE TABLE profile_collection (
    profile_id TEXT PRIMARY KEY NOT NULL REFERENCES profile (id) ON DELETE CASCADE,
    provider TEXT NOT NULL,
    collection_id INTEGER NOT NULL CHECK (collection_id > 0),
    UNIQUE (provider, collection_id)
) STRICT;

-- Qué publicaciones espera un perfil: al llegar a la biblioteca se activan en él y solo en él, sea cual sea el elegido
-- entonces y aunque la app se haya cerrado a mitad. La fila se borra al activarla, o si se sabe que no se podrá.
CREATE TABLE profile_awaiting (
    profile_id TEXT NOT NULL REFERENCES profile (id) ON DELETE CASCADE,
    provider TEXT NOT NULL,
    section TEXT NOT NULL,
    item_id INTEGER NOT NULL CHECK (item_id > 0),
    PRIMARY KEY (profile_id, provider, section, item_id)
) STRICT, WITHOUT ROWID;
