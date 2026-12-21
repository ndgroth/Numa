// Browser sharing and clipboard APIs need the original click's user activation.
window.numaShare = {
    open(dialog) {
        const url = dialog.querySelector("[data-book-url]");
        const share = dialog.querySelector("[data-share-book]");
        const status = dialog.querySelector("[data-share-status]");
        const data = { title: share.dataset.shareBook, url: url.value };
        share.hidden = !navigator.share || Boolean(navigator.canShare && !navigator.canShare(data));
        share.onclick = async () => {
            status.textContent = "";
            try {
                await navigator.share(data);
            } catch (error) {
                if (error.name !== "AbortError") status.textContent = "Use Copy link to share this book.";
            }
        };
        dialog.querySelector("[data-copy-book]").onclick = async () => {
            try {
                await navigator.clipboard.writeText(data.url);
                status.textContent = (share.dataset.linkLabel || "Catalogue") + " link copied.";
            } catch {
                url.focus();
                url.select();
                status.textContent = "Copy the selected link using your device’s copy command.";
            }
        };
        dialog.showModal();
    }
};

document.addEventListener("change", event => {
    const file = event.target;
    if (!file.matches("[data-manuscript-upload] input[type=file]")) return;
    const isPdf = file.name === "pdf";
    const limit = isPdf ? 512 : 256;
    const tooLarge = file.files[0]?.size > limit * 1024 * 1024;
    file.setCustomValidity(tooLarge ? `Choose ${isPdf ? "a PDF" : "an artwork ZIP"} up to ${limit} MiB.` : "");
    if (tooLarge) file.reportValidity();
});

document.addEventListener("submit", event => {
    if (!event.target.matches("[data-manuscript-upload]")) return;
    const submit = event.target.querySelector("[type=submit]");
    if (submit.disabled) {
        event.preventDefault();
        return;
    }
    submit.disabled = true;
    const label = submit.querySelector("span");
    submit.dataset.originalLabel = label.textContent;
    label.textContent = event.target.dataset.manuscriptUpload || "Uploading…";
});

window.addEventListener("pageshow", event => {
    if (!event.persisted) return;
    for (const submit of document.querySelectorAll("[data-manuscript-upload] [data-original-label]")) {
        submit.disabled = false;
        submit.querySelector("span").textContent = submit.dataset.originalLabel;
        delete submit.dataset.originalLabel;
    }
});
