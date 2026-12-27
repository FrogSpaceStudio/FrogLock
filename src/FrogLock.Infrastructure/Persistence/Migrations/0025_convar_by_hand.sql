-- PLAN P-27 (CFG-013). El valor de la línea puesta a mano en gameinfo.gi que el jugador cambió desde FrogLock y que aún hay que quitar, como está
-- en el archivo. Nulo si no hay ninguna; al guardar se olvida, para que una que se escriba después se respete.
ALTER TABLE convar_choice ADD COLUMN replaces TEXT;
