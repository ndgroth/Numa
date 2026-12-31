// Manuscript text stays in the document. Only keep a dirty flag, and
// register beforeunload only while there are changes to protect.
export function trackEdits(form, onChange = () => {}) {
    let dirty = false;
    function warn(event) {
        event.preventDefault();
        event.returnValue = true;
    }
    function changed() {
        dirty = true;
        window.addEventListener("beforeunload", warn);
        onChange();
    }
    function saved() {
        dirty = false;
        window.removeEventListener("beforeunload", warn);
    }
    form.addEventListener("input", changed);
    form.addEventListener("change", changed);
    return { changed, saved, get dirty() { return dirty; } };
}
