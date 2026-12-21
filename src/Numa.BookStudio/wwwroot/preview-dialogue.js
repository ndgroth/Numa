// A preview can change in place while audio is playing. Bind each new form once.
const initialized = new WeakSet();
function initialize() {
    const controls = document.querySelector(".prompt .dialogue-controls");
    if (!controls || initialized.has(controls)) return;
    initialized.add(controls);
    const form = controls.closest("form");
    const target = controls.querySelector("select[name=dialogueTarget]");
    const method = controls.querySelector("select[name=mode]");
    const input = form.querySelector("input[name=request]");
    const contactHelp = form.querySelector("#contact-help");
    const signalHelp = form.querySelector("#signal-help");
    const groups = new Map(Array.from(method?.children || [], group => [group.dataset.target, group]));
    const labels = new Map(Array.from(target.options, option => [option.value, option.textContent]));
    const drafts = new Map();
    let draft;

    function showInput() {
        const selected = method?.selectedOptions[0];
        const signal = selected?.dataset.signal === "yes";
        const environment = target.selectedOptions[0]?.hasAttribute("data-environment");
        const next = environment ? "environment" : signal ? "signal" : "words";
        const key = selected ? JSON.stringify([target.value, selected.value]) : next;
        if (draft && draft !== key) {
            drafts.set(draft, input.value);
            input.value = drafts.get(key) || "";
        }
        draft = key;
        for (const option of target.options) {
            option.textContent = signal && option.selected
                ? "Signal to " + groups.get(option.value).label
                : labels.get(option.value);
        }
        const summary = target.selectedOptions[0]?.dataset.methods || "";
        if (signalHelp) signalHelp.textContent = signal ? selected.dataset.help : "";
        if (contactHelp) {
            contactHelp.textContent = summary;
            contactHelp.hidden = !summary || signal;
        }
        if (environment || signal) input.setAttribute("aria-describedby", next + "-help");
        else if (summary) input.setAttribute("aria-describedby", "contact-help");
        else input.removeAttribute("aria-describedby");
        form.querySelector(".prompt-label").textContent = environment ? "Environment change" : "Your input";
        form.querySelector("button").textContent = environment ? "Apply change" : "Continue";
        input.placeholder = environment ? "What changes around you?" : "";
    }

    function selectTarget() {
        if (method) {
            // A single signal option still has to be posted when its label is hidden.
            const group = groups.get(target.value);
            method.replaceChildren(...(group ? [group] : []));
            method.disabled = !group;
            method.closest("label").hidden = method.options.length <= 1;
            if (group) method.selectedIndex = 0;
        }
        showInput();
    }

    target.addEventListener("change", selectTarget);
    method?.addEventListener("change", showInput);
    selectTarget();
}

document.addEventListener("numa-preview-updated", initialize);
initialize();
