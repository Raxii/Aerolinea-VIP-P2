# Casos de prueba manuales (con evidencia)

Estos casos no se automatizan con XUnit porque dependen de la vista en distintos dispositivos o de herramientas externas. Se ejecutan a mano y la evidencia queda en `Pruebas/Evidencias/`.

## CP-029 Diseño adaptable (RNF-009) — Alta
1. Abrir la aplicación en Chrome y pulsar F12 → "Toggle device toolbar" (Ctrl + Shift + M).
2. Revisar Inicio, Buscar vuelos, Reservar vuelo (mapa de asientos) y Check-in en:
   - Escritorio 1920 × 1080
   - Tablet (iPad, 768 × 1024)
   - Móvil (iPhone 12 Pro, 390 × 844)
3. Verificar que el menú se pliega, los formularios y botones se pueden usar y no se pierde información (precio, asientos, estado).
4. Evidencia: `29_movil_home.png`, `29_movil_reserva.png`, `29_tablet_checkin.png`.

## CP-030 Accesibilidad básica (RNF-017) — Media
1. En el formulario de reserva y en el de pago, navegar solo con Tab / Shift + Tab / Enter.
2. Verificar que cada campo tiene etiqueta visible, el foco se ve y los mensajes de error se leen junto al campo.
3. Evidencia: `30_teclado_foco.png`, `30_mensajes_error.png`.

## CP-031 Restauración de respaldo (RNF-013) — Crítica
1. `mongodump --port 27018 --db AerolineaVIP_MongoBD --out C:\respaldo_aerolinea`
2. `mongorestore --port 27017 --db AerolineaVIP_MongoBD C:\respaldo_aerolinea\AerolineaVIP_MongoBD`
3. Abrir MongoDB Compass en `localhost:27017` y verificar las 11 colecciones y su número de documentos.
4. Evidencia: `31_mongodump.png`, `31_mongorestore.png`, `23_compass.png`.

| Caso | Resultado | Evidencia | Observación |
|---|---|---|---|
| CP-029 | (completar: Aprobado / Rechazado) | | |
| CP-030 | (completar) | | |
| CP-031 | (completar) | | |
