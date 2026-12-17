-- F1.0-11 (PRF-001, PRF-002, PRF-016). Varios perfiles, su historial y la comparación. El perfil elegido es el de
-- chosen_at más reciente, como la instalación elegida; sin ninguno elegido, el más antiguo (el perfil único de F0).
ALTER TABLE profile ADD COLUMN chosen_at INTEGER;

-- La nota de «Guardar revisión» y, en una revisión creada por «Volver a esta revisión», la secuencia de la que vuelve.
-- Ninguna entra en content_hash: la revisión nueva tiene la misma huella que aquella a la que vuelve (PRF-016).
ALTER TABLE profile_revision ADD COLUMN note TEXT CHECK (note IS NULL OR length(trim(note)) > 0);
ALTER TABLE profile_revision ADD COLUMN reverted_from INTEGER CHECK (reverted_from IS NULL OR reverted_from >= 1);

-- Qué revisión coincide con lo que hay en el juego (la doble marca del perfil) y qué perfiles eligen una entrada.
CREATE INDEX profile_revision_by_content ON profile_revision (content_hash);
CREATE INDEX profile_draft_item_by_entry ON profile_draft_item (entry_id);
CREATE INDEX profile_revision_item_by_entry ON profile_revision_item (entry_id);
