const cleanup = new WeakMap();
const clamp = (value, min, max) => Math.max(min, Math.min(max, value));

export function attach(root, receiver) {
    const listeners = new AbortController();
    const tooltip = root.querySelector('[data-intraday-inspection]');
    let active;
    let sent;
    let sending = false;
    let closeTimer;
    let touchPointer;

    function placeTooltip() {
        if (!active || active.inline || !tooltip.firstElementChild) return;
        const { plot, hour, band } = active;
        const rect = plot.getBoundingClientRect();
        const bottom = Number(plot.dataset.bandBottom);
        const height = (bottom - Number(plot.dataset.bandTop)) / Number(plot.dataset.bandCount);
        const cell = {
            left: rect.left + hour * rect.width / 24,
            right: rect.left + (hour + 1) * rect.width / 24,
            top: rect.top + (bottom - (band + 1) * height) * rect.height / 100,
            bottom: rect.top + (bottom - band * height) * rect.height / 100
        };
        const width = document.documentElement.clientWidth;
        const viewportHeight = window.innerHeight;
        const margin = 8;
        tooltip.style.maxHeight = '';
        const tooltipWidth = tooltip.offsetWidth;
        let left;
        let top;
        if (cell.right + tooltipWidth <= width - margin || cell.left - tooltipWidth >= margin) {
            left = cell.right + tooltipWidth <= width - margin ? cell.right : cell.left - tooltipWidth;
            top = clamp(cell.top, margin, viewportHeight - tooltip.offsetHeight - margin);
        } else {
            left = clamp(cell.left, margin, width - tooltipWidth - margin);
            const below = viewportHeight - cell.bottom - margin;
            const above = cell.top - margin;
            const placeBelow = below >= tooltip.offsetHeight || below >= above;
            tooltip.style.maxHeight = `${Math.max(1, placeBelow ? below : above)}px`;
            top = placeBelow ? cell.bottom : cell.top - tooltip.offsetHeight;
        }
        tooltip.style.left = `${left}px`;
        tooltip.style.top = `${top}px`;
    }

    async function sendSelection() {
        if (sending) return;
        sending = true;
        try {
            while (sent !== active && !listeners.signal.aborted) {
                sent = active;
                await receiver.invokeMethodAsync('Inspect', sent?.hour ?? null, sent?.band ?? 0);
            }
        } catch {
            // Navigation or a disconnected circuit can dispose the receiver between events.
        } finally {
            sending = false;
        }
    }

    function inspect(plot, hour, band, inline) {
        clearTimeout(closeTimer);
        if (active?.plot === plot && active.hour === hour && active.band === band && active.inline === inline) return;
        active = { plot, hour, band, inline };
        root.dataset.inspection = inline ? 'inline' : 'floating';
        placeTooltip();
        void sendSelection();
    }

    function fromPointer(event, plot, inline) {
        const rect = plot.getBoundingClientRect();
        const y = (event.clientY - rect.top) / rect.height * 100;
        const count = Number(plot.dataset.bandCount);
        const bottom = Number(plot.dataset.bandBottom);
        const band = Math.floor((bottom - y) / (bottom - Number(plot.dataset.bandTop)) * count);
        const hour = Math.floor((event.clientX - rect.left) / rect.width * 24);
        inspect(plot, clamp(hour, 0, 23), clamp(band, 0, count - 1), inline);
    }

    function close() {
        active = undefined;
        delete root.dataset.inspection;
        void sendSelection();
    }

    function scheduleClose() {
        clearTimeout(closeTimer);
        if (!active?.inline) closeTimer = setTimeout(close, 250);
    }

    const listen = (element, name, handler) => element.addEventListener(name, handler, { signal: listeners.signal });
    for (const plot of root.querySelectorAll('[data-intraday-plot]')) {
        listen(plot, 'pointermove', event => {
            if (event.pointerType === 'mouse') fromPointer(event, plot, false);
            else if (touchPointer === event.pointerId) fromPointer(event, plot, true);
        });
        listen(plot, 'pointerdown', event => {
            if (event.pointerType === 'mouse') return;
            touchPointer = event.pointerId;
            plot.setPointerCapture(event.pointerId);
            fromPointer(event, plot, true);
        });
        listen(plot, 'lostpointercapture', event => {
            if (touchPointer === event.pointerId) touchPointer = undefined;
        });
        listen(plot, 'pointerleave', scheduleClose);
        listen(plot, 'focusout', event => {
            if (!tooltip.contains(event.relatedTarget)) scheduleClose();
        });
        const movements = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, 1], ArrowDown: [0, -1] };
        listen(plot, 'keydown', event => {
            const movement = movements[event.key];
            if (!movement) return;
            event.preventDefault();
            const [dx, dy] = movement;
            inspect(plot, clamp((active?.hour ?? 0) + dx, 0, 23),
                clamp((active?.band ?? 0) + dy, 0, Number(plot.dataset.bandCount) - 1), false);
        });
    }
    listen(root, 'keydown', event => {
        if (event.key === 'Escape' && active) {
            if (tooltip.contains(document.activeElement)) active.plot.focus();
            close();
        }
    });
    listen(tooltip, 'pointerenter', () => clearTimeout(closeTimer));
    listen(tooltip, 'pointerleave', scheduleClose);
    listen(window, 'resize', placeTooltip);
    listen(window, 'scroll', placeTooltip);

    const size = new ResizeObserver(placeTooltip);
    size.observe(tooltip);
    for (const plot of root.querySelectorAll('[data-intraday-plot]')) size.observe(plot);

    const removal = new MutationObserver(() => {
        if (!root.isConnected) detach(root);
    });
    removal.observe(document.body, { childList: true, subtree: true });
    cleanup.set(root, () => {
        listeners.abort();
        size.disconnect();
        removal.disconnect();
        clearTimeout(closeTimer);
    });
}

export function detach(root) {
    cleanup.get(root)?.();
    cleanup.delete(root);
}
