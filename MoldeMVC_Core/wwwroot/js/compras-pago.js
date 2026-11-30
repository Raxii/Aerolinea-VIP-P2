(() => {
    "use strict";

    document.addEventListener("DOMContentLoaded", () => {
        const form = document.getElementById("form-pago");
        if (!form) return;

        const marca = document.getElementById("MarcaTarjeta");
        const numero = document.getElementById("numeroTarjeta");
        const ayuda = document.getElementById("ayuda-tarjeta");
        const boton = document.getElementById("boton-pagar");

        if (!marca || !numero) return;

        function longitudMarca() {
            const opcion = marca.options[marca.selectedIndex];
            return Number.parseInt(opcion?.dataset.longitud || "0", 10);
        }

        function actualizarAyuda() {
            const longitud = longitudMarca();
            const digitos = numero.value.replace(/\D/g, "").length;

            ayuda.textContent = longitud > 0
                ? `Ingresa ${longitud} dígitos (${digitos}/${longitud}). Usa una tarjeta terminada en 0000 para simular un rechazo.`
                : "Selecciona la marca para ver la cantidad de dígitos.";
        }

        // Solo dígitos, agrupados de 4 en 4 para facilitar la lectura.
        numero.addEventListener("input", () => {
            const longitud = longitudMarca() || 19;
            const digitos = numero.value.replace(/\D/g, "").slice(0, longitud);
            numero.value = digitos.replace(/(\d{4})(?=\d)/g, "$1 ");
            actualizarAyuda();
        });

        marca.addEventListener("change", () => {
            numero.dispatchEvent(new Event("input"));
        });

        // Evita enviar dos veces el mismo pago con doble clic.
        form.addEventListener("submit", event => {
            const longitud = longitudMarca();
            const digitos = numero.value.replace(/\D/g, "").length;

            if (longitud > 0 && digitos !== longitud) {
                event.preventDefault();
                ayuda.textContent = `La tarjeta debe tener ${longitud} dígitos.`;
                numero.focus();
                return;
            }

            if (boton) {
                boton.disabled = true;
                boton.textContent = "Procesando pago...";
            }
        });

        actualizarAyuda();
    });
})();
