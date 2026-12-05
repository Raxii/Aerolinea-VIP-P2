using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace MoldeMVC_Core.Models
{
    [ModelMetadataType(typeof(ReservaMetadata))]
    public partial class Reserva
    {
        // Reglas de negocio adicionales de esta entidad pueden ir aquí.
    }

    // DataAnnotations para la misma entidad, sin ViewModels.
    public partial class ReservaMetadata
    {
        [Display(Name = "Código de registro")]
        public int IdSql { get; set; }

        [StringLength(80, ErrorMessage = "El código de reserva no puede superar los 80 caracteres.")]
        [Display(Name = "Código de reserva")]
        public string? CodigoReserva { get; set; }

        [Display(Name = "Usuario")]
        public string UsuarioId { get; set; } = string.Empty;

        [Display(Name = "Fecha de creación")]
        public DateTime FechaCreacion { get; set; }

        [Display(Name = "Fecha de expiración")]
        public DateTime? FechaExpiracion { get; set; }

        [StringLength(40, ErrorMessage = "El estado no puede superar los 40 caracteres.")]
        [Display(Name = "Estado")]
        public string Estado { get; set; } = string.Empty;

    }
}
