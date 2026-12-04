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

        public static string GenerarNombre(List<Vuelo> vuelos)
        {
                    var ciudades = new List<string> { vuelos[0].Ruta.Origen.Localidad };
                    ciudades.AddRange(vuelos.Select(v => v.Ruta.Destino.Localidad));
        
                    return string.Join(" – ", ciudades)
                        + " · " + vuelos[0].FechaOperacion.ToString("dd/MM/yyyy");
                }

    }
}
