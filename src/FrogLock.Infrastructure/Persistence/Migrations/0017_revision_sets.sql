-- F1.0-10 (LIB-008, LIB-031, PRF-003). Una revisión de perfil lleva varios conjuntos de una misma entrada: un ítem por
-- conjunto, seguidos y en el orden interno de la entrada, y cada posición es un slot de la capa. Hasta ahora la clave era
-- (revision_id, entry_id), un conjunto por entrada. SQLite no cambia una clave primaria: la tabla se rehace con las mismas
-- filas, que conservan su posición, así que cada revisión guardada conserva su huella (content_hash no cambia).
CREATE TABLE profile_revision_item_sets (
    revision_id TEXT NOT NULL REFERENCES profile_revision (id),
    entry_id TEXT NOT NULL,
    position INTEGER NOT NULL CHECK (position >= 0),
    package_sha256 TEXT NOT NULL CHECK (length(package_sha256) = 64),
    set_id TEXT NOT NULL,
    members TEXT NOT NULL,
    PRIMARY KEY (revision_id, position),
    UNIQUE (revision_id, entry_id, set_id)
) STRICT;

INSERT INTO profile_revision_item_sets (revision_id, entry_id, position, package_sha256, set_id, members)
SELECT revision_id, entry_id, position, package_sha256, set_id, members FROM profile_revision_item;

-- Borrar la tabla se lleva su disparador y su índice: se crean de nuevo sobre la tabla rehecha.
DROP TABLE profile_revision_item;

ALTER TABLE profile_revision_item_sets RENAME TO profile_revision_item;

-- ARQ §6, invariante 6: una revisión no cambia nunca.
CREATE TRIGGER profile_revision_item_is_immutable BEFORE UPDATE ON profile_revision_item
BEGIN
    SELECT RAISE(ABORT, 'Una revisión de perfil no cambia.');
END;

CREATE INDEX profile_revision_item_by_entry ON profile_revision_item (entry_id);
