(() => {
    const list = document.getElementById("participation-choices");
    const template = document.getElementById("participation-template");
    const add = document.getElementById("add-participation");
    const renumber = () => {
        [...list.children].forEach((choice, index) => {
            for (const field of choice.querySelectorAll("[name]")) {
                field.dataset.originalName ??= field.name;
                field.name = field.dataset.originalName.replace("NEW", String(Number(list.dataset.start) + index));
            }
        });
        add.disabled = list.childElementCount >= Number(list.dataset.limit);
    };
    add.addEventListener("click", () => {
        const row = template.content.firstElementChild.cloneNode(true);
        row.querySelector("[data-remove]").addEventListener("click", () => {
            row.remove();
            renumber();
            add.focus();
        });
        list.append(row);
        renumber();
        row.querySelector("input").focus();
    });
})();
