export function open(panel) {
    if (!panel?.isConnected) return;
    panel.addEventListener("cancel", event => {
        if (panel.querySelector("input").disabled) event.preventDefault();
    });
    panel.showModal();
}

export function focusPicker() {
    requestAnimationFrame(() => document.getElementById("ImportBackupFile")?.focus({ preventScroll: true }));
}
