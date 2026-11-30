using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;

namespace MoldeMVC_Core.Models
{
    [ModelMetadataType(typeof(DatosEmisorMetadata))]
    public partial class DatosEmisor
    {
        // IdSql se conserva internamente y no se captura desde los formularios.
    }

    public partial class DatosEmisorMetadata
    {
        [Display(Name = "Código interno")]
        public int IdSql { get; set; }

        [Required(ErrorMessage = "El nombre comercial es obligatorio.")]
        [StringLength(150, ErrorMessage = "El nombre comercial no puede superar 150 caracteres.")]
        [Display(Name = "Nombre comercial")]
        public string NombreComercial { get; set; } = string.Empty;

        [Required(ErrorMessage = "La identificación es obligatoria.")]
        [StringLength(20, ErrorMessage = "La identificación no puede superar 20 caracteres.")]
        [Display(Name = "Identificación tributaria")]
        public string Identificacion { get; set; } = string.Empty;

        [Required(ErrorMessage = "La dirección es obligatoria.")]
        [StringLength(250, ErrorMessage = "La dirección no puede superar 250 caracteres.")]
        [Display(Name = "Dirección")]
        public string Direccion { get; set; } = string.Empty;

        [StringLength(30, ErrorMessage = "El teléfono no puede superar 30 caracteres.")]
        [Display(Name = "Teléfono")]
        public string? Telefono { get; set; }

        [EmailAddress(ErrorMessage = "Ingrese un correo válido.")]
        [StringLength(150, ErrorMessage = "El correo no puede superar 150 caracteres.")]
        [Display(Name = "Correo electrónico")]
        public string? Correo { get; set; }

        [Required(ErrorMessage = "La leyenda del comprobante es obligatoria.")]
        [StringLength(300, ErrorMessage = "La leyenda no puede superar 300 caracteres.")]
        [Display(Name = "Leyenda del comprobante")]
        public string LeyendaComprobante { get; set; } = string.Empty;
    }
}
