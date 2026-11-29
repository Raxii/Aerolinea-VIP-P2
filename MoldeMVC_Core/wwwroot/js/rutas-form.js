(() => {
    "use strict";

    document.addEventListener("DOMContentLoaded", () => {
        const form = document.getElementById("form-ruta");
        if (!form) return;

        const container = document.getElementById("frecuencias-container");
        const template = document.getElementById("frequency-template");
        const jsonInput = document.getElementById("frecuenciasJson");
        const protectedInput = document.getElementById("frecuenciasProtegidasJson");
        const addButton = document.getElementById("add-frequency");
        const emptyMessage = document.getElementById("sin-frecuencias");
        const errorMessage = document.getElementById("frecuencias-error");
        const routeActive = document.getElementById("Activa");

        if (!container || !template || !jsonInput || !addButton) return;

        let protectedIds = new Set();

        try {
            const ids = JSON.parse(protectedInput?.value || "[]");
            protectedIds = new Set((Array.isArray(ids) ? ids : []).map(Number));
        } catch {
            protectedIds = new Set();
        }

        function readInitialFrequencies() {
            try {
                const data = JSON.parse(jsonInput.value || "[]");
                return Array.isArray(data) ? data : [];
            } catch {
                errorMessage.textContent =
                    "No se pudieron cargar los horarios guardados. Vuelva a agregarlos.";
                return [];
            }
        }

        function updateEmptyMessage() {
            emptyMessage.classList.toggle(
                "d-none",
                container.querySelectorAll(".av-frequency-row").length > 0
            );
        }

        function createRow(frequency = {}) {
            const fragment = template.content.cloneNode(true);
            const row = fragment.querySelector(".av-frequency-row");

            const idSql = Number(frequency.idSql ?? frequency.IdSql ?? 0);
            const day = Number(frequency.diaSemana ?? frequency.DiaSemana ?? 1);
            const departure = frequency.horaSalida ?? frequency.HoraSalida ?? "";
            const arrival = frequency.horaLlegada ?? frequency.HoraLlegada ?? "";
            const active = Boolean(frequency.activa ?? frequency.Activa ?? true);

            row.querySelector(".frequency-id").value = String(idSql);
            row.querySelector(".frequency-day").value = String(day);
            row.querySelector(".frequency-departure").value = departure;
            row.querySelector(".frequency-arrival").value = arrival;
            row.querySelector(".frequency-active").checked = active;

            const isProtected = idSql > 0 && protectedIds.has(idSql);

            if (isProtected) {
                row.querySelector(".frequency-day").disabled = true;
                row.querySelector(".frequency-departure").disabled = true;
                row.querySelector(".frequency-arrival").disabled = true;
                row.querySelector(".frequency-active").disabled = true;
                row.querySelector(".remove-frequency").disabled = true;
                row.querySelector(".frequency-protected-note").classList.remove("d-none");
            }

            row.querySelector(".remove-frequency").addEventListener("click", () => {
                if (isProtected) return;
                row.remove();
                updateEmptyMessage();
                updateJson();
            });

            row.querySelectorAll("input, select").forEach(control => {
                control.addEventListener("change", updateJson);
                control.addEventListener("input", updateJson);
            });

            container.appendChild(fragment);
            updateEmptyMessage();
            updateJson();
        }

        function collectFrequencies() {
            return Array.from(container.querySelectorAll(".av-frequency-row"))
                .map(row => ({
                    idSql: Number(row.querySelector(".frequency-id").value || 0),
                    diaSemana: Number(row.querySelector(".frequency-day").value),
                    horaSalida: row.querySelector(".frequency-departure").value,
                    horaLlegada: row.querySelector(".frequency-arrival").value,
                    activa: row.querySelector(".frequency-active").checked
                }));
        }

        function updateJson() {
            jsonInput.value = JSON.stringify(collectFrequencies());
        }

        addButton.addEventListener("click", () => {
            errorMessage.textContent = "";
            createRow({
                idSql: 0,
                diaSemana: 1,
                horaSalida: "",
                horaLlegada: "",
                activa: true
            });
        });

        form.addEventListener("submit", event => {
            errorMessage.textContent = "";

            const rows = Array.from(container.querySelectorAll(".av-frequency-row"));
            if (rows.length === 0) {
                event.preventDefault();
                errorMessage.textContent =
                    "Agregue al menos un horario de operación antes de guardar.";
                return;
            }

            const frequencies = collectFrequencies();
            const seen = new Set();

            for (let i = 0; i < frequencies.length; i++) {
                const item = frequencies[i];

                if (!item.horaSalida || !item.horaLlegada) {
                    event.preventDefault();
                    errorMessage.textContent =
                        `Complete las horas del horario ${i + 1}.`;
                    return;
                }

                if (item.horaSalida === item.horaLlegada) {
                    event.preventDefault();
                    errorMessage.textContent =
                        `La salida y llegada del horario ${i + 1} no pueden ser iguales.`;
                    return;
                }

                const key = `${item.diaSemana}-${item.horaSalida}`;
                if (seen.has(key)) {
                    event.preventDefault();
                    errorMessage.textContent =
                        "No puede repetir el mismo día y hora de salida.";
                    return;
                }

                seen.add(key);
            }

            if (routeActive?.checked && !frequencies.some(x => x.activa)) {
                event.preventDefault();
                errorMessage.textContent =
                    "Una ruta activa debe tener al menos un horario activo.";
                return;
            }

            updateJson();
        });

        const initial = readInitialFrequencies();
        initial.forEach(createRow);
        updateEmptyMessage();
        updateJson();
    });
})();
