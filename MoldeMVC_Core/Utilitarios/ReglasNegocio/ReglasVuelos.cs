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

        // DP-03: no solapar vuelos, dejar 60 minutos de preparación y
        // conservar la ubicación física de la aeronave entre operaciones.
        public static bool ConflictoOperacional(Vuelo nuevo, Vuelo existente,
            out string motivo)
        {
            motivo = string.Empty;
            if (!ObtenerIntervalo(nuevo.FechaOperacion, nuevo.Frecuencia?.HoraSalida,
                    nuevo.Frecuencia?.HoraLlegada, out var inicioNuevo, out var finNuevo)
                || !ObtenerIntervalo(existente.FechaOperacion,
                    existente.Frecuencia?.HoraSalida, existente.Frecuencia?.HoraLlegada,
                    out var inicioPrevio, out var finPrevio))
                return false;

            var separacion = TimeSpan.FromMinutes(60);
            if (inicioNuevo < finPrevio && inicioPrevio < finNuevo)
            {
                motivo = "La aeronave tiene vuelos superpuestos.";
                return true;
            }
            if (finPrevio <= inicioNuevo)
            {
                if (inicioNuevo - finPrevio < separacion)
                    motivo = "Se requieren al menos 60 minutos de preparación entre vuelos.";
                else if (existente.Ruta?.Destino?.AeropuertoId != nuevo.Ruta?.Origen?.AeropuertoId)
                    motivo = "La aeronave debe despegar del aeropuerto donde aterrizó previamente.";
            }
            else if (finNuevo <= inicioPrevio)
            {
                if (inicioPrevio - finNuevo < separacion)
                    motivo = "Se requieren al menos 60 minutos de preparación entre vuelos.";
                else if (nuevo.Ruta?.Destino?.AeropuertoId != existente.Ruta?.Origen?.AeropuertoId)
                    motivo = "La aeronave debe llegar al aeropuerto del siguiente vuelo.";
            }
            return motivo.Length > 0;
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
