const instances = new WeakMap();
let leaflet;

function library() {
    leaflet ??= new Promise((resolve, reject) => {
        const css = document.createElement("link");
        css.rel = "stylesheet";
        css.href = new URL("vendor/leaflet/leaflet.css", import.meta.url).href;
        document.head.append(css);
        const script = document.createElement("script");
        script.src = new URL("vendor/leaflet/leaflet.js", import.meta.url).href;
        script.onload = () => resolve(window.L);
        script.onerror = reject;
        document.head.append(script);
    });
    return leaflet;
}

const position = point => [point.latitude, point.longitude];

const symbols = new Map(Object.entries({
    archive: "M12 6v14M3 5c4-1 7 0 9 2 2-2 5-3 9-2v13c-4-1-7 0-9 2-2-2-5-3-9-2z",
    bar: "M4 5h16l-8 9zm8 9v6m-4 0h8M7 8h10",
    beach: "M3 12a9 9 0 0 1 18 0zm9-9v17m-5 0h10",
    café: "M4 8h13v6a4 4 0 0 1-4 4H8a4 4 0 0 1-4-4zm13 1h2a2 2 0 0 1 0 4h-2M3 21h16",
    clinic: "M12 5v14M5 12h14",
    community: "M4 20v-2a4 4 0 0 1 4-4h3a4 4 0 0 1 4 4v2m1-6a4 4 0 0 1 4 4v2M12 8a3 3 0 1 1-6 0 3 3 0 0 1 6 0zm3-3a3 3 0 0 1 0 6",
    estate: "m3 11 9-7 9 7M5 10v10h14V10m-9 10v-6h4v6",
    hotel: "M5 21V3h14v18zM9 7h1m4 0h1m-6 4h1m4 0h1m-5 10v-6h4v6",
    landmark: "M12 3v18M4 6h13l3 3-3 3H4z",
    leisure: "M4 5h16v14H4zm0 7h16M8 5v14m8-14v14",
    lodging: "M3 19V8m0 7h18v4m0-4v-4h-9v4m-9-3h5v3",
    nightlife: "M10 17V6l10-2v10M10 17a3 2 0 1 1-6 0 3 2 0 0 1 6 0zm10-3a3 2 0 1 1-6 0 3 2 0 0 1 6 0z",
    reader: "M16 8a4 4 0 1 1-8 0 4 4 0 0 1 8 0zm4 12v-1a5 5 0 0 0-5-5H9a5 5 0 0 0-5 5v1z",
    shop: "M5 9h14l2 11H3zm4 0V7a3 3 0 0 1 6 0v2",
    station: "M6 17h12V6H6zm0-6h12M9 17l-2 4m8-4 2 4M9 14h1m4 0h1",
    town: "M3 20v-9h5v9m0 0V5h8v15m0 0v-8h5v8zM11 8h2m-2 4h2m-2 4h2",
    university: "m2 9 10-5 10 5-10 5zm5 3v5c3 2 7 2 10 0v-5m5-3v7",
    vista: "M2 19 8 9l4 6 3-4 7 8zm18-12a2 2 0 1 1-4 0 2 2 0 0 1 4 0z",
    waterfront: "M3 6c3-4 6 4 9 0s6 4 9 0M3 12c3-4 6 4 9 0s6 4 9 0M3 18c3-4 6 4 9 0s6 4 9 0"
}));
const defaultSymbol = "M12 21c-3-4-7-7.5-7-11a7 7 0 0 1 14 0c0 3.5-4 7-7 11zm0-8a3 3 0 1 0 0-6 3 3 0 0 0 0 6z";
const sharedSymbol = "M4 4h6v6H4zm10 0h6v6h-6zM4 14h6v6H4zm10 0h6v6h-6z";
const availability = { here: "Current place", available: "Can travel", unavailable: "Unavailable now", "no-route": "No direct route" };

function markerContent(kind) {
    const namespace = "http://www.w3.org/2000/svg";
    const svg = document.createElementNS(namespace, "svg");
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("aria-hidden", "true");
    const path = document.createElementNS(namespace, "path");
    path.setAttribute("d", kind === null ? sharedSymbol : symbols.get(kind) ?? defaultSymbol);
    svg.append(path);
    return svg;
}

export async function mount(element, model, selected, callback) {
    const L = await library();
    if (!element.isConnected || instances.has(element)) return;
    const map = L.map(element, { maxZoom: 19 });
    const bounds = model.places.map(place => position(place.point));
    if (bounds.length === 1) map.setView(bounds[0], 14);
    else map.fitBounds(bounds, { paddingTopLeft: [24, 70], paddingBottomRight: [24, 24], maxZoom: 15 });

    const layer = L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
        maxZoom: 19, referrerPolicy: "strict-origin-when-cross-origin",
        attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap contributors</a>'
    });
    let loaded = false;
    layer.on("loading", () => { loaded = false; });
    layer.on("tileload", () => { loaded = true; });
    layer.on("load", () => callback.invokeMethodAsync("SetTilesAvailable", loaded).catch(() => {}));
    layer.addTo(map);
    const line = L.polyline([], { className: "geography-route", weight: 5, opacity: 0.95 }).addTo(map);
    for (const point of model.unknownPoints ?? []) {
        const marker = L.marker(position(point), {
            zIndexOffset: 100,
            icon: L.divIcon({ className: "geography-marker geography-marker-unknown", html: "?",
                iconSize: [26, 26], iconAnchor: [13, 13], tooltipAnchor: [0, -13] })
        }).addTo(map).bindTooltip("Unknown");
        marker.getElement().setAttribute("aria-label", "Unknown");
    }
    const markers = new Map();
    const sites = new Map();
    for (const place of model.places) {
        const key = position(place.point).join(",");
        if (!sites.has(key)) sites.set(key, []);
        sites.get(key).push(place);
    }
    const selectPlace = place => {
        select(element, place.id);
        callback.invokeMethodAsync("SelectMarker", place.id).catch(() => {});
    };
    for (const places of sites.values()) {
        const place = places.find(place => place.id === model.here) ??
            places.find(place => place.availability === "available") ?? places[0];
        const title = places.length === 1 ? place.name : places.map(place => place.name).join(" / ");
        const marker = L.marker(position(place.point), {
            zIndexOffset: place.availability === "here" ? 300 : place.availability === "available" ? 200 : 0,
            icon: L.divIcon({ className: "geography-marker", html: markerContent(places.length === 1 ? place.kind : null),
                iconSize: [30, 30], iconAnchor: [15, 15], tooltipAnchor: [0, -15], popupAnchor: [0, -15] })
        }).addTo(map);
        const icon = marker.getElement();
        icon.dataset.state = place.availability;
        icon.dataset.unvisited = String(!place.visited);
        icon.setAttribute("aria-label", places.length === 1
            ? `${title}, ${availability[place.availability]}, ${place.visited ? "visited" : "unvisited"}`
            : title);
        const label = document.createElement("span");
        label.textContent = places.length === 1 ? `${title} · ${place.kind} · ${availability[place.availability]}` : title;
        marker.bindTooltip(label);
        if (places.length === 1) marker.on("click", () => selectPlace(place));
        else {
            const list = document.createElement("div");
            list.className = "geography-shared-marker";
            for (const entry of places) {
                const button = document.createElement("button");
                button.type = "button";
                button.append(markerContent(entry.kind), `${entry.name} · ${availability[entry.availability]}`);
                button.addEventListener("click", () => { marker.closePopup(); selectPlace(entry); });
                list.append(button);
            }
            marker.bindPopup(list);
            marker.on("popupopen", () => marker.closeTooltip());
        }
        for (const entry of places) markers.set(entry.id, marker);
    }
    const observer = new ResizeObserver(() => map.invalidateSize());
    observer.observe(element);
    const readerMarkers = L.layerGroup().addTo(map);
    instances.set(element, { L, map, line, markers, model, observer, readerMarkers, selectPlace });
    showReaders(element, model.readers ?? []);
    select(element, selected);
}

export function showReaders(element, readers) {
    const state = instances.get(element);
    if (!state) return;
    state.readerMarkers.clearLayers();
    const at = new Map(state.model.places.map(place => [place.id, place]));
    const groups = new Map();
    for (const reader of readers) {
        const place = at.get(reader.placeId);
        if (!place) continue;
        const key = position(place.point).join(",");
        if (!groups.has(key)) groups.set(key, []);
        groups.get(key).push({ reader, place });
    }

    for (const group of groups.values()) for (let index = 0; index < group.length; index++) {
        const { reader, place } = group[index];
        const row = Math.floor(index / 4);
        const rowSize = Math.min(4, group.length - row * 4);
        const x = (index % 4 - (rowSize - 1) / 2) * 32;
        const y = -32 - row * 32;
        const username = reader.isYou
            ? (reader.username ? `${reader.username} · You` : "You")
            : reader.username;
        const marker = state.L.marker(position(place.point), {
            zIndexOffset: reader.isYou ? 1100 : 1000,
            icon: state.L.divIcon({
                className: `geography-marker geography-reader-${reader.isYou ? "you" : "other"}`,
                html: markerContent("reader"), iconSize: [27, 27], iconAnchor: [13 - x, 13 - y],
                tooltipAnchor: [x, y - 11]
            })
        }).addTo(state.readerMarkers);
        marker.getElement().setAttribute("aria-label", `${reader.character} / ${username}`);
        const label = document.createElement("span");
        label.className = "geography-reader-label";
        const character = document.createElement("strong");
        character.textContent = reader.character;
        const name = document.createElement("small");
        name.textContent = username;
        label.append(character, name);
        marker.bindTooltip(label);
        marker.on("click", () => state.selectPlace(place));
    }
}

export function select(element, id) {
    const state = instances.get(element);
    if (!state?.markers.has(id)) return;
    const marker = state.markers.get(id);
    state.selection?.getElement()?.classList.remove("geography-marker-selected");
    marker.getElement()?.classList.add("geography-marker-selected");
    state.selection = marker;
    const journey = state.model.journeys.find(trip => trip.placeId === id);
    state.line.setLatLngs((journey?.path ?? []).map(position));
    state.map.panInside(marker.getLatLng(), { padding: [18, 24] });
}

export function unmount(element) {
    const state = instances.get(element);
    if (!state) return;
    state.observer.disconnect();
    state.map.remove();
    instances.delete(element);
}
