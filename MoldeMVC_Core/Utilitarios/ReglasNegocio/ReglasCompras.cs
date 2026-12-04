using System;
using System.Collections.Generic;
using System.Linq;
using MoldeMVC_Core.Models;

namespace MoldeMVC_Core.Utilitarios.ReglasNegocio
{
    /// <summary>Numeración de subdocumentos existentes en compras; no crea colecciones.</summary>
    public static class ReglasCompras
    {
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
