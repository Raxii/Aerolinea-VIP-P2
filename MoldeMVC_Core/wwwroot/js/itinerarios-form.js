(() => {
    "use strict";

    document.addEventListener("DOMContentLoaded", () => {
        const form = document.getElementById("form-itinerario");
        if (!form) return;

        const container = document.getElementById("tramos-container");
        const template = document.getElementById("tramo-template");
        const addButton = document.getElementById("agregar-tramo");
        const emptyMessage = document.getElementById("sin-tramos");
        const maxTramos = 6;

        if (!container || !template || !addButton) return;

        function rows() {
            return Array.from(container.querySelectorAll(".tramo-row"));
        }

        // Numera los tramos según su posición y habilita los botones de orden.
        function refresh() {
            const list = rows();

            list.forEach((row, index) => {
                row.querySelector(".tramo-numero").textContent = `Tramo ${index + 1}`;
                row.querySelector(".tramo-subir").disabled = index === 0;
                row.querySelector(".tramo-bajar").disabled = index === list.length - 1;
            });

            emptyMessage?.classList.toggle("d-none", list.length > 0);
            addButton.disabled = list.length >= maxTramos;
        }

        function bindRow(row) {
            row.querySelector(".tramo-quitar").addEventListener("click", () => {
                row.remove();
                refresh();
            });

            row.querySelector(".tramo-subir").addEventListener("click", () => {
                const previous = row.previousElementSibling;
                if (previous) container.insertBefore(row, previous);
                refresh();
            });

            row.querySelector(".tramo-bajar").addEventListener("click", () => {
                const next = row.nextElementSibling;
                if (next) container.insertBefore(next, row);
                refresh();
            });
        }

        addButton.addEventListener("click", () => {
            if (rows().length >= maxTramos) return;

            const fragment = template.content.cloneNode(true);
            const row = fragment.querySelector(".tramo-row");
            container.appendChild(fragment);
            bindRow(row);
            refresh();
            row.querySelector(".tramo-vuelo")?.focus();
        });

        rows().forEach(bindRow);

        // Al crear un itinerario nuevo se muestra un primer tramo vacío.
        if (rows().length === 0) addButton.click();

        refresh();
    });
})();
