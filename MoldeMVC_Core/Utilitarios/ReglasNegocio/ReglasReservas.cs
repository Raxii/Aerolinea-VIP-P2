using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using MongoDB.Bson;
using MoldeMVC_Core.Models;

namespace MoldeMVC_Core.Utilitarios.ReglasNegocio
{
    // Reglas extraídas de controladores existentes, sin cambiar modelos ni BSON.
    public static class ReglasReservas
    {

        public static DateTime AhoraEcuador()
        {
                    foreach (var zona in new[] { "America/Guayaquil", "SA Pacific Standard Time" })
                    {
                        try
                        {
                            var zonaHoraria = TimeZoneInfo.FindSystemTimeZoneById(zona);
                            return DateTime.SpecifyKind(
                                TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zonaHoraria),
                                DateTimeKind.Unspecified);
                        }
                        catch (TimeZoneNotFoundException) { }
                        catch (InvalidTimeZoneException) { }
                    }
        
                    return DateTime.SpecifyKind(DateTime.UtcNow.AddHours(-5), DateTimeKind.Unspecified);
                }

        public static DateTime? ObtenerSalidaLocal(Vuelo vuelo)
        {
                    if (vuelo.FechaOperacion == DateTime.MinValue ||
                        !TimeSpan.TryParse(vuelo.Frecuencia?.HoraSalida, CultureInfo.InvariantCulture, out var horaSalida))
                        return null;
        
                    return DateTime.SpecifyKind(
                        vuelo.FechaOperacion.Date.Add(horaSalida),
                        DateTimeKind.Unspecified);
                }

        public static bool VueloAdmiteReservas(Vuelo vuelo, DateTime? ahora = null)
        {
                    if (!string.Equals(vuelo.Estado, "PROGRAMADO", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(vuelo.Estado, "CONFIRMADO", StringComparison.OrdinalIgnoreCase))
                        return false;
        
                    var salida = ObtenerSalidaLocal(vuelo);
                    return salida.HasValue && salida.Value > (ahora ?? AhoraEcuador());
                }

        public static bool AeronaveEstaOperativa(Aeronave aeronave)
        {
                    // ACTIVA es el estado usado por el CRUD actual. DISPONIBLE se admite
                    // también por compatibilidad con documentos existentes de versiones previas.
                    return string.Equals(aeronave.Estado, "ACTIVA", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(aeronave.Estado, "DISPONIBLE", StringComparison.OrdinalIgnoreCase);
                }

        public static bool AeronaveAdmiteReservas(Vuelo vuelo, Aeronave aeronave)
        {
                    if (!AeronaveEstaOperativa(aeronave))
                        return false;
        
                    if (!aeronave.DistribucionAsientosValida())
                        return false;
        
                    int capacidadVuelo = vuelo.Aeronave?.CapacidadAsientos ?? 0;
                    if (capacidadVuelo <= 0)
                        capacidadVuelo = aeronave.Modelo.CapacidadAsientos;
        
                    return capacidadVuelo > 0 &&
                           capacidadVuelo <= 7 &&
                           aeronave.Modelo.CapacidadAsientos == capacidadVuelo &&
                           aeronave.Asientos.Count == capacidadVuelo &&
                           aeronave.Asientos.All(a =>
                               string.Equals(a.Lado, "I", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(a.Lado, "D", StringComparison.OrdinalIgnoreCase));
                }

        public static string HoraCorta(string? hora)
        {
                    if (string.IsNullOrWhiteSpace(hora))
                        return "--:--";
        
                    return hora.Length >= 5 ? hora[..5] : hora;
                }

    }
}
