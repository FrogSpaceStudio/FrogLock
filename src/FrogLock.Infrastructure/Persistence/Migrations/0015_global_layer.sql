-- F1.0-12 (LIB-021, LIB-030, PRF-004). La capa Global: lo que se monta en froglock_global, antes que el perfil, sea cual
-- sea el perfil elegido. Es una por biblioteca, como los perfiles, y se aplica en la instalación elegida. Irremplazable
-- (ARQ §6), como el borrador: eliminar la entrada de la biblioteca la quita de Global, y Global no retiene bytes.
-- Una entrada que está aquí no cuenta en ningún perfil aunque su borrador la conserve: Global gana y no se monta dos veces.
CREATE TABLE global_layer_item (
    entry_id TEXT PRIMARY KEY NOT NULL REFERENCES library_entry (id) ON DELETE CASCADE,
    position INTEGER NOT NULL UNIQUE CHECK (position >= 0)
) STRICT;
