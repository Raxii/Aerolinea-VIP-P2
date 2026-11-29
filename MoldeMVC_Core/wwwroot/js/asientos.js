
document.addEventListener("DOMContentLoaded", function () {

    const textarea = document.getElementById("asientosJson");
    const botonPlantilla = document.getElementById("cargarPlantilla");
    const formulario = textarea?.closest("form");
    const mensaje = document.getElementById("errorAsientos");

    if (!textarea || !formulario) return;

    // ============================================
    // PLANTILLA PHENOM 300E
    // ============================================

    const plantilla = [
        {
            numeroAsiento: 1,
            codigo: "1D",
            fila: 1,
            lado: "D",
            ubicacion: "Fila 1, lado derecho, ventanilla"
        },
        {
            numeroAsiento: 2,
            codigo: "2D",
            fila: 2,
            lado: "D",
            ubicacion: "Fila 2, lado derecho, ventanilla"
        },
        {
            numeroAsiento: 3,
            codigo: "2I",
            fila: 2,
            lado: "I",
            ubicacion: "Fila 2, lado izquierdo, ventanilla"
        },
        {
            numeroAsiento: 4,
            codigo: "3D",
            fila: 3,
            lado: "D",
            ubicacion: "Fila 3, lado derecho, ventanilla"
        },
        {
            numeroAsiento: 5,
            codigo: "3I",
            fila: 3,
            lado: "I",
            ubicacion: "Fila 3, lado izquierdo, ventanilla"
        },
        {
            numeroAsiento: 6,
            codigo: "4D",
            fila: 4,
            lado: "D",
            ubicacion: "Fila 4, lado derecho, ventanilla"
        },
        {
            numeroAsiento: 7,
            codigo: "4I",
            fila: 4,
            lado: "I",
            ubicacion: "Fila 4, lado izquierdo, ventanilla"
        }
    ];

    // ============================================
    // CARGAR PLANTILLA
    // ============================================

    if (botonPlantilla) {

        botonPlantilla.addEventListener("click", function () {

            const fabricante =
                document.getElementById("Modelo_Fabricante");

            const nombre =
                document.getElementById("Modelo_Nombre");

            const idModelo =
                document.getElementById("Modelo_IdSql");

            const capacidad =
                document.getElementById("Modelo_CapacidadAsientos");

            if (fabricante) fabricante.value = "Embraer";
            if (nombre) nombre.value = "Phenom 300E";
            if (idModelo) idModelo.value = 1;
            if (capacidad) capacidad.value = 7;

            textarea.value = JSON.stringify(plantilla, null, 2);

            mostrarMensaje("");
        });
    }

    // ============================================
    // VALIDAR JSON Y ASIENTOS
    // ============================================

    function validarAsientos() {

        mostrarMensaje("");

        let asientos;

        try {
            asientos = JSON.parse(textarea.value);
        }
        catch {
            mostrarMensaje("El formato JSON no es válido.");
            return false;
        }

        if (!Array.isArray(asientos)) {
            mostrarMensaje("Los asientos deben estar en un arreglo JSON.");
            return false;
        }

        if (asientos.length > 7) {
            mostrarMensaje("Una aeronave admite máximo 7 asientos.");
            return false;
        }

        const capacidad =
            Number(document.getElementById(
                "Modelo_CapacidadAsientos")?.value);

        if (!Number.isInteger(capacidad) ||
            capacidad < 1 || capacidad > 7) {
            mostrarMensaje("La capacidad debe estar entre 1 y 7.");
            return false;
        }

        if (asientos.length > capacidad) {
            mostrarMensaje(
                "La cantidad de asientos supera la capacidad del modelo."
            );
            return false;
        }

        const numeros = new Set();
        const codigos = new Set();

        for (const asiento of asientos) {

            const numero = Number(asiento.numeroAsiento);
            const fila = Number(asiento.fila);
            const codigo = String(asiento.codigo || "")
                .trim().toUpperCase();

            if (!Number.isInteger(numero) ||
                numero < 1 || numero > 7) {
                mostrarMensaje("Los números de asiento deben estar entre 1 y 7.");
                return false;
            }

            if (!Number.isInteger(fila) ||
                fila < 1 || fila > 4) {
                mostrarMensaje("La fila debe estar entre 1 y 4.");
                return false;
            }

            if (!codigo ||
                !asiento.lado ||
                !String(asiento.ubicacion || "").trim()) {
                mostrarMensaje("Complete todos los datos de cada asiento.");
                return false;
            }

            if (numeros.has(numero)) {
                mostrarMensaje("Existen números de asiento duplicados.");
                return false;
            }

            if (codigos.has(codigo)) {
                mostrarMensaje("Existen códigos de asiento duplicados.");
                return false;
            }

            numeros.add(numero);
            codigos.add(codigo);
        }

        // Normalizar el JSON
        textarea.value = JSON.stringify(asientos, null, 2);

        return true;
    }

    // ============================================
    // VALIDAR ANTES DE ENVIAR
    // ============================================

    formulario.addEventListener("submit", function (evento) {

        if (!validarAsientos()) {
            evento.preventDefault();
        }
    });

    function mostrarMensaje(texto) {

        if (mensaje) {
            mensaje.textContent = texto;
        }
    }

});
