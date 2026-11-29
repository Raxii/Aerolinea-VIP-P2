(() => {
    const capacidad = document.getElementById('capacidadAsientos');
    const filas = document.querySelectorAll('.seat-field');
    if (!capacidad) return;

    const actualizar = () => {
        const total = Number.parseInt(capacidad.value || '0', 10);
        filas.forEach((fila, index) => {
            const input = fila.querySelector('input');
            const visible = index < total;
            fila.classList.toggle('d-none', !visible);
            input.disabled = !visible;
            input.required = visible;
        });
    };

    capacidad.addEventListener('change', actualizar);
    actualizar();
})();
