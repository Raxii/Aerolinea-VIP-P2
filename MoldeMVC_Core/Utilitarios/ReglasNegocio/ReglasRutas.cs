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
    public static class ReglasRutas
    {

        public static void ValidarFrecuencias(List<FrecuenciaRuta> frecuencias, bool rutaActiva, ModelStateDictionary errores)
        {
                    if (frecuencias == null || frecuencias.Count == 0)
                    {
                        errores.AddModelError(
                            "Frecuencias",
                            "Agregue al menos un horario de operación.");
        
                        return;
                    }
        
                    for (int i = 0; i < frecuencias.Count; i++)
                    {
                        var frecuencia = frecuencias[i];
        
                        if (frecuencia.DiaSemana < 1 || frecuencia.DiaSemana > 7)
                        {
                            errores.AddModelError(
                                "Frecuencias",
                                $"El horario {i + 1} tiene un día de operación inválido.");
                        }
        
                        bool salidaValida = TimeOnly.TryParseExact(
                            frecuencia.HoraSalida,
                            "HH:mm",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out _);
        
                        bool llegadaValida = TimeOnly.TryParseExact(
                            frecuencia.HoraLlegada,
                            "HH:mm",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out _);
        
                        if (!salidaValida || !llegadaValida)
                        {
                            errores.AddModelError(
                                "Frecuencias",
                                $"Complete correctamente las horas del horario {i + 1}.");
                        }
                        else if (frecuencia.HoraSalida == frecuencia.HoraLlegada)
                        {
                            errores.AddModelError(
                                "Frecuencias",
                                $"La salida y llegada del horario {i + 1} no pueden ser iguales.");
                        }
                    }
        
                    var duplicadas = frecuencias
                        .GroupBy(x => new
                        {
                            x.DiaSemana,
                            Hora = (x.HoraSalida ?? "").Trim()
                        })
                        .Any(g => g.Count() > 1);
        
                    if (duplicadas)
                    {
                        errores.AddModelError(
                            "Frecuencias",
                            "No puede registrar dos horarios con el mismo día y hora de salida.");
                    }
        
                    if (rutaActiva && !frecuencias.Any(x => x.Activa))
                    {
                        errores.AddModelError(
                            "Frecuencias",
                            "Una ruta activa debe tener al menos un horario activo.");
                    }
                }

    }
}
