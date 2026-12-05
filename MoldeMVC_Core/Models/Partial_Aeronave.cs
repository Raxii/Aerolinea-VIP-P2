using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace MoldeMVC_Core.Models
{
    [ModelMetadataType(typeof(AeronaveMetadata))]
    public partial class Aeronave
    {
        // Regla de negocio: el plano debe coincidir con la capacidad.

        public bool DistribucionAsientosValida()
        {
            if (Modelo == null || Asientos == null)
                return false;

            // Capacidad máxima del modelo
            if (Modelo.CapacidadAsientos < 1 ||
                Modelo.CapacidadAsientos > 7)
                return false;

            // Máximo 7 asientos
            if (Asientos.Count > 7 ||
                Asientos.Count > Modelo.CapacidadAsientos)
                return false;

            // Validar información de cada asiento
            if (Asientos.Any(a =>
                a == null ||
                a.NumeroAsiento < 1 ||
                a.NumeroAsiento > 7 ||
                a.Fila < 1 ||
                a.Fila > 4 ||
                string.IsNullOrWhiteSpace(a.Codigo) ||
                string.IsNullOrWhiteSpace(a.Lado) ||
                string.IsNullOrWhiteSpace(a.Ubicacion)))
                return false;

            // DP-11: plano específico Phenom 300E: no existe 1I.
            // Aceptar solo los siete códigos académicos previstos para una cabina de siete plazas.
            if (Modelo.CapacidadAsientos == 7)
            {
                string[] codigos = { "1D", "2D", "2I", "3D", "3I", "4D", "4I" };
                if (Asientos.Count != 7 ||
                    !Asientos.Select(a => a.Codigo.Trim().ToUpperInvariant())
                        .OrderBy(c => c).SequenceEqual(codigos.OrderBy(c => c)))
                    return false;
            }


            if (Asientos.Select(a => a.NumeroAsiento)
                .Distinct().Count() != Asientos.Count)
                return false;

            // No permitir códigos repetidos
            if (Asientos.Select(a =>
                a.Codigo.Trim().ToUpperInvariant())
                .Distinct().Count() != Asientos.Count)
                return false;

            return true;
        }

    }

    // DataAnnotations para la misma entidad, sin ViewModels.
    public partial class AeronaveMetadata
    {
        [Range(1, int.MaxValue, ErrorMessage = "El ID SQL debe ser mayor que cero.")]
        [Display(Name = "Código de registro")]
        public int IdSql { get; set; }

        [Required(ErrorMessage = "Ingrese la matrícula.")]
        [StringLength(30, ErrorMessage = "La matrícula no puede superar los 30 caracteres.")]
        [Display(Name = "Matrícula")]
        public string Matricula { get; set; } = string.Empty;

        [Required(ErrorMessage = "Ingrese el estado.")]
        [StringLength(30, ErrorMessage = "El estado no puede superar los 30 caracteres.")]
        [Display(Name = "Estado")]
        public string Estado { get; set; } = string.Empty;

        [Display(Name = "Modelo de aeronave")]
        public ModeloAeronave Modelo { get; set; } = new();

        [Display(Name = "Asientos")]
        public List<AsientoAeronave> Asientos { get; set; } = new();

    }
}
