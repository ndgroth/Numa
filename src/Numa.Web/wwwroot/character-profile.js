// The reader and Studio use the same dialog. All text comes from the visible
// picker row and its public introduction. Only the choice button submits a turn.
document.addEventListener("click", event => {
    const trigger = event.target.closest?.("button[data-profile]");
    if (!trigger) return;
    const row = trigger.closest(".coverage-row");
    const choose = row.querySelector(".coverage-choose");
    const name = trigger.querySelector(".profile-name").textContent;
    const dialog = document.createElement("dialog");
    dialog.className = "character-profile";
    dialog.setAttribute("aria-label", name);
    const add = (tag, text, className) => {
        const element = document.createElement(tag);
        element.textContent = text;
        element.className = className;
        dialog.append(element);
        return element;
    };

    const close = add("button", "×", "profile-close");
    close.type = "button";
    close.setAttribute("aria-label", "Close profile");
    close.autofocus = true;
    close.onclick = () => dialog.close();
    const portrait = trigger.querySelector("img");
    if (portrait) {
        const picture = portrait.cloneNode();
        picture.loading = "eager";
        picture.alt = name;
        picture.onerror = () => picture.remove();
        dialog.append(picture);
    }
    add("h2", name, "profile-heading");
    const role = trigger.querySelector("small")?.textContent;
    if (role && role !== trigger.dataset.profile.replace(/\.$/, "")) add("p", role, "profile-role");
    add("p", trigger.dataset.profile, "profile-description");
    add("p", choose.querySelector("small").textContent, "profile-coverage");
    const select = add("button", "Choose " + name, "profile-choose");
    select.type = "button";
    select.onclick = () => {
        dialog.close();
        if (choose.isConnected) choose.click();
    };
    dialog.onclose = () => dialog.remove();
    dialog.onclick = e => {
        if (e.target !== dialog) return;
        const bounds = dialog.getBoundingClientRect();
        if (e.clientX < bounds.left || e.clientX > bounds.right ||
            e.clientY < bounds.top || e.clientY > bounds.bottom) dialog.close();
    };
    row.append(dialog);
    dialog.showModal();
});
