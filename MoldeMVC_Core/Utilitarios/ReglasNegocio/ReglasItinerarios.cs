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
    public static class ReglasItinerarios
    {

        public static bool ObtenerIntervalo(
            Vuelo vuelo,
            out DateTime salida,
            out DateTime llegada)
        {
            salida = DateTime.MinValue;
            llegada = DateTime.MinValue;

            if (vuelo.Frecuencia == null
                || !TimeSpan.TryParse(vuelo.Frecuencia.HoraSalida,
                    CultureInfo.InvariantCulture, out var horaSalida)
                || !TimeSpan.TryParse(vuelo.Frecuencia.HoraLlegada,
                    CultureInfo.InvariantCulture, out var horaLlegada))
            {
                return false;
            }

            salida = vuelo.FechaOperacion.Date.Add(horaSalida);
            llegada = vuelo.FechaOperacion.Date.Add(horaLlegada);

            // Llegada después de medianoche.
            if (llegada <= salida)
                llegada = llegada.AddDays(1);

            return true;
        }

        // DP-09/10: itinerario especial de Galápagos: se valida como unidad de cuatro tramos.
        public static bool ValidarGalapagos(List<Vuelo> vuelos, out string motivo)
        {
            motivo = string.Empty;
            if (!vuelos.Any(v => v.Ruta?.Origen?.CodigoIATA == "GPS" ||
                                 v.Ruta?.Destino?.CodigoIATA == "GPS")) return true;
            string[] aeropuertos = { "UIO", "GYE", "GPS", "GYE", "UIO" };
            string[] salida = { "09:00", "11:00", "15:00", "18:00" };
            string[] llegada = { "10:00", "13:00", "17:00", "19:00" };
            if (vuelos.Count != 4 || vuelos.Any(v => v.FechaOperacion.DayOfWeek != DayOfWeek.Sunday)
                || vuelos.Select(v => v.FechaOperacion.Date).Distinct().Count() != 1)
            {
                motivo = "Galápagos exige cuatro tramos en el mismo domingo.";
                return false;
            }
            for (int i = 0; i < 4; i++)
            {
                var v = vuelos[i];
                if (v.Ruta?.Origen?.CodigoIATA != aeropuertos[i]
                    || v.Ruta?.Destino?.CodigoIATA != aeropuertos[i + 1]
                    || !TimeSpan.TryParse(v.Frecuencia?.HoraSalida, out var hs)
                    || !TimeSpan.TryParse(v.Frecuencia?.HoraLlegada, out var hl)
                    || !TimeSpan.TryParse(salida[i], out var esperadoSalida)
                    || !TimeSpan.TryParse(llegada[i], out var esperadoLlegada)
                    || hs != esperadoSalida || hl != esperadoLlegada)
                {
                    motivo = "El itinerario de Galápagos debe respetar UIO–GYE–GPS–GYE–UIO y sus horarios dominicales.";
                    return false;
                }
            }
            return true;
        }

        public static string GenerarNombre(List<Vuelo> vuelos)
        {
            var ciudades = new List<string> { vuelos[0].Ruta.Origen.Localidad };
            ciudades.AddRange(vuelos.Select(v => v.Ruta.Destino.Localidad));

            return string.Join(" – ", ciudades)
                + " · " + vuelos[0].FechaOperacion.ToString("dd/MM/yyyy");
        }

    }
}
