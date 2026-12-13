document.addEventListener('error', event => {
    const image = event.target;
    if (image instanceof HTMLImageElement && image.hasAttribute('data-wow-item-icon')) {
        image.hidden = true;
    }
}, true);
