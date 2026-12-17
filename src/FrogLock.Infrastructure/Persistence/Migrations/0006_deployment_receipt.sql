-- F0-21 (DPL-002, SEC-010). Lo que una operación dejó aplicado y verificado. El manifiesto del juego manda: el recibo
-- se escribe después de sustituirlo y se rehace desde el manifiesto y el journal (ARQ §11, Consistencia).
CREATE TABLE deployment_receipt (
    operation_id TEXT PRIMARY KEY NOT NULL,
    installation_id TEXT NOT NULL,
    plan_hash TEXT NOT NULL CHECK (length(plan_hash) = 64),
    build TEXT NOT NULL,
    confirmed_at INTEGER NOT NULL
) STRICT;

CREATE INDEX deployment_receipt_by_installation ON deployment_receipt (installation_id, confirmed_at);
