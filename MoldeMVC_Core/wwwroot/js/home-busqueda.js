(() => {
    "use strict";

    document.addEventListener("DOMContentLoaded", () => {
        const form = document.getElementById("form-buscar-vuelos");
        if (!form) return;

        const origen = document.getElementById("origen");
        const destino = document.getElementById("destino");
        const fecha = document.getElementById("fecha");
        const pasajeros = document.getElementById("cantidadPasajeros");
        const vuelo = document.getElementById("vueloId");
        const boton = document.getElementById("boton-reservar");
        const mensaje = document.getElementById("buscador-mensaje");
        const proximas = document.getElementById("proximas-fechas");

        // Rutas activas ("UIO-GYE") y vuelos reservables enviados por el servidor.
        const rutas = new Set((form.dataset.rutas || "").split(",").filter(Boolean));
        let vuelos = [];
        try {
            vuelos = JSON.parse(form.dataset.vuelos || "[]");
        } catch {
            vuelos = [];
        }

        const formatoFecha = valor => {
            const [anio, mes, dia] = valor.split("-");
            return `${dia}/${mes}/${anio}`;
        };

        const dinero = valor => Number(valor).toLocaleString("es-EC", {
            minimumFractionDigits: 2,
            maximumFractionDigits: 2
        });

        function cantidad() {
            const valor = Number.parseInt(pasajeros.value, 10);
            return Number.isFinite(valor) ? Math.min(7, Math.max(1, valor)) : 1;
        }

        // Solo se habilitan destinos con ruta desde el origen (y distintos del origen).
        function actualizarDestinos() {
            Array.from(destino.options).forEach(opcion => {
                if (!opcion.value) return;
                opcion.disabled = !!origen.value
                    && (opcion.value === origen.value || !rutas.has(`${origen.value}-${opcion.value}`));
            });

            if (destino.selectedOptions[0]?.disabled) destino.value = "";
        }

        function mostrarMensaje(texto, tipo = "info") {
            mensaje.textContent = texto;
            mensaje.dataset.tipo = tipo;
        }

        // Llena la lista de horarios con los vuelos de la ruta y fecha elegidas.
        function actualizarHorarios() {
            vuelo.innerHTML = "";
            proximas.innerHTML = "";
            mostrarMensaje("");

            if (!origen.value || !destino.value || !fecha.value) {
                vuelo.add(new Option("Selecciona origen, destino y fecha", ""));
                vuelo.disabled = true;
                boton.disabled = true;
                return;
            }

            const deLaRuta = vuelos.filter(v => v.origen === origen.value && v.destino === destino.value);
            const delDia = deLaRuta.filter(v => v.fecha === fecha.value);

            if (delDia.length === 0) {
                vuelo.add(new Option("No hay vuelos en esta fecha", ""));
                vuelo.disabled = true;
                boton.disabled = true;

                const siguientes = [...new Set(deLaRuta
                    .filter(v => v.fecha > fecha.value)
                    .map(v => v.fecha))].slice(0, 5);

                if (siguientes.length > 0) {
                    mostrarMensaje("No hay vuelos ese día. Próximas fechas disponibles:", "aviso");
                    siguientes.forEach(dia => {
                        const chip = document.createElement("button");
                        chip.type = "button";
                        chip.className = "av-btn-light";
                        chip.textContent = formatoFecha(dia);
                        chip.addEventListener("click", () => {
                            fecha.value = dia;
                            actualizarHorarios();
                        });
                        proximas.appendChild(chip);
                    });
                } else if (origen.value === "UIO" && destino.value === "GPS") {
                    mostrarMensaje("Galápagos se opera con escala en Guayaquil: reserva UIO → GYE y luego GYE → GPS.", "aviso");
                } else {
                    mostrarMensaje("No hay vuelos programados en esta ruta por ahora.", "aviso");
                }
                return;
            }

            vuelo.add(new Option("Selecciona un horario", ""));

            delDia
                .sort((a, b) => a.salida.localeCompare(b.salida))
                .forEach(v => {
                    const alcanza = v.disponibles >= cantidad();
                    const texto = `${v.salida} – ${v.llegada} · ${v.aeronave} · ` +
                        `${v.disponibles} asiento(s) libre(s) · $ ${dinero(v.tarifa)} por pasajero` +
                        (alcanza ? "" : " · sin cupo suficiente");
                    const opcion = new Option(texto, v.id);
                    opcion.disabled = !alcanza;
                    vuelo.add(opcion);
                });

            vuelo.disabled = false;

            const conCupo = delDia.filter(v => v.disponibles >= cantidad());
            if (conCupo.length === 1) vuelo.value = conCupo[0].id;

            if (conCupo.length === 0) {
                mostrarMensaje(`Ningún vuelo de ese día tiene ${cantidad()} asiento(s) libre(s).`, "aviso");
            }

            actualizarBoton();
        }

        function actualizarBoton() {
            const seleccionado = vuelos.find(v => v.id === vuelo.value);
            boton.disabled = !seleccionado;

            if (seleccionado) {
                mostrarMensaje(
                    `Total estimado para ${cantidad()} pasajero(s): $ ${dinero(seleccionado.tarifa * cantidad())}. ` +
                    "Elegirás los asientos y los pasajeros en el siguiente paso.");
            }
        }

        origen.addEventListener("change", () => {
            actualizarDestinos();
            actualizarHorarios();
        });
        destino.addEventListener("change", actualizarHorarios);
        fecha.addEventListener("change", actualizarHorarios);
        pasajeros.addEventListener("change", actualizarHorarios);
        vuelo.addEventListener("change", actualizarBoton);

        // Validación del Parcial 1: origen y destino diferentes.
        form.addEventListener("submit", event => {
            if (origen.value && origen.value === destino.value) {
                event.preventDefault();
                mostrarMensaje("El aeropuerto de origen y destino deben ser diferentes.", "error");
                return;
            }

            if (!vuelo.value) {
                event.preventDefault();
                mostrarMensaje("Selecciona un horario disponible.", "error");
                return;
            }

            pasajeros.value = String(cantidad());
        });

        actualizarDestinos();
        actualizarHorarios();
    });
})();
