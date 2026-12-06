export function initialize(dropZone) {
    const input = dropZone.querySelector('input[type="file"]');
    let batchPending = false;
    const isBusy = () => batchPending || input.disabled;
    const isFileDrag = event => Array.from(event.dataTransfer.types).includes("Files");

    // Lock as soon as the selection changes, before a server render can disable the input.
    // A second selection would replace the file references for the running batch.
    input.addEventListener("change", event => {
        if (isBusy() || input.files.length === 0) {
            event.stopImmediatePropagation();
            return;
        }

        batchPending = true;
    }, true);
    input.addEventListener("click", event => {
        if (isBusy()) {
            event.preventDefault();
            event.stopImmediatePropagation();
        }
    }, true);

    new MutationObserver(() => {
        if (!input.disabled) {
            batchPending = false;
            input.value = "";
        }
    }).observe(input, { attributes: true, attributeFilter: ["disabled"] });

    dropZone.addEventListener("dragover", event => {
        if (isFileDrag(event)) {
            event.preventDefault();
            event.dataTransfer.dropEffect = isBusy() ? "none" : "copy";
            dropZone.classList.toggle("drag-over", !isBusy());
        }
    });
    dropZone.addEventListener("dragleave", event => {
        if (!dropZone.contains(event.relatedTarget)) {
            dropZone.classList.remove("drag-over");
        }
    });
    dropZone.addEventListener("drop", event => {
        if (!isFileDrag(event)) {
            return;
        }

        event.preventDefault();
        dropZone.classList.remove("drag-over");
        if (!isBusy() && event.dataTransfer.files.length > 0) {
            input.files = event.dataTransfer.files;
            input.dispatchEvent(new Event("change", { bubbles: true }));
        }
    });

    try {
        return globalThis.Intl?.DateTimeFormat().resolvedOptions().timeZone ?? null;
    } catch {
        return null;
    }
}
