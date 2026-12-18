for (const replay of document.querySelectorAll(".path-replay")) {
    const button = replay.querySelector("button");
    const command = replay.querySelector("textarea");
    const status = replay.querySelector("[role=status]");
    button.hidden = false;
    button.addEventListener("click", async () => {
        status.textContent = "";
        try {
            await navigator.clipboard.writeText(command.value);
            status.textContent = "Copied.";
        } catch {
            command.focus();
            command.select();
            status.textContent = "Command selected. Use your device’s Copy action.";
        }
    });
}
