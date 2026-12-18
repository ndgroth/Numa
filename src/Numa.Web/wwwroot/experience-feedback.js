export async function submit(form) {
    const response = await fetch(form.action, {
        method: "POST",
        credentials: "same-origin",
        body: new URLSearchParams(new FormData(form)),
        signal: AbortSignal.timeout(15000)
    });
    return response.status;
}
