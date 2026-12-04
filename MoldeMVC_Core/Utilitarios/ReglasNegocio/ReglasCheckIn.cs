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
    public static class ReglasCheckIn
    {
        private const string CheckInCompletado = "COMPLETADO";
        private const string Confirmada = "CONFIRMADA";
        private const int HorasApertura = 24;
        private const int MinutosCierre = 60;

        public static DateTime AhoraEcuador()
        {
                    foreach (var zona in new[] { "America/Guayaquil", "SA Pacific Standard Time" })
                    {
                        try
                        {
                            var tz = TimeZoneInfo.FindSystemTimeZoneById(zona);
                            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
                        }
                        catch (TimeZoneNotFoundException)
                        {
                        }
                        catch (InvalidTimeZoneException)
                        {
                        }
                    }
        
                    return DateTime.Now;
                }

        public static DateTime? SalidaDelVuelo(Vuelo vuelo)
        {
                    if (vuelo.Frecuencia == null
                        || !TimeSpan.TryParse(vuelo.Frecuencia.HoraSalida,
                            CultureInfo.InvariantCulture, out var hora))
                    {
                        return null;
                    }
        
                    return DateTime.SpecifyKind(
                        vuelo.FechaOperacion.Date.Add(hora),
                        DateTimeKind.Unspecified);
                }

        public static (bool elegible, string motivo) EvaluarElegibilidad(
            Asignacion asignacion,
            Reserva? reserva,
            bool compraPagada,
            Vuelo? vuelo,
            DateTime ahora)
        {
                    if (asignacion.CheckIn?.Estado == CheckInCompletado)
                        return (false, "Check-in realizado");
        
                    if (asignacion.Estado != Confirmada)
                        return (false, "El asiento no está confirmado");
        
                    if (reserva == null || reserva.Estado != Confirmada)
                        return (false, "La reserva no está confirmada");
        
                    if (!compraPagada)
                        return (false, "La compra no registra un pago aprobado");
        
                    if (vuelo == null || vuelo.Aeronave == null
                        || (vuelo.Estado != "PROGRAMADO" && vuelo.Estado != "CONFIRMADO"))
                    {
                        return (false, "El vuelo no está habilitado para check-in");
                    }
        
                    var salida = SalidaDelVuelo(vuelo);
        
                    if (salida == null)
                        return (false, "El vuelo no tiene un horario válido");
        
                    var apertura = salida.Value.AddHours(-HorasApertura);
                    var cierre = salida.Value.AddMinutes(-MinutosCierre);
        
                    if (ahora < apertura)
                        return (false, $"Disponible desde el {apertura:dd/MM/yyyy} a las {apertura:HH:mm}");
        
                    if (ahora > cierre)
                        return (false, "El plazo de check-in ya cerró");
        
                    return (true, $"Disponible hasta las {cierre:HH:mm} del {cierre:dd/MM/yyyy}");
                }

    }
}
