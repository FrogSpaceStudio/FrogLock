-- F0-17 (SEC-005, SEC-007, SEC-025, SEC-026). Informes, decisiones de confianza y resultado del autotest. Sin clave
-- ajena hacia package_artifact: un informe y una decisión hablan de unos bytes, estén o no en el almacén, y el
-- recolector borra artefactos sin mirar aquí.

-- Recalculable. Identidad: huella, política e inspector (ARQ §6). body: problemas, conjuntos con la huella de cada VPK
-- leído, hallazgos y lo no analizado, en JSON.
CREATE TABLE inspection_report (
    sha256 TEXT NOT NULL CHECK (length(sha256) = 64),
    policy_version INTEGER NOT NULL,
    inspector_version TEXT NOT NULL,
    inspected_at INTEGER NOT NULL,
    verdict TEXT NOT NULL CHECK (verdict IN ('completed', 'rejected', 'incomplete')),
    body TEXT NOT NULL,
    PRIMARY KEY (sha256, policy_version, inspector_version)
) STRICT;

-- Irremplazable: la decide el usuario. Cambiar bytes, política o inspector la deja caducada, no la borra.
CREATE TABLE trust_decision (
    sha256 TEXT NOT NULL CHECK (length(sha256) = 64),
    policy_version INTEGER NOT NULL,
    inspector_version TEXT NOT NULL,
    verdict TEXT NOT NULL CHECK (verdict IN ('approved', 'rejected')),
    decided_at INTEGER NOT NULL,
    PRIMARY KEY (sha256, policy_version, inspector_version)
) STRICT;

-- El último resultado del autotest de esta máquina, con mecanismo y hora. failed_check NULL: disponible.
CREATE TABLE isolation_check (
    id INTEGER PRIMARY KEY CHECK (id = 1),
    checked_at INTEGER NOT NULL,
    mechanism TEXT NOT NULL,
    failed_check TEXT,
    reason TEXT NOT NULL
) STRICT;
