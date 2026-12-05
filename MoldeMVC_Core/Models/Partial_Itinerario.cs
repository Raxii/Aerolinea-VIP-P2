using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace MoldeMVC_Core.Models
{
    [ModelMetadataType(typeof(ItinerarioMetadata))]
    public partial class Itinerario
    {
        // Tramos en el orden del recorrido (se calcula, no se almacena).
        public List<TramoItinerario> ObtenerTramosOrdenados()
        {
            return (Tramos ?? new List<TramoItinerario>())
                .OrderBy(t => t.Orden)
                .ToList();
        }
    }

    // DataAnnotations para la misma entidad, sin ViewModels.
    public partial class ItinerarioMetadata
    {
        [Display(Name = "Código de registro")]
        public int IdSql { get; set; }

        [Display(Name = "Referencia")]
        public string Referencia { get; set; } = string.Empty;

        [Required(ErrorMessage = "El nombre del itinerario es obligatorio.")]
        [StringLength(150, ErrorMessage = "El nombre no puede superar los 150 caracteres.")]
        [Display(Name = "Nombre del itinerario")]
        public string Nombre { get; set; } = string.Empty;

        [Display(Name = "Estado")]
        public string Estado { get; set; } = string.Empty;

        [Display(Name = "Tramos")]
        public List<TramoItinerario> Tramos { get; set; } = new();

    }
}
