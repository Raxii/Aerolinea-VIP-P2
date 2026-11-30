using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;

namespace MoldeMVC_Core.Models
{
    [ModelMetadataType(typeof(CatalogoMetadata))]
    public partial class Catalogo
    {
        // Las reglas de negocio de Catalogo se implementan en su controlador.
    }

    public partial class CatalogoMetadata
    {
        [Required(ErrorMessage = "El tipo es obligatorio.")]
        [StringLength(60, ErrorMessage = "El tipo no puede superar 60 caracteres.")]
        [Display(Name = "Tipo de catálogo")]
        public string Tipo { get; set; } = string.Empty;

        [Required(ErrorMessage = "El código es obligatorio.")]
        [StringLength(60, ErrorMessage = "El código no puede superar 60 caracteres.")]
        [Display(Name = "Código")]
        public string Codigo { get; set; } = string.Empty;

        [Required(ErrorMessage = "La descripción es obligatoria.")]
        [StringLength(200, ErrorMessage = "La descripción no puede superar 200 caracteres.")]
        [Display(Name = "Descripción")]
        public string Descripcion { get; set; } = string.Empty;

        [Display(Name = "Ocupa inventario")]
        public bool? OcupaInventario { get; set; }

        [StringLength(50)]
        [Display(Name = "Estado visual")]
        public string? EstadoVisual { get; set; }

        [Display(Name = "Activo")]
        public bool? Activo { get; set; }

        [Display(Name = "Activa")]
        public bool? Activa { get; set; }

        [Range(0, 100, ErrorMessage = "La longitud debe estar entre 0 y 100.")]
        [Display(Name = "Longitud del número")]
        public double? LongitudNumero { get; set; }

        [Range(0, 100, ErrorMessage = "La longitud debe estar entre 0 y 100.")]
        [Display(Name = "Longitud del código de seguridad")]
        public double? LongitudCodigoSeguridad { get; set; }

        [StringLength(100)]
        [Display(Name = "Prefijos de referencia")]
        public string? PrefijosReferencia { get; set; }

        [StringLength(300)]
        [Display(Name = "Ruta del logo")]
        public string? RutaLogo { get; set; }
    }
}
