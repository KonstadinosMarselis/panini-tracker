export function open(dialog) {
    if (!dialog?.isConnected) return;
    dialog.oncancel = event => {
        if (dialog.getAttribute("aria-busy") === "true") event.preventDefault();
    };
    dialog.onclose = () => requestAnimationFrame(() => {
        document.querySelector(".multi-export")?.focus({ preventScroll: true });
    });
    dialog.showModal();
}
export function close(dialog) {
    if (dialog?.open) dialog.close();
}
