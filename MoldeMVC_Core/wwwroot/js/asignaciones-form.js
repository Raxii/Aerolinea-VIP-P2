(() => {
    "use strict";

    document.addEventListener("DOMContentLoaded", () => {
        const form = document.getElementById("form-asignacion");
        if (!form) return;

        const vueloSelect = document.getElementById("vueloId");
        const seatInput = document.getElementById("NumeroAsiento");
        const seatMap = document.getElementById("seat-map");
        const mapMessage = document.getElementById("seat-map-message");
        const seatStatus = document.getElementById("seat-selection-status");

        // Reutiliza el endpoint de Reservas que devuelve los asientos del vuelo.
        const mapaUrl = form.dataset.mapaUrl;
        const vueloActual = form.dataset.vueloActual || "";
        const asientoActual = Number.parseInt(form.dataset.asientoActual || "0", 10);

        if (!vueloSelect || !seatInput || !seatMap || !mapaUrl) return;

        function showMessage(text) {
            seatMap.hidden = true;
            seatMap.innerHTML = "";
            seatStatus.hidden = true;
            mapMessage.hidden = false;
            mapMessage.textContent = text;
        }

        function updateStatus(seat) {
            seatStatus.hidden = false;
            seatStatus.textContent = seat
                ? `Asiento seleccionado: ${seat.codigo} · ${seat.ubicacion}`
                : "Selecciona un asiento disponible.";
        }

        function seatClass(estado, seleccionado) {
            if (seleccionado) return "seat-selected";
            if (estado === "OCUPADO") return "seat-occupied";
            if (estado === "RESERVADO") return "seat-reserved";
            return "seat-available";
        }

        function seatLabel(estado, seleccionado) {
            if (seleccionado) return "Elegido";
            if (estado === "OCUPADO") return "Ocupado";
            if (estado === "RESERVADO") return "Reservado";
            return "Libre";
        }

        function render(data) {
            const asientos = Array.isArray(data?.asientos) ? data.asientos : [];
            const vueloId = vueloSelect.value;
            const selected = Number.parseInt(seatInput.value || "0", 10);

            if (asientos.length === 0) {
                showMessage("Este vuelo no tiene asientos configurados.");
                return;
            }

            // Al editar, el asiento propio aparece como reservado; se permite conservarlo.
            const esPropio = numero => vueloId === vueloActual && numero === asientoActual;

            const filas = [...new Set(asientos.map(a => a.fila))].sort((a, b) => a - b);
            seatMap.innerHTML = "";

            const nose = document.createElement("div");
            nose.className = "aircraft-nose";
            nose.textContent = "CABINA";
            seatMap.appendChild(nose);

            filas.forEach(fila => {
                const row = document.createElement("div");
                row.className = "seat-row";

                const left = document.createElement("div");
                left.className = "seat-side left";
                const aisle = document.createElement("div");
                aisle.className = "seat-aisle";
                aisle.textContent = "PASILLO";
                const right = document.createElement("div");
                right.className = "seat-side right";

                asientos.filter(a => a.fila === fila).forEach(asiento => {
                    const disponible = asiento.estado === "DISPONIBLE" || esPropio(asiento.numeroAsiento);
                    const seleccionado = selected === asiento.numeroAsiento && disponible;

                    const button = document.createElement("button");
                    button.type = "button";
                    button.className = `seat-button ${seatClass(asiento.estado, seleccionado)}`;
                    button.disabled = !disponible;
                    button.title = asiento.ubicacion || "";
                    button.innerHTML =
                        `<span class="seat-symbol">💺</span>` +
                        `<span class="seat-code"></span>` +
                        `<span class="seat-state"></span>`;
                    button.querySelector(".seat-code").textContent = asiento.codigo;
                    button.querySelector(".seat-state").textContent = seatLabel(asiento.estado, seleccionado);

                    button.addEventListener("click", () => {
                        seatInput.value = String(asiento.numeroAsiento);
                        render(data);
                    });

                    (asiento.lado === "I" ? left : right).appendChild(button);
                });

                row.append(left, aisle, right);
                seatMap.appendChild(row);
            });

            const tail = document.createElement("div");
            tail.className = "seat-map-tail";
            seatMap.appendChild(tail);

            mapMessage.hidden = true;
            seatMap.hidden = false;

            const actual = asientos.find(a => a.numeroAsiento === selected
                && (a.estado === "DISPONIBLE" || esPropio(a.numeroAsiento)));

            if (!actual) seatInput.value = "";
            updateStatus(actual);
        }

        async function loadSeats() {
            const vueloId = vueloSelect.value;

            if (!vueloId) {
                seatInput.value = "";
                showMessage("Selecciona un vuelo para ver sus asientos.");
                return;
            }

            showMessage("Cargando asientos...");

            try {
                const response = await fetch(`${mapaUrl}?vueloId=${encodeURIComponent(vueloId)}`, {
                    headers: { "Accept": "application/json" }
                });
                const data = await response.json().catch(() => null);

                if (!response.ok) {
                    seatInput.value = "";
                    showMessage(data?.mensaje || "No se pudo cargar el mapa de asientos.");
                    return;
                }

                render(data);
            } catch {
                showMessage("No se pudo cargar el mapa de asientos. Inténtalo nuevamente.");
            }
        }

        vueloSelect.addEventListener("change", () => {
            seatInput.value = "";
            loadSeats();
        });

        form.addEventListener("submit", event => {
            if (!seatInput.value) {
                event.preventDefault();
                seatStatus.hidden = false;
                seatStatus.textContent = "Selecciona un asiento disponible antes de guardar.";
            }
        });

        loadSeats();
    });
})();
