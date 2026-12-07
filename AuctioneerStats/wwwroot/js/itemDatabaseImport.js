{
    const form = document.getElementById("catalog-import-form");
    const button = form.querySelector('button[type="submit"]');
    const progress = document.getElementById("catalog-import-progress");

    form.addEventListener("submit", event => {
        if (!progress.hidden) {
            event.preventDefault();
            return;
        }

        button.remove();
        progress.hidden = false;
    });

    window.addEventListener("pageshow", event => {
        if (event.persisted && !progress.hidden) {
            progress.hidden = true;
            form.append(button);
        }
    });
}
