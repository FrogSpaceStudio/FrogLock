-- S-03 (SET-011; auditoría F1.0-security). Desde aquí, los consentimientos dados con los datos de ejemplo se guardan
-- con el prefijo «sample.» y no cuentan para GameBanana real, ni al revés. Los de antes no dicen en qué modo se dieron,
-- así que ninguno puede seguir valiendo como permiso: se quitan y cada flujo se vuelve a preguntar en el modo en que se
-- use. Quitar una decisión solo hace que se pregunte otra vez; nunca deja un flujo permitido.
DELETE FROM consent;
