(() => {
    'use strict';

    const form = document.getElementById('form-reserva');
    if (!form) return;

    const vueloSelect = document.getElementById('vueloId');
    const cantidadInput = document.getElementById('cantidadPasajeros');
    const pasajerosContainer = document.getElementById('pasajeros-container');
    const passengerTemplate = document.getElementById('pasajero-template');
    const seatMap = document.getElementById('seat-map');
    const mapMessage = document.getElementById('seat-map-message');
    const seatStatus = document.getElementById('seat-selection-status');
    const hiddenSeats = document.getElementById('asientos-seleccionados-container');

    let mapData = null;
    let selectedSeats = [];
    let tarifa = 0;
    let initialSeats = parseJson(form.dataset.selectedSeats, []);
    let initialPassengers = parseJson(form.dataset.selectedPassengers, []);
    let initialPassengerValues = parseJson(form.dataset.passengerValues, []);

    function parseJson(value, fallback) {
        try {
            return value ? JSON.parse(value) : fallback;
        } catch {
            return fallback;
        }
    }

    function passengerCount() {
        const value = Number.parseInt(cantidadInput.value, 10);
        return Number.isFinite(value) ? Math.min(7, Math.max(1, value)) : 1;
    }

    function capturePassengerValues() {
        return Array.from(pasajerosContainer.querySelectorAll('.passenger-card')).map(card => {
            const read = selector => card.querySelector(selector)?.value ?? '';
            return {
                selected: read('.passenger-existing-select'),
                codigo: read('.passenger-type'),
                documento: read('[name$=".NumeroDocumento"]'),
                nacimiento: read('[name$=".FechaNacimiento"]'),
                nombres: read('[name$=".Nombres"]'),
                apellidos: read('[name$=".Apellidos"]'),
                correo: read('[name$=".Correo"]'),
                telefono: read('[name$=".Telefono"]')
            };
        });
    }

    function restorePassengerCard(card, values) {
        if (!values) return;
        const set = (selector, value) => {
            const input = card.querySelector(selector);
            if (input && value !== undefined && value !== null) input.value = value;
        };
        set('.passenger-existing-select', values.selected ?? values.seleccion ?? 'NUEVO');
        set('.passenger-type', values.codigo ?? values.tipoDocumento?.codigo ?? '');
        set('[name$=".NumeroDocumento"]', values.documento ?? values.numeroDocumento ?? '');
        set('[name$=".FechaNacimiento"]', (values.nacimiento ?? values.fechaNacimiento ?? '').toString().slice(0, 10));
        set('[name$=".Nombres"]', values.nombres ?? '');
        set('[name$=".Apellidos"]', values.apellidos ?? '');
        set('[name$=".Correo"]', values.correo ?? '');
        set('[name$=".Telefono"]', values.telefono ?? '');
        updatePassengerMode(card);
    }

    function updatePassengerMode(card) {
        const select = card.querySelector('.passenger-existing-select');
        const fields = card.querySelector('.new-passenger-fields');
        const summary = card.querySelector('.existing-passenger-summary');
        const isNew = !select || select.value === 'NUEVO';

        fields.hidden = !isNew;
        fields.querySelectorAll('input, select').forEach(input => {
            const requiredByDesign = input.classList.contains('passenger-type') ||
                input.name.endsWith('.NumeroDocumento') ||
                input.name.endsWith('.Nombres') ||
                input.name.endsWith('.Apellidos');
            input.required = isNew && requiredByDesign;
        });

        if (!isNew) {
            const option = select.selectedOptions[0];
            summary.textContent = `${option.dataset.nombre || option.textContent} · ${option.dataset.documento || ''}`;
            summary.hidden = false;
        } else {
            summary.textContent = '';
            summary.hidden = true;
        }
    }

    function renderPassengerCards(values = null) {
        const previous = values ?? capturePassengerValues();
        const count = passengerCount();
        pasajerosContainer.innerHTML = '';

        for (let index = 0; index < count; index++) {
            const html = passengerTemplate.innerHTML
                .replaceAll('__index__', String(index))
                .replaceAll('__number__', String(index + 1));
            pasajerosContainer.insertAdjacentHTML('beforeend', html);
            const card = pasajerosContainer.lastElementChild;
            restorePassengerCard(card, previous[index] ?? null);
        }

        updatePassengerSeatLabels();
    }

    function createSeatButton(seat) {
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'seat-button';
        button.dataset.seatNumber = String(seat.numeroAsiento);
        button.title = seat.ubicacion || seat.codigo;

        const symbol = document.createElement('span');
        symbol.className = 'seat-symbol';
        symbol.textContent = '▣';
        const code = document.createElement('span');
        code.className = 'seat-code';
        code.textContent = seat.codigo;
        const state = document.createElement('span');
        state.className = 'seat-state';

        button.append(symbol, code, state);
        button.addEventListener('click', () => toggleSeat(seat.numeroAsiento));
        return button;
    }

    function renderSeatMap() {
        seatMap.innerHTML = '';
        if (!mapData || !Array.isArray(mapData.asientos) || mapData.asientos.length === 0) return;

        const nose = document.createElement('div');
        nose.className = 'aircraft-nose';
        nose.textContent = 'FRENTE DE LA AERONAVE';
        seatMap.appendChild(nose);

        const rows = [...new Set(mapData.asientos.map(s => s.fila))].sort((a, b) => a - b);
        rows.forEach(rowNumber => {
            const row = document.createElement('div');
            row.className = 'seat-row';

            const left = document.createElement('div');
            left.className = 'seat-side left';
            const aisle = document.createElement('div');
            aisle.className = 'seat-aisle';
            aisle.textContent = 'PASILLO';
            const right = document.createElement('div');
            right.className = 'seat-side right';

            const seatsInRow = mapData.asientos.filter(s => Number(s.fila) === Number(rowNumber));
            const leftSeats = seatsInRow
                .filter(s => String(s.lado).toUpperCase() === 'I')
                .sort((a, b) => Number(a.numeroAsiento) - Number(b.numeroAsiento));
            const rightSeats = seatsInRow
                .filter(s => String(s.lado).toUpperCase() === 'D')
                .sort((a, b) => Number(a.numeroAsiento) - Number(b.numeroAsiento));

            // Renderiza todos los asientos configurados en cada lado de la fila;
            // no se limita a un único asiento izquierdo y uno derecho.
            leftSeats.forEach(seat => left.appendChild(createSeatButton(seat)));
            rightSeats.forEach(seat => right.appendChild(createSeatButton(seat)));

            row.append(left, aisle, right);
            seatMap.appendChild(row);
        });

        const tail = document.createElement('div');
        tail.className = 'seat-map-tail';
        seatMap.appendChild(tail);
        updateSeatButtons();
    }

    function seatByNumber(number) {
        return mapData?.asientos?.find(s => Number(s.numeroAsiento) === Number(number));
    }

    function toggleSeat(number) {
        const seat = seatByNumber(number);
        if (!seat || seat.estado !== 'DISPONIBLE') return;

        const index = selectedSeats.indexOf(Number(number));
        if (index >= 0) {
            selectedSeats.splice(index, 1);
        } else {
            if (selectedSeats.length >= passengerCount()) {
                showMapMessage(`Ya seleccionaste ${passengerCount()} asiento(s). Aumenta la cantidad de pasajeros para elegir más plazas.`);
                return;
            }
            selectedSeats.push(Number(number));
        }

        mapMessage.hidden = true;
        updateSeatButtons();
        updateHiddenSeats();
        updateSummary();
        updatePassengerSeatLabels();
    }

    function updateSeatButtons() {
        seatMap.querySelectorAll('.seat-button').forEach(button => {
            const number = Number(button.dataset.seatNumber);
            const seat = seatByNumber(number);
            if (!seat) return;

            button.classList.remove('seat-available', 'seat-selected', 'seat-reserved', 'seat-occupied');
            const stateLabel = button.querySelector('.seat-state');
            const isSelected = selectedSeats.includes(number);

            if (isSelected) {
                button.classList.add('seat-selected');
                stateLabel.textContent = 'Seleccionado';
                button.disabled = false;
            } else if (seat.estado === 'RESERVADO') {
                button.classList.add('seat-reserved');
                stateLabel.textContent = 'Reservado';
                button.disabled = true;
            } else if (seat.estado === 'OCUPADO') {
                button.classList.add('seat-occupied');
                stateLabel.textContent = 'Ocupado';
                button.disabled = true;
            } else {
                button.classList.add('seat-available');
                stateLabel.textContent = 'Disponible';
                button.disabled = false;
            }
        });
    }

    function updateHiddenSeats() {
        hiddenSeats.innerHTML = '';
        selectedSeats.forEach(number => {
            const input = document.createElement('input');
            input.type = 'hidden';
            input.name = 'asientosSeleccionados';
            input.value = String(number);
            hiddenSeats.appendChild(input);
        });
    }

    function updatePassengerSeatLabels() {
        const cards = pasajerosContainer.querySelectorAll('.passenger-card');
        cards.forEach((card, index) => {
            const label = card.querySelector('.passenger-seat-label');
            const seat = selectedSeats[index] !== undefined ? seatByNumber(selectedSeats[index]) : null;
            label.textContent = seat ? `Asiento ${seat.codigo}` : 'Asiento pendiente';
        });
    }

    function updateSummary() {
        const count = passengerCount();
        const selectedCodes = selectedSeats.map(number => seatByNumber(number)?.codigo).filter(Boolean);
        document.getElementById('seat-selection-status').textContent = `${selectedSeats.length} de ${count} asientos seleccionados.`;
        document.getElementById('resumen-cantidad').textContent = String(count);
        document.getElementById('resumen-asientos').textContent = selectedCodes.length ? selectedCodes.join(', ') : 'Pendiente';
        document.getElementById('resumen-total').textContent = money(tarifa * count);
    }

    function money(value) {
        return new Intl.NumberFormat('es-EC', { style: 'currency', currency: 'USD' }).format(Number(value) || 0);
    }

    function showMapMessage(message, isError = false) {
        mapMessage.textContent = message;
        mapMessage.hidden = false;
        mapMessage.classList.toggle('is-error', isError);
    }

    async function loadSeatMap(restore = false) {
        const id = vueloSelect.value;
        mapData = null;
        tarifa = 0;
        selectedSeats = [];
        seatMap.innerHTML = '';
        updateHiddenSeats();
        updateSummary();
        document.getElementById('resumen-vuelo').hidden = true;

        if (!id) {
            cantidadInput.max = '7';
            showMapMessage('Selecciona un vuelo para mostrar la distribución real de asientos de su aeronave.');
            return;
        }

        showMapMessage('Consultando disponibilidad de asientos...');

        try {
            const url = `${form.dataset.mapUrl}?vueloId=${encodeURIComponent(id)}`;
            const response = await fetch(url, { headers: { 'Accept': 'application/json' } });
            const data = await response.json();
            if (!response.ok) throw new Error(data.mensaje || 'No se pudo cargar el mapa de asientos.');

            mapData = data;
            tarifa = Number(data.vuelo?.tarifa || 0);

            const capacidad = Math.min(7, Array.isArray(data.asientos) ? data.asientos.length : 0);
            let avisoCapacidad = '';
            cantidadInput.max = String(Math.max(1, capacidad));
            if (capacidad > 0 && passengerCount() > capacidad) {
                cantidadInput.value = String(capacidad);
                renderPassengerCards();
                avisoCapacidad = `La aeronave tiene ${capacidad} asiento(s) configurado(s). Se ajustó la cantidad de pasajeros a esa capacidad.`;
            }

            document.getElementById('vuelo-trayecto').textContent = `${data.vuelo.origen} → ${data.vuelo.destino}`;
            document.getElementById('vuelo-fecha-hora').textContent = `${data.vuelo.fecha} · ${data.vuelo.horaSalida} – ${data.vuelo.horaLlegada}`;
            document.getElementById('vuelo-aeronave').textContent = `${data.vuelo.matricula} · ${data.vuelo.modelo}`;
            document.getElementById('vuelo-tarifa').textContent = money(tarifa);
            document.getElementById('resumen-vuelo').hidden = false;

            if (!Array.isArray(data.asientos) || data.asientos.length === 0) {
                showMapMessage('La aeronave no tiene asientos embebidos configurados.', true);
                return;
            }

            renderSeatMap();
            if (avisoCapacidad) showMapMessage(avisoCapacidad);
            else mapMessage.hidden = true;

            if (restore && Array.isArray(initialSeats)) {
                initialSeats.forEach(number => {
                    const seat = seatByNumber(number);
                    if (seat && seat.estado === 'DISPONIBLE' && selectedSeats.length < passengerCount())
                        selectedSeats.push(Number(number));
                });
            }

            updateSeatButtons();
            updateHiddenSeats();
            updateSummary();
            updatePassengerSeatLabels();
        } catch (error) {
            showMapMessage(error.message || 'Ocurrió un error al consultar los asientos.', true);
        }
    }

    function changePassengerCount() {
        const previous = capturePassengerValues();
        const capacidad = mapData?.asientos?.length || 7;
        const count = Math.min(passengerCount(), capacidad, 7);
        cantidadInput.value = String(Math.max(1, count));
        if (selectedSeats.length > count) selectedSeats = selectedSeats.slice(0, count);
        renderPassengerCards(previous);
        updateSeatButtons();
        updateHiddenSeats();
        updateSummary();
        updatePassengerSeatLabels();
    }

    pasajerosContainer.addEventListener('change', event => {
        if (event.target.classList.contains('passenger-existing-select')) {
            updatePassengerMode(event.target.closest('.passenger-card'));
        }
    });

    document.getElementById('sumar-pasajero').addEventListener('click', () => {
        cantidadInput.value = String(Math.min(7, passengerCount() + 1));
        changePassengerCount();
    });

    document.getElementById('restar-pasajero').addEventListener('click', () => {
        cantidadInput.value = String(Math.max(1, passengerCount() - 1));
        changePassengerCount();
    });

    cantidadInput.addEventListener('change', changePassengerCount);
    vueloSelect.addEventListener('change', () => loadSeatMap(false));

    form.addEventListener('submit', event => {
        if (!vueloSelect.value) {
            event.preventDefault();
            alert('Selecciona un vuelo.');
            return;
        }
        if (!mapData) {
            event.preventDefault();
            alert('No se ha podido cargar el mapa de asientos del vuelo.');
            return;
        }
        if (selectedSeats.length !== passengerCount()) {
            event.preventDefault();
            alert(`Selecciona exactamente ${passengerCount()} asiento(s), uno por pasajero.`);
            return;
        }
    });

    // Inicialización y recuperación de valores cuando el servidor devuelve errores de validación.
    const restoredPassengerValues = initialPassengerValues.map((passenger, index) => ({
        ...passenger,
        selected: initialPassengers[index] || 'NUEVO'
    }));
    renderPassengerCards(restoredPassengerValues);
    updateSummary();
    if (vueloSelect.value) loadSeatMap(true);
    else showMapMessage('Selecciona un vuelo para mostrar la distribución real de asientos de su aeronave.');
})();
