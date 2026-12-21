// Search the labels already shown in this preview's retained history.
function fold(value) {
    return value.normalize("NFD").replace(/\p{M}/gu, "").replace(/[‘’]/g, "'")
        .replace(/[‐‑–—]/g, "-")
        .replace(/\s+/g, " ").trim().toLowerCase();
}

export function matchTurn(turn, filters) {
    if ((filters.chapter && turn.chapter !== filters.chapter) ||
        (filters.viewpoint && !turn.viewpoints.includes(filters.viewpoint)) ||
        (filters.type && turn.type !== filters.type) ||
        (filters.withSuggestions && !turn.suggestions.length)) return null;
    const query = fold(filters.query);
    const number = /^turn (\d+)$/.exec(query);
    if (number) return turn.number === Number(number[1]) ? "turn" : null;
    if (!query || fold(turn.title).includes(query)) return "action";
    if (turn.positions.some(text => fold(text).includes(query))) return "position";
    return turn.suggestions.some(text => fold(text).includes(query)) ? "suggestion" : null;
}

export function orderTurns(turns, chronological) {
    return chronological ? [...turns].reverse() : turns;
}

export function elapsedSummary(matches, total) {
    if (!matches.length) return "No matching turns";
    const count = matches.length + " of " + total + (total === 1 ? " turn" : " turns");
    const known = matches.filter(turn => Number.isInteger(turn.minutes) && turn.minutes >= 0);
    if (!known.length) return count + " · Time unknown";
    const minutes = known.reduce((sum, turn) => sum + turn.minutes, 0);
    const missing = matches.length - known.length;
    return missing
        ? count + " · " + minutes + " min recorded · " + missing + (missing === 1 ? " duration unknown" : " durations unknown")
        : count + " · " + minutes + " min elapsed";
}

function enable(root) {
    const controls = root.querySelector(".playtest-filters");
    if (!controls) return;
    const list = root.querySelector(".playtest-turns");
    const search = controls.querySelector("input[type=search]");
    const chapter = controls.querySelector(".playtest-chapter");
    const type = controls.querySelector(".playtest-type");
    const viewpoint = controls.querySelector(".playtest-viewpoint");
    const order = controls.querySelector(".playtest-order");
    const withSuggestions = controls.querySelector("input[type=checkbox]");
    const status = controls.querySelector(".playtest-stats");
    const clear = controls.querySelector("button");
    const turns = Array.from(list.children, node => ({
        node,
        number: node.value,
        title: node.querySelector("div").textContent,
        suggestions: Array.from(node.querySelectorAll("details li"), option => option.textContent),
        chapter: node.dataset.chapter,
        viewpoints: [node.dataset.originViewpoint, node.dataset.destinationViewpoint].filter(Boolean),
        positions: [node.dataset.originScene, node.dataset.destinationScene,
            node.dataset.originViewpoint, node.dataset.destinationViewpoint].filter(Boolean),
        type: node.dataset.type,
        minutes: node.dataset.minutes ? Number(node.dataset.minutes) : null,
        details: node.querySelector("details"),
        revealed: false
    }));
    let chronological = false;

    function render() {
        const filters = { query: search.value, chapter: chapter.value, type: type.value,
            viewpoint: viewpoint?.value, withSuggestions: withSuggestions.checked };
        const earliestFirst = order.value === "chronological";
        if (earliestFirst !== chronological) {
            chronological = earliestFirst;
            list.append(...orderTurns(turns, chronological).map(turn => turn.node));
            list.reversed = !chronological;
        }
        const matches = [];
        for (const turn of turns) {
            const match = matchTurn(turn, filters);
            turn.node.hidden = !match;
            if (match) matches.push(turn);
            // Show why a result matched without closing a manually opened list.
            if (match === "suggestion" && !turn.details.open) {
                turn.details.open = true;
                turn.revealed = true;
            } else if (turn.revealed && match !== "suggestion") {
                turn.details.open = false;
                turn.revealed = false;
            }
        }
        list.scrollTop = 0;
        status.textContent = elapsedSummary(matches, turns.length);
        clear.disabled = !(filters.query || filters.chapter || filters.type || filters.viewpoint ||
            filters.withSuggestions || chronological);
    }

    controls.addEventListener("input", render);
    clear.addEventListener("click", () => {
        search.value = chapter.value = type.value = "";
        if (viewpoint) viewpoint.value = "";
        order.value = "recent";
        withSuggestions.checked = false;
        render();
        search.focus();
    });
    render();
    controls.hidden = false;
}

if (typeof document !== "undefined") document.querySelectorAll(".playtest-review").forEach(enable);
