for (const form of document.querySelectorAll("form[data-reply]")) {
    const render = () => {
        form.querySelector("[data-action]").textContent = form.elements.namedItem("label").value.trim() || "Alternative reply";
        form.querySelector("[data-words]").textContent = form.elements.namedItem("words").value.trim() || "…";
        for (const effect of form.querySelectorAll("[data-effect]")) {
            const option = effect.querySelector("select").selectedOptions[0];
            effect.querySelector("[data-preview-text]").textContent = option?.dataset.preview || "";
        }
    };
    form.addEventListener("input", render);
    render();
}
