const editor = document.querySelector("#video-plan");
const slots = [...editor.querySelectorAll("fieldset")];
const statusLine = document.querySelector("#save-status");
const filled = row => !!(row.querySelector("input[type=file]").files.length || row.querySelector("input[type=hidden]").value);
const update = () => {
    document.querySelector("#filled").textContent = slots.filter(filled).length + " / " + slots.length;
};
let dirty = false;
function changed() {
    dirty = true;
    document.querySelector("#review")?.setAttribute("hidden", "");
    statusLine.textContent = "Unsaved changes";
    update();
}
function replace(row, file) {
    const input = row.querySelector("input[type=file]");
    const transfer = new DataTransfer();
    if (file) transfer.items.add(file);
    input.files = transfer.files;
    row.querySelector("input[type=hidden]").value = "";
    const image = row.querySelector("img");
    if (image.src.startsWith("blob:")) URL.revokeObjectURL(image.src);
    image.hidden = !file;
    if (file) image.src = URL.createObjectURL(file);
    else image.removeAttribute("src");
    changed();
}
for (const row of slots) {
    row.querySelector("input[type=file]").onchange = e => replace(row, e.target.files[0]);
    row.querySelector("button").onclick = () => replace(row, null);
}
editor.addEventListener("input", changed);
document.querySelector("#batch").onchange = e => {
    const files = [...e.target.files].sort((a,b) => a.name.localeCompare(b.name, undefined, {numeric:true}));
    e.target.value = "";
    const open = slots.filter(row => !filled(row));
    if (files.length > open.length) {
        statusLine.textContent = "Only " + open.length + " empty slots remain.";
        return;
    }
    files.forEach((file,i) => replace(open[i], file));
};
window.addEventListener("beforeunload", e => {
    if (dirty) { e.preventDefault(); e.returnValue = true; }
});
editor.onsubmit = async e => {
    e.preventDefault();
    const data = new FormData(editor);
    editor.inert = true;
    statusLine.textContent = "Saving…";
    try {
        const response = await fetch(editor.action, {method:"POST", body:data});
        if (!response.ok) {
            statusLine.textContent = response.status === 400 ? (await response.text()).slice(0,240) :
                "Could not save. Check the combined file size.";
            return;
        }
        const {url} = await response.json();
        dirty = false;
        location.assign(url + "#review");
    } catch { statusLine.textContent = "Unable to save. Keep this page open and retry."; }
    finally { editor.inert = false; }
};
update();
