# Matriz de resultados XUnit — Aerolínea VIP (Grupo 03)

Ejecución: 5 de diciembre de 2026, `dotnet test` (archivo `Pruebas/Resultados/resultados.trx`).
Total 49 · Ejecutadas 46 · **Verdes 40** · **Rojas 6** · Manuales 3 (CP-029, CP-030, CP-031).

## Verdes (40)
- PU-01 a PU-08 (8)
- Políticas: DP-04 tarifas por ruta (6 casos), DP-04/05 un pasajero, DP-04/05 tres pasajeros, DP-08 reintegro (9)
- CP-001 a CP-016, CP-018, CP-019, CP-021, CP-023, CP-025, CP-026, CP-027 (23)

## Rojas (6) — se documentan, no se corrigen
| Caso | Prioridad | Resultado | Causa observada |
|---|---|---|---|
| CP-017 Compra con pago aprobado | Crítica | Rojo | Al enviar el pago por HTTP desde la prueba no se registró ninguna compra para la reserva (compra = null). Causa probable: el formulario de pago del servidor rechaza los valores enviados por la prueba (método/marca de catálogo o número de tarjeta) y vuelve a mostrar la vista sin guardar. El flujo manual sí registra el pago (evidencia 12_pago_aprobado.png). Pendiente de verificar. |
| CP-020 Check-in válido | Alta | Rojo | Depende de CP-017: sin compra PAGADA la asignación no es elegible y el check-in queda null. |
| CP-022 Consulta de comprobante | Alta | Rojo | Depende de CP-017: sin compra no hay comprobante ACAD que consultar. |
| CP-028 Solicitud repetida | Crítica | Rojo | Depende de CP-017: con el mismo envío de pago no se creó ninguna compra, por lo que no se pudo verificar la no duplicación. |
| CP-024 Gestión administrativa | Alta | Rojo | El POST de edición de pasajero como Administrador no actualizó el teléfono (sigue 0990000000). Causa probable: el formulario requiere campos que la prueba no envió y el servidor rechazó la edición. Pendiente de verificar. |
| CP-032 Trazabilidad | Alta | Rojo | **Defecto del sistema:** `Utilitarios/Filters/RegistroAuditoriaFilter.cs` es una clase vacía; no se registra actor, fecha, operación ni resultado. |

## Manuales
CP-029 Diseño adaptable, CP-030 Accesibilidad, CP-031 Restauración: ver `Casos_Manuales.md`.

## Criterio 13.8
Los casos críticos CP-017 y CP-028 están en rojo; según el criterio del enunciado, la entrega no tiene todos los críticos en verde. Se reporta el resultado real sin corregir el código.
