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
    public static class ReglasAeronaves
    {

        public static void ValidarAeronave(Aeronave modelo, ModelStateDictionary errores)
        {
                    modelo.Matricula =
                        (modelo.Matricula ?? "").Trim().ToUpperInvariant();
        
                    modelo.Estado =
                        (modelo.Estado ?? "").Trim();
        
                    if (string.IsNullOrWhiteSpace(modelo.Matricula))
                    {
                        errores.AddModelError(
                            nameof(Aeronave.Matricula),
                            "Ingrese la matrícula de la aeronave.");
                    }
        
                    if (string.IsNullOrWhiteSpace(modelo.Estado))
                    {
                        errores.AddModelError(
                            nameof(Aeronave.Estado),
                            "Ingrese el estado de la aeronave.");
                    }
        
                    if (modelo.IdSql <= 0)
                    {
                        errores.AddModelError(
                            nameof(Aeronave.IdSql),
                            "El ID SQL debe ser mayor que cero.");
                    }
                }

    }
}
