-- LIB-014, LIB-019 (decisión del propietario, 23-12-2026). Las revisiones de perfil dejan de retener bytes: los retienen la
-- biblioteca, lo que hay en el juego y lo que está en curso. Las filas de las revisiones no cambian.

-- Lo último que se aplicó en cada instalación pasa a retenerlo ella. Lo de Global no está en ninguna revisión: lo añade el
-- arranque desde el manifiesto del juego.
INSERT INTO artifact_ref (sha256, holder_kind, holder_id)
SELECT DISTINCT held.sha256, 'installation', receipt.installation_id
FROM deployment_receipt AS receipt
JOIN profile_revision AS revision ON revision.operation_id = receipt.operation_id
JOIN artifact_ref AS held ON held.holder_kind = 'profile_revision' AND held.holder_id = revision.id
WHERE NOT EXISTS (
    SELECT 1 FROM deployment_receipt AS later
    JOIN profile_revision AS applied ON applied.operation_id = later.operation_id
    WHERE later.installation_id = receipt.installation_id
        AND (later.confirmed_at, later.operation_id) > (receipt.confirmed_at, receipt.operation_id));

DELETE FROM artifact_ref WHERE holder_kind = 'profile_revision';

-- El recolector pasa antes de mirar el juego. Lo que ya llevaba 7 días marcado puede seguir en él sin titular, si era de
-- Global: todos los plazos empiezan de nuevo, y así nada se borra antes de que la instalación diga qué retiene.
UPDATE package_artifact SET unreferenced_since = NULL;
