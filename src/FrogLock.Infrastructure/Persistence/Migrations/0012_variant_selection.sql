-- F1.0-10 (LIB-007, LIB-008, PRF-003). Varios archivos por publicación y la selección de conjuntos de cada entrada.
--
-- vpk_set.package_sha256: el archivo del que salió el conjunto. Una publicación instalada desde varios de sus archivos es
-- una sola entrada (ARQ §6: installed_release único por publicación, installed_file varios por entrada), con conjuntos de
-- varios archivos. Hasta ahora todos salían del paquete de su entrada, y así se rellena. Se escribe siempre.
ALTER TABLE vpk_set ADD COLUMN package_sha256 TEXT REFERENCES package_artifact (sha256);

UPDATE vpk_set SET package_sha256 = (SELECT entry.package_sha256 FROM library_entry AS entry WHERE entry.id = vpk_set.entry_id);

-- Desde aquí library_entry.package_sha256 es el paquete activo: el archivo del conjunto elegido, cuya aprobación decide si
-- la entrada se puede elegir (SEC-007).
--
-- La selección guardada (ARQ §6, VariantSelection): qué conjuntos de la entrada se usan, en su orden interno. Sin filas, la
-- entrada usa su único conjunto o queda «Esperando selección». Elegir otra cosa sustituye sus filas en un lote.
CREATE TABLE variant_selection (
    entry_id TEXT NOT NULL REFERENCES library_entry (id),
    position INTEGER NOT NULL CHECK (position >= 0),
    set_id TEXT NOT NULL REFERENCES vpk_set (id),
    PRIMARY KEY (entry_id, position),
    UNIQUE (entry_id, set_id)
) STRICT;
