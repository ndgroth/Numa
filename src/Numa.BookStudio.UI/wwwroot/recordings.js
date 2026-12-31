for (const form of document.querySelectorAll("form.recordings")) {
    const preview = form.querySelector(".recording-plan");
    const uploads = form.elements.namedItem("soundFiles");
    let active;

    form.addEventListener("change", async () => {
        active?.abort();
        const request = active = new AbortController();
        preview.replaceChildren();
        const removals = form.querySelectorAll("input[name=removeSoundFiles]:checked");
        if (!removals.length && !uploads.files.length) return;

        // Review file metadata only. The save handler verifies the actual audio.
        const data = new URLSearchParams();
        for (const field of form.querySelectorAll("input[type=hidden]")) data.append(field.name, field.value);
        for (const row of removals) data.append(row.name, row.value);
        for (const file of uploads.files) {
            data.append("recordingNames", file.name);
            data.append("recordingSizes", file.size);
        }
        try {
            const response = await fetch(form.dataset.plan, { method: "POST", body: data, signal: request.signal });
            const plan = await response.json();
            if (request.signal.aborted) return;
            if (!response.ok) {
                preview.textContent = plan.error || "Check the selected recordings.";
                return;
            }
            const heading = document.createElement("strong");
            heading.textContent = "After saving · " + plan.usage;
            const list = document.createElement("ul");
            for (const change of plan.changes) {
                const item = document.createElement("li");
                item.textContent = change;
                list.append(item);
            }
            preview.replaceChildren(heading, list);
        } catch {
            if (!request.signal.aborted) preview.textContent = "The change preview is unavailable.";
        }
    });
}
