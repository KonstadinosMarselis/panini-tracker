// Run synchronously before styles and Blazor so the first painted frame uses the preference.
window.paniniTheme = (() => {
    const key = "panini_theme";
    const themes = ["midnight", "light", "ocean", "emerald", "sunset", "royal", "graphite"];
    const root = document.documentElement;
    const apply = id => root.dataset.theme = themes.includes(id) ? id : "midnight";

    try { apply(localStorage.getItem(key)); }
    catch { apply("midnight"); }

    return {
        current: () => root.dataset.theme,
        select(id) {
            apply(id);
            try {
                localStorage.setItem(key, root.dataset.theme);
                return true;
            } catch {
                return false;
            }
        },
        open(dialog) {
            dialog.showModal();
            dialog.querySelector('[aria-pressed="true"]')?.focus();
        }
    };
})();
