for (const preview of document.querySelectorAll(".participation-preview")) {
    const form = preview.closest("form");
    const list = preview.querySelector("ul");
    const status = preview.querySelector('[role="status"]');
    const submit = form.querySelector('button[type="submit"]');
    const render = () => {
        const selected = form.querySelectorAll('input[name="Selected"]:checked');
        const scenes = new Set();
        let additions = 0;
        list.replaceChildren();
        for (const role of selected) {
            scenes.add(role.dataset.scene);
            if (role.dataset.presence === "new") additions++;
            const item = document.createElement("li");
            const link = document.createElement("a");
            link.href = "#role-" + role.value;
            link.textContent = role.dataset.description;
            item.append(link);
            list.append(item);
        }
        submit.disabled = selected.length === 0;
        status.textContent = selected.length
            ? `${selected.length} selected · ${scenes.size} ${scenes.size === 1 ? "scene" : "scenes"} · ${additions} new to the scene · ${selected.length - additions} already present`
            : "Select roles on this page to preview changes before rebuilding.";
        preview.hidden = false;
    };
    form.addEventListener("change", render);
    window.addEventListener("pageshow", render);
    render();
}
