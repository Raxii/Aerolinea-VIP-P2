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
    public static class ReglasVuelos
    {

        public static bool IntentarSepararRutaFrecuencia(
            string? valor,
            out ObjectId rutaId,
            out int frecuenciaId)
        {
                    rutaId = ObjectId.Empty;
                    frecuenciaId = 0;
        
                    if (string.IsNullOrWhiteSpace(valor))
                        return false;
        
                    var partes = valor.Split('|');
        
                    return partes.Length == 2
                        && ObjectId.TryParse(partes[0], out rutaId)
                        && int.TryParse(partes[1], out frecuenciaId)
                        && frecuenciaId > 0;
                }

        public static bool ObtenerIntervalo(
            DateTime fecha,
            string? horaSalida,
            string? horaLlegada,
            out DateTime inicio,
            out DateTime fin)
        {
                    inicio = DateTime.MinValue;
                    fin = DateTime.MinValue;
        
                    if (!TimeSpan.TryParse(
                            horaSalida, CultureInfo.InvariantCulture, out var salida)
                        || !TimeSpan.TryParse(
                            horaLlegada, CultureInfo.InvariantCulture, out var llegada))
                    {
                        return false;
                    }
        
                    inicio = fecha.Date.Add(salida);
                    fin = fecha.Date.Add(llegada);
        
                    // Permite horarios cuya llegada ocurre después de medianoche.
                    if (fin <= inicio)
                        fin = fin.AddDays(1);
        
                    return true;
                }

        public static void ValidarVuelo(Vuelo modelo, IEnumerable<string> estadosPermitidos, ModelStateDictionary errores)
        {
                    if (modelo.FechaOperacion == DateTime.MinValue)
                    {
                        errores.AddModelError(
                            nameof(modelo.FechaOperacion),
                            "Ingrese una fecha de operación válida.");
                    }
        
                    if (string.IsNullOrWhiteSpace(modelo.Estado))
                    {
                        errores.AddModelError(
                            nameof(modelo.Estado),
                            "Seleccione un estado para el vuelo.");
                    }
        
                    
        
                    if (!estadosPermitidos.Contains(
                        modelo.Estado ?? string.Empty,
                        StringComparer.OrdinalIgnoreCase))
                    {
                        errores.AddModelError(
                            nameof(modelo.Estado),
                            "El estado seleccionado no es válido.");
                    }
        
                    if (modelo.Ruta == null || modelo.Ruta.RutaId == ObjectId.Empty)
                    {
                        errores.AddModelError(
                            "rutaFrecuencia",
                            "Seleccione una ruta.");
                    }
        
                    if (modelo.Frecuencia == null || modelo.Frecuencia.IdSql <= 0)
                    {
                        errores.AddModelError(
                            "rutaFrecuencia",
                            "Seleccione una frecuencia.");
                    }
                }

    }
}
