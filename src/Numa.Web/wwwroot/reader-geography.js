const instances = new WeakMap();
const pending = new WeakMap();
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

// Leaflet's default keyboard handler opens popups but does not activate a
// marker's click callback. Give all pins the same button behavior.
function keyboard(marker) {
    const icon = marker.getElement();
    icon.addEventListener("keydown", event => {
        if (event.key !== "Enter" && event.key !== " ") return;
        event.preventDefault();
        event.stopPropagation();
        if (!event.repeat) marker.fire("click", { originalEvent: event, latlng: marker.getLatLng() });
    });
    return icon;
}

function mapTools(L, map, here, unknown, fitAll) {
    const controls = L.control({ position: "topright" });
    controls.onAdd = () => {
        const group = L.DomUtil.create("div", "geography-tools");
        L.DomEvent.disableClickPropagation(group);
        const add = (name, action) => {
            const button = document.createElement("button");
            button.type = "button";
            button.textContent = name;
            button.addEventListener("click", action);
            group.append(button);
        };
        const locate = marker => {
            map.setView(marker.getLatLng(), Math.max(map.getZoom(), 16), { animate: false });
            marker.getElement().focus({ preventScroll: true });
        };
        if (here) add("Find me", () => { map.closePopup(); locate(here); });
        if (unknown.length) {
            let next = 0;
            add("Next unknown", () => {
                const marker = unknown[next++ % unknown.length];
                locate(marker);
                marker.openPopup();
            });
        }
        add("All places", () => { map.closePopup(); fitAll(); });
        return group;
    };
    controls.addTo(map);
}

function nearby(L, here, places, hints) {
    const origin = L.latLng(position(here.point));
    const distance = point => origin.distanceTo(point);
    const closest = (a, b) => distance(a) - distance(b);
    hints.sort(closest);
    const named = places.map(place => position(place.point));
    const reachable = places.filter(place => place.availability === "available")
        .map(place => position(place.point)).sort(closest);
    const points = [...named, ...hints].sort(closest);
    // Keep the immediate neighbourhood in view even if a known place is a
    // train ride away. The overview and destination list still include it.
    const nearest = points.find(point => distance(point) > 0) ?? points[0];
    const radius = Math.max(150, Math.min(distance(nearest) * 4, distance(points[Math.min(5, points.length - 1)]) * 1.3));
    return points.filter(point => distance(point) <= radius || point === hints[0] ||
        reachable.length && point[0] === reachable[0][0] && point[1] === reachable[0][1]);
}

// Keep marker coordinates and journey paths exact. In a crowded block, move
// just the icon and connect it to its location with a short line.
const spacing = 34;
const offsets = [];
for (let x = -5; x <= 5; x++) for (let y = -5; y <= 5; y++)
    offsets.push([x * spacing, y * spacing]);
offsets.sort(([x,y], [u,v]) => x*x + y*y - u*u - v*v);

function arrangePins(state) {
    const { map, element, pins, leaders, readerMarkers } = state;
    const size = map.getSize();
    if (!size.x || !size.y) return;
    const cells = new Map(), boxes = [], lines = [], names = [];
    const covered = (x, y, w, h) => boxes.some(b => x < b.x+b.w && b.x < x+w && y < b.y+b.h && b.y < y+h);
    const cell = v => Math.floor(v / spacing);
    function reserve(x, y) {
        cells.set(cell(x) + "," + cell(y), {x, y});
        boxes.push({x:x-17, y:y-17, w:34, h:34});
    }
    function free(x, y) {
        if (x < 17 || x > size.x-17 || y < 17 || y > size.y-24) return false;
        if (y < 82 && x < 58 || y < 66 && x > size.x-274) return false;
        if (cells.has(cell(x) + "," + cell(y))) return false;
        for (let i = cell(x)-1; i <= cell(x)+1; i++) for (let j = cell(y)-1; j <= cell(y)+1; j++) {
            const p = cells.get(i + "," + j);
            if (p && (p.x-x)**2 + (p.y-y)**2 < 31**2) return false;
        }
        return true;
    }
    readerMarkers.eachLayer(marker => {
        const point = map.latLngToContainerPoint(marker.getLatLng());
        const [x,y] = marker.options.icon.options.iconAnchor;
        reserve(point.x+13-x, point.y+13-y);
    });
    for (const {marker, name, label} of pins) {
        const icon = marker.getElement();
        const point = map.latLngToContainerPoint(marker.getLatLng());
        const visible = point.x >= 0 && point.x <= size.x && point.y >= 0 && point.y <= size.y;
        const offset = visible && offsets.find(([x,y]) => free(point.x+x, point.y+y));
        const [dx,dy] = offset || [0,0];
        const radius = marker.options.icon.options.iconSize[0] / 2;
        icon.style.translate = dx || dy ? `${dx}px ${dy}px` : "";
        marker.options.icon.options.tooltipAnchor = [dx,dy-radius];
        marker.options.icon.options.popupAnchor = [dx,dy-radius];
        if (label) label.hidden = true;
        if (!visible) continue;
        const end = point.add([dx,dy]);
        reserve(end.x,end.y);
        if (dx || dy) lines.push([marker.getLatLng(), map.containerPointToLatLng(end)]);
        if (label && names.length < 24) names.push({name, label, end});
    }
    leaders.setLatLngs(lines);
    if (!element.classList.contains("geography-grid")) return;
    // Label the current and reachable places first. Omit crowded labels,
    // never a pin or the accessible name on its button.
    for (const {name, label, end} of names) {
        const w = Math.min(175, name.length * 7 + 18, size.x-46);
        const h = 25;
        for (const [x,y] of [[19,-12],[-w-19,-12],[-w/2,19],[-w/2,-h-19]]) {
            const left = end.x+x, top = end.y+y;
            if (left < 4 || top < 58 || left+w > size.x-4 || top+h > size.y-27 || covered(left,top,w,h)) continue;
            label.style.cssText = `width:${w}px;left:${x+13}px;top:${y+13}px`;
            label.hidden = false;
            boxes.push({x:left,y:top,w,h});
            break;
        }
    }
}

export async function mount(element, model, callback, inMapDialog = false, streetTiles = true) {
    const request = {};
    pending.set(element, request);
    const L = await library();
    if (pending.get(element) !== request) return;
    pending.delete(element);
    if (!element.isConnected || instances.has(element)) return;
    const map = L.map(element, { maxZoom: 19 });
    // Offset reader icons can share a coordinate. Keep their labels and those
    // of pins near a panned edge inside the canvas without moving the map.
    map.on("tooltipopen", ({ tooltip }) => {
        const label = tooltip.getElement();
        label.style.translate = "";
        const box = label.getBoundingClientRect();
        const frame = element.getBoundingClientRect();
        const dx = Math.max(frame.left + 4 - box.left, Math.min(0, frame.right - 4 - box.right));
        const dy = Math.max(frame.top + 4 - box.top, Math.min(0, frame.bottom - 4 - box.bottom));
        label.style.translate = `${dx}px ${dy}px`;
    });
    const bounds = model.places.map(place => position(place.point));
    const hints = (model.unknownPoints ?? []).map(position);
    const here = model.places.find(p => p.id === model.here);
    const fit = points => {
        if (points.length === 1) map.setView(points[0], 14, { animate: false });
        else map.fitBounds(points, { paddingTopLeft: [26, 72], paddingBottomRight: [26, 32], maxZoom: 17, animate: false });
    };
    const initial = inMapDialog && here ? nearby(L, here, model.places, hints) : bounds.length ? bounds : hints;
    fit(initial);

    const layer = L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
        maxZoom: 19, referrerPolicy: "strict-origin-when-cross-origin",
        attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap contributors</a>'
    });
    // The local view has no inferred streets. Only the edition's eligible
    // path vertices and disclosed coordinates are available before tiles load.
    element.classList.add("geography-grid");
    const paths = (model.journeys ?? []).filter(j => j.path?.length > 1).slice(0, 32)
        .map(j => j.path.map(position));
    if (paths.length) L.polyline(paths, {className:"geography-paths", interactive:false, weight:2}).addTo(map);
    L.control.scale({ imperial: false, maxWidth: 85 }).addTo(map);
    let loaded = false;
    layer.on("loading", () => { loaded = false; });
    layer.on("tileload", () => { loaded = true; });
    layer.on("load", () => {
        const state = instances.get(element);
        if (state?.map !== map) return;
        element.classList.toggle("geography-grid", !loaded);
        if (!loaded && inMapDialog) arrangePins(state);
        callback.invokeMethodAsync("SetTilesAvailable", loaded).catch(() => {});
    });
    if (streetTiles) layer.addTo(map);
    const references = L.polyline([], { className: "geography-reference", weight: 3, dashArray: "7 7",
        interactive: false }).addTo(map);
    const line = L.polyline([], { className: "geography-route", weight: 5, opacity: 0.95, interactive: false }).addTo(map);
    const pins = [], unknown = [];
    for (const point of hints) {
        const marker = L.marker(point, {
            zIndexOffset: unknown.length === 0 ? 230 : 100, riseOnHover: true,
            icon: L.divIcon({ className: "geography-marker geography-marker-unknown", html: "?",
                iconSize: [26, 26], iconAnchor: [13, 13], tooltipAnchor: [0, -13], popupAnchor: [0, -13] })
        }).addTo(map).bindTooltip("Unknown");
        marker.bindPopup("<strong>Undiscovered place</strong><p>Keep reading to learn what is here. This pin has no journey yet.</p>");
        marker.on("popupopen", () => marker.closeTooltip());
        keyboard(marker).setAttribute("aria-label", "Unknown");
        pins.push({ marker, priority: unknown.length === 0 ? 2 : 4 });
        unknown.push(marker);
    }
    const journeys = new Map();
    for (const trip of model.journeys ?? []) {
        if (!journeys.has(trip.placeId)) journeys.set(trip.placeId, []);
        journeys.get(trip.placeId).push(trip);
    }
    const describe = place => {
        const trips = journeys.get(place.id);
        if (!inMapDialog || !trips?.length) return availability[place.availability];
        return trips.length === 1 ? `View journey · ${trips[0].minutes} min` : "View journeys";
    };
    const markers = new Map();
    const sites = new Map();
    for (const place of model.places) {
        const key = position(place.point).join(",");
        if (!sites.has(key)) sites.set(key, []);
        sites.get(key).push(place);
    }
    const selectPlace = place => {
        if (instances.get(element)?.map !== map || !element.isConnected || !element.clientWidth) return;
        // The server resolves this place against the current reading. A
        // co-located group or multiple journeys requires an explicit choice.
        if (inMapDialog && !journeys.has(place.id)) {
            const box = document.createElement("div");
            const name = document.createElement("strong");
            name.textContent = place.name;
            const note = document.createElement("p");
            note.textContent = place.timing ?? (place.id === model.here ? "You are here." :
                place.availability === "unavailable" ? "The journey is unavailable right now." :
                "There is no direct journey from your current location.");
            box.append(name, note);
            map.openPopup(box, position(place.point), { offset: markers.get(place.id).options.icon.options.popupAnchor });
        }
        callback.invokeMethodAsync("SelectMarker", place.id).catch(() => {});
    };
    for (const places of sites.values()) {
        const place = places.find(place => place.id === model.here) ??
            places.find(place => place.availability === "available") ?? places[0];
        const title = places.length === 1 ? place.name : places.map(place => place.name).join(" / ");
        const marker = L.marker(position(place.point), {
            zIndexOffset: place.availability === "here" ? 300 : place.availability === "available" ? 200 : 0, riseOnHover: true,
            icon: L.divIcon({ className: "geography-marker", html: markerContent(places.length === 1 ? place.kind : null),
                iconSize: [30, 30], iconAnchor: [15, 15], tooltipAnchor: [0, -15], popupAnchor: [0, -15] })
        }).addTo(map);
        const icon = keyboard(marker);
        if (inMapDialog) {
            const caption = document.createElement("span");
            caption.className = "geography-pin-label";
            caption.setAttribute("aria-hidden", "true");
            caption.textContent = place.name;
            icon.append(caption);
            pins.push({ marker, name:place.name, label:caption,
                priority:place.id === model.here ? 0 : place.availability === "available" ? 1 : 3 });
        }
        icon.dataset.state = place.availability;
        icon.dataset.unvisited = String(!place.visited);
        icon.setAttribute("aria-label", places.length === 1
            ? `${title}, ${describe(place)}, ${place.visited ? "visited" : "unvisited"}`
            : title);
        const label = document.createElement("span");
        label.textContent = places.length === 1 ? `${title} · ${place.kind} · ${describe(place)}` : title;
        marker.bindTooltip(label);
        if (places.length === 1) marker.on("click", () => selectPlace(place));
        else {
            const list = document.createElement("div");
            list.className = "geography-shared-marker";
            for (const entry of places) {
                const button = document.createElement("button");
                button.type = "button";
                button.append(markerContent(entry.kind), `${entry.name} · ${describe(entry)}`);
                button.addEventListener("click", () => { marker.closePopup(); selectPlace(entry); });
                list.append(button);
            }
            marker.bindPopup(list);
            marker.on("popupopen", () => marker.closeTooltip());
        }
        for (const entry of places) markers.set(entry.id, marker);
    }
    if (inMapDialog) mapTools(L, map, markers.get(model.here), unknown, () => fit([...bounds, ...hints]));
    const leaders = L.polyline([], { className:"geography-leaders", interactive:false, weight:1.5 }).addTo(map);
    let needsFit = !element.clientWidth || !element.clientHeight;
    const observer = new ResizeObserver(() => {
        map.invalidateSize();
        if (needsFit && element.clientWidth && element.clientHeight) {
            needsFit = false;
            fit(initial);
        }
    });
    observer.observe(element);
    const readerMarkers = L.layerGroup().addTo(map);
    const inspect = id => {
        if (instances.get(element)?.map === map && element.isConnected && element.clientWidth)
            callback.invokeMethodAsync("InspectMarker", id).catch(() => {});
    };
    const state = { L, map, line, references, markers, model, observer, readerMarkers, inspect, element, leaders, pins };
    instances.set(element, state);
    if (inMapDialog) {
        pins.sort((a,b) => a.priority - b.priority);
        map.on("moveend resize", () => arrangePins(state));
    }
    showReaders(element, model.readers ?? []);
}

export function showReaders(element, readers) {
    const state = instances.get(element);
    if (!state) return;
    state.readerMarkers.clearLayers();
    const at = new Map(state.model.places.map(place => [place.id, place]));
    const groups = new Map();
    // The server supplies only witnessed positions. A character marker is
    // always informational, including at a currently reachable destination.
    const occupants = [
        ...readers,
        ...(state.model.peopleHere ?? []).map(character => ({ placeId: state.model.here, character, present: true })),
        ...(state.model.lastSeen ?? []).map(entry => ({ ...entry, historical: true }))
    ];
    for (const reader of occupants) {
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
        const username = reader.present ? "Present" :
            reader.historical ? `Last seen · Chapter ${reader.chapter}` :
            reader.isYou ? (reader.username ? `${reader.username} · You` : "You") : reader.username;
        const style = reader.present ? "character-here" : reader.historical ? "character-seen" :
            reader.isYou ? "reader-you" : "reader-other";
        const marker = state.L.marker(position(place.point), {
            zIndexOffset: reader.isYou ? 1100 : 1000,
            icon: state.L.divIcon({
                className: `geography-marker geography-${style}`,
                html: markerContent("reader"), iconSize: [27, 27], iconAnchor: [13 - x, 13 - y],
                tooltipAnchor: [x, y - 11]
            })
        }).addTo(state.readerMarkers);
        keyboard(marker).setAttribute("aria-label", `${reader.character} / ${username}`);
        const label = document.createElement("span");
        label.className = "geography-reader-label";
        const character = document.createElement("strong");
        character.textContent = reader.character;
        const name = document.createElement("small");
        name.textContent = username;
        label.append(character, name);
        marker.bindTooltip(label);
        marker.on("click", () => state.inspect(place.id));
    }
    if (state.pins.some(pin => pin.label)) arrangePins(state);
}

export function select(element, id, action) {
    const state = instances.get(element);
    if (!state) return;
    state.selection?.getElement()?.classList.remove("geography-marker-selected");
    const marker = state.markers.get(id);
    state.selection = marker;
    if (!marker) {
        state.line.setLatLngs([]);
        state.references.setLatLngs([]);
        return;
    }
    marker.getElement()?.classList.add("geography-marker-selected");
    const journey = (state.model.journeys ?? []).find(trip => trip.placeId === id && trip.actionId === action);
    const reference = [];
    for (const link of state.model.connections ?? []) {
        if (link.from !== id && link.to !== id) continue;
        const from = state.markers.get(link.from), to = state.markers.get(link.to);
        if (!from || !to) continue;
        reference.push(link.path?.length > 1 ? link.path.map(position) : [from.getLatLng(), to.getLatLng()]);
    }
    state.references.setLatLngs(reference);
    state.line.setLatLngs((journey?.path ?? []).map(position));
    state.map.panInside(marker.getLatLng(), { padding: [18, 24] });
}

export function unmount(element) {
    pending.delete(element);
    const state = instances.get(element);
    if (!state) return;
    state.observer.disconnect();
    state.map.remove();
    instances.delete(element);
}
