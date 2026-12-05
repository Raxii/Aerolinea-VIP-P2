using System;
using System.Collections.Generic;
using System.Linq;
using MoldeMVC_Core.Models;

namespace MoldeMVC_Core.Utilitarios.ReglasNegocio
{
    /// <summary>Numeración de subdocumentos existentes en compras; no crea colecciones.</summary>
    public static class ReglasCompras
    {
        // DP-04/05: importes académicos, sin IVA ni transacciones reales.
        public static double TarifaAcademica(string? origen, string? destino, double tarifaCatalogo)
        {
            origen = (origen ?? "").Trim().ToUpperInvariant();
            destino = (destino ?? "").Trim().ToUpperInvariant();
            if ((origen == "GYE" && destino == "GPS") || (origen == "GPS" && destino == "GYE"))
                return 650;
            if ((origen == "UIO" && (destino == "GYE" || destino == "MEC")) ||
                (destino == "UIO" && (origen == "GYE" || origen == "MEC")))
                return 450;
            return tarifaCatalogo;
        }

        public static (double Subtotal, double Descuento, double Cargo, double Total)
            CalcularImportes(IEnumerable<Asignacion> asignaciones)
        {
            var registros = asignaciones.ToList();
            double subtotal = Math.Round(registros.Sum(x => x.ImporteTramo), 2);
            int pasajeros = registros.Select(x => x.PasajeroId).Distinct().Count();
            double descuento = Math.Round(pasajeros >= 3 ? subtotal * 0.05 : 0, 2);
            double cargo = Math.Round((subtotal - descuento) * 0.15, 2);
            return (subtotal, descuento, cargo, Math.Round(subtotal - descuento + cargo, 2));
        }

        public static double ReintegroSimulado(double importePagado, DateTime salidaLocal,
            DateTime ahoraLocal)
        {
            if (salidaLocal <= ahoraLocal)
                return 0;
            return Math.Round((salidaLocal - ahoraLocal).TotalHours >= 24
                ? importePagado * 0.90 : 0, 2);
        }

        public static int SiguienteIdPago(IEnumerable<Compra> compras) =>
            compras.SelectMany(c => c.Pagos ?? new List<PagoCompra>())
                .Select(p => p.IdSql)
                .DefaultIfEmpty(0)
                .Max() + 1;

        public static int SiguienteIdComprobante(IEnumerable<Compra> compras) =>
            compras.SelectMany(c => c.Comprobantes ?? new List<ComprobanteCompra>())
                .Select(c => c.IdSql)
                .DefaultIfEmpty(0)
                .Max() + 1;

        public static int SiguienteNumero(IEnumerable<Compra> compras, string prefijo)
        {
            int maximo = 0;
            foreach (var comprobante in compras.SelectMany(c => c.Comprobantes ?? new List<ComprobanteCompra>()))
            {
                if (comprobante.Numero != null
                    && comprobante.Numero.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(comprobante.Numero[prefijo.Length..], out var numero)
                    && numero > maximo)
                {
                    maximo = numero;
                }
            }
            return maximo + 1;
        }
    }
}
