import { trackEdits } from "./track-edits.js";

const byId = id => document.getElementById(id);
const editor = byId("presentation-editor");
const list = byId("preview-list");
const status = byId("presentation-status");
const add = byId("add-preview");
const edits = trackEdits(editor);
const replace = byId("replace-catalog");
function confirmReplacement() {
    return new Promise(resolve => {
        replace.returnValue = "";
        replace.addEventListener("close", () => resolve(replace.returnValue === "replace"), { once: true });
        replace.showModal();
    });
}
let catalog;
function renumber() {
    add.disabled = list.children.length >= 6;
    [...list.children].forEach((row, i) => row.querySelector("legend").textContent = "Preview " + (i + 1));
}
function append(slide = {}) {
    const row = byId("preview-template").content.firstElementChild.cloneNode(true);
    const name = row.querySelector("[type=text]");
    const preview = row.querySelector("img");
    const release = () => {
        if (preview.src) URL.revokeObjectURL(preview.src);
        preview.removeAttribute("src");
        preview.hidden = true;
    };
    row.querySelector("textarea").value = slide.text ?? "";
    name.value = slide.image ?? "";
    row.querySelector("[name=clip]").value = slide.video ?? "";
    row.querySelector("[type=number]").value = slide.chapter ?? "";
    row.querySelector("[name=role]").value = slide.viewpoint ?? "";
    name.addEventListener("input", release);
    row.querySelector("[type=file]").onchange = e => {
        const image = e.target.files[0];
        if (!image) return;
        release();
        if (image.size > 16777216 || !/^image\/(png|jpeg|webp)$/.test(image.type)) {
            status.textContent = "Choose a PNG, JPEG or WebP under 16 MB.";
            return;
        }
        name.value = image.name;
        preview.src = URL.createObjectURL(image);
        preview.hidden = false;
    };
    row.querySelector("button").onclick = () => { release(); row.remove(); renumber(); edits.changed(); };
    list.append(row);
    renumber();
}
add.onclick = () => { append(); edits.changed(); list.lastElementChild.querySelector("textarea").focus(); };
byId("catalog-file").onchange = async e => {
    const file = e.target.files[0];
    if (!file) return;
    try {
        if (file.size > 4194304) throw Error();
        const data = JSON.parse(await file.text());
        if (file !== e.target.files[0]) return;
        const show = data.presentation;
        if (typeof data !== "object" || Array.isArray(data) || data.scenes ||
            (show != null && (show.version !== 1 || !Array.isArray(show.slides) || show.slides.length > 6))) throw Error();
        if (show?.slides.some(slide => !slide || typeof slide !== "object")) throw Error();
        const approved = !edits.dirty || await confirmReplacement();
        if (file !== e.target.files[0]) return;
        if (!approved) {
            e.target.value = "";
            status.textContent = "Kept your current draft and its changes.";
            return;
        }
        catalog = data;
        byId("banner").checked = show?.banner === true;
        byId("trailer").checked = show?.trailer === true;
        byId("atmosphere").checked = show?.atmosphere === true;
        byId("short-copy").value = data.tagline ?? "";
        byId("long-copy").value = data.description ?? "";
        byId("excerpt").value = show?.sample ?? "";
        list.querySelectorAll("button").forEach(button => button.click());
        for (const slide of show?.slides ?? []) append(slide);
        renumber();
        status.textContent = "Draft loaded. The original file is unchanged.";
        edits.saved();
        editor.hidden = false;
    } catch {
        if (file !== e.target.files[0]) return;
        e.target.value = "";
        status.textContent = "Choose a valid catalog.json with no presentation or a version 1 presentation.";
    }
};
editor.onsubmit = e => {
    e.preventDefault();
    const slides = [...list.children].map(row => ({
        text: row.querySelector("textarea").value.trim(),
        chapter: row.querySelector("[type=number]").valueAsNumber || undefined,
        viewpoint: row.querySelector("[name=role]").value.trim() || undefined,
        video: row.querySelector("[name=clip]").value.trim() || undefined,
        image: row.querySelector("[type=text]").value.trim() || undefined
    }));
    if (slides.some(s => s.video && (!/^teaser-[1-6]\.mp4$/.test(s.video) || !s.image || s.chapter || s.viewpoint))) {
        status.textContent = "Choose a public photo and a clip named teaser-1.mp4 through teaser-6.mp4.";
        return;
    }
    if (slides.some(s => !s.text || s.text.length > 240 ||
        (s.image && !/^[^/\\]+\.(jpg|jpeg|png|webp)$/i.test(s.image)))) {
        status.textContent = "Check the captions and enter image filenames without folders.";
        return;
    }
    const sample = byId("excerpt").value.trim() || undefined;
    const banner = byId("banner").checked;
    const trailer = byId("trailer").checked, atmosphere = byId("atmosphere").checked;
    const draft = { ...catalog, tagline: byId("short-copy").value.trim(),
        description: byId("long-copy").value.trim() || undefined,
        presentation: slides.length || sample || trailer || atmosphere || banner ? { version: 1, slides, sample, trailer, atmosphere, banner } : undefined };
    const link = document.createElement("a");
    link.download = "catalog.json";
    link.href = URL.createObjectURL(new Blob([JSON.stringify(draft, null, 2)], {type:"application/json"}));
    link.click();
    edits.saved();
    setTimeout(() => URL.revokeObjectURL(link.href), 5000);
    status.textContent = "Draft exported. The edition validator checks image references before publication.";
};
