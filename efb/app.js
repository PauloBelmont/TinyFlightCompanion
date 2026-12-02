const BRIDGE_URL = new URLSearchParams(window.location.search).get("bridge") || "ws://127.0.0.1:8383";

const demoTelemetry = {
  aircraft: "Cessna 172 Skyhawk",
  airspeed_ias_kt: 0,
  altitude_msl_ft: 0,
  heading_mag_deg: 0,
  vertical_speed_fpm: 0,
  latitude_deg: 47.45,
  longitude_deg: -122.31,
  fuel_percent: 78,
};

const flightPlan = {
  title: "Seattle to Portland",
  departure: { icao: "KSEA", name: "Seattle-Tacoma Intl", lat: 47.45, lon: -122.31 },
  destination: { icao: "KPDX", name: "Portland Intl", lat: 45.59, lon: -122.6 },
  distance_nm: 123,
};

let checklistModels = [];
let activeChecklist = null;
let activePhase = null;
const completedChecklistItems = new Set();
let socket = null;

function setText(id, value) {
  document.getElementById(id).textContent = value;
}

function formatNumber(value, digits = 0) {
  return Number.isFinite(value) ? Math.round(value).toLocaleString("en-US", {
    minimumFractionDigits: digits,
    maximumFractionDigits: digits,
  }) : "--";
}

function formatCoordinates(latitude, longitude) {
  if (!Number.isFinite(latitude) || !Number.isFinite(longitude)) return "--";
  const lat = `${Math.abs(latitude).toFixed(2)}° ${latitude >= 0 ? "N" : "S"}`;
  const lon = `${Math.abs(longitude).toFixed(2)}° ${longitude >= 0 ? "E" : "W"}`;
  return `${lat}, ${lon}`;
}

function renderTelemetry(data) {
  if (typeof data.aircraft === "string" && data.aircraft.length > 0) {
    setText("aircraft-name", data.aircraft);
  }
  setText("airspeed", formatNumber(data.airspeed_ias_kt));
  setText("altitude", formatNumber(data.altitude_msl_ft));
  setText("heading", formatNumber(data.heading_mag_deg).padStart(3, "0"));
  setText("vertical-speed", formatNumber(data.vertical_speed_fpm));
  setText("coordinates", formatCoordinates(data.latitude_deg, data.longitude_deg));
  setText("fuel", formatNumber(data.fuel_percent));
  renderFuel(data);
  renderEngines(data);
  updateMapPosition(data);
}

function engineFlows(data) {
  return Array.isArray(data.fuel_flow_gph)
    ? data.fuel_flow_gph.map((value) => (Number.isFinite(value) ? value : null))
    : [];
}

function formatEndurance(hours) {
  if (!Number.isFinite(hours) || hours < 0) return "--";
  const totalMinutes = Math.round(hours * 60);
  return `${Math.floor(totalMinutes / 60)}h ${String(totalMinutes % 60).padStart(2, "0")}m`;
}

function renderFuel(data) {
  const gallons = Number.isFinite(data.fuel_gallons) ? data.fuel_gallons : null;
  const capacity = Number.isFinite(data.fuel_capacity_gallons) ? data.fuel_capacity_gallons : null;
  const flows = engineFlows(data).filter((value) => value !== null);
  const totalFlow = flows.length > 0 ? flows.reduce((sum, value) => sum + value, 0) : null;

  setText("fuel-gallons", formatNumber(gallons, 1));
  setText("fuel-capacity", formatNumber(capacity, 1));
  setText("fuel-flow", formatNumber(totalFlow, 1));
  setText("fuel-endurance", totalFlow !== null && totalFlow > 0.1 && gallons !== null
    ? formatEndurance(gallons / totalFlow)
    : "--");

  const percent = Number.isFinite(data.fuel_percent) ? Math.min(100, Math.max(0, data.fuel_percent)) : null;
  setText("fuel-percent-label", percent === null ? "--% remaining" : `${Math.round(percent)}% remaining`);
  document.getElementById("fuel-bar-fill").style.width = percent === null ? "0%" : `${percent}%`;
}

function renderEngines(data) {
  const flows = engineFlows(data);
  const total = flows.reduce((sum, value) => sum + (value ?? 0), 0);
  const body = document.getElementById("engines-body");
  body.replaceChildren();

  if (flows.length === 0) {
    setText("engine-count-label", "No engine data");
    const row = body.insertRow();
    row.insertCell().textContent = "--";
    row.insertCell().textContent = "--";
    row.insertCell().textContent = "--";
    return;
  }

  setText("engine-count-label", `${flows.length} ${flows.length === 1 ? "engine" : "engines"}`);
  flows.forEach((flow, index) => {
    const row = body.insertRow();
    row.insertCell().textContent = `#${index + 1}`;
    row.insertCell().textContent = flow === null ? "--" : `${formatNumber(flow, 1)} GPH`;
    const share = flow === null || total <= 0 ? null : (flow / total) * 100;
    row.insertCell().textContent = share === null ? "--" : `${Math.round(share)}%`;
  });
}

function renderFlightPlan() {
  setText("route-title", flightPlan.title);
  setText("nav-route-title", flightPlan.title);
  setText("departure-code", flightPlan.departure.icao);
  setText("departure-name", flightPlan.departure.name);
  setText("destination-code", flightPlan.destination.icao);
  setText("destination-name", flightPlan.destination.name);
  setText("route-distance", `${flightPlan.distance_nm} NM`);
  setText("nav-departure", flightPlan.departure.icao);
  setText("nav-destination", flightPlan.destination.icao);
  setText("table-departure", flightPlan.departure.icao);
  setText("table-destination", flightPlan.destination.icao);
  setText("table-distance", `${flightPlan.distance_nm} NM`);
}

function setConnectionStatus(bridgeOnline, simOnline, message, connecting = false) {
  const dot = document.getElementById("connection-dot");
  dot.classList.toggle("connected", simOnline);
  document.getElementById("connection-label").textContent = connecting ? "CONNECTING..." : simOnline ? "MSFS CONNECTED" : bridgeOnline ? "BRIDGE ONLINE" : "DEMO DATA";
  document.getElementById("connection-button").textContent = connecting ? "Cancel connection" : bridgeOnline ? "Disconnect" : "Connect to MSFS";
  document.getElementById("data-mode").textContent = connecting ? "CONNECTING" : simOnline ? "LIVE" : bridgeOnline ? "BRIDGE" : "DEMO";
  document.getElementById("sim-status").textContent = message;
  document.getElementById("system-state").textContent = simOnline ? "CONNECTED" : bridgeOnline ? "BRIDGE" : "STANDBY";
  document.getElementById("gps-status").textContent = simOnline ? "Receiving simulator position" : "Waiting for simulator";
  document.getElementById("gps-state").textContent = simOnline ? "LIVE" : bridgeOnline ? "WAITING" : "DEMO";
}

function connectToBridge() {
  setConnectionStatus(false, false, `Connecting to ${BRIDGE_URL}`, true);
  const nextSocket = new WebSocket(BRIDGE_URL);
  socket = nextSocket;

  nextSocket.addEventListener("open", () => {
    if (socket !== nextSocket) return;
    setConnectionStatus(true, false, "Bridge connected; waiting for simulator");
  });

  nextSocket.addEventListener("message", (event) => {
    if (socket !== nextSocket) return;
    let message;
    try {
      message = JSON.parse(event.data);
    } catch {
      setText("sim-status", "Bridge sent invalid JSON");
      return;
    }

    if (message?.type === "telemetry" && message.data && typeof message.data === "object") {
      renderTelemetry(message.data);
      setConnectionStatus(true, true, "Receiving live simulator telemetry");
    } else if (message?.type === "status" && typeof message.connected === "boolean") {
      setConnectionStatus(true, message.connected, message.connected ? "Simulator connected" : "Simulator disconnected");
    }
  });

  nextSocket.addEventListener("error", () => {
    if (socket !== nextSocket) return;
    socket = null;
    setConnectionStatus(false, false, "Bridge connection failed; demo data remains available");
  });

  nextSocket.addEventListener("close", () => {
    if (socket !== nextSocket) return;
    socket = null;
    setConnectionStatus(false, false, "Bridge disconnected; demo data remains available");
  });
}

document.querySelectorAll(".tab").forEach((tab) => {
  tab.addEventListener("click", () => showView(tab.dataset.view));
});

document.querySelectorAll("[data-goto]").forEach((button) => {
  button.addEventListener("click", () => showView(button.dataset.goto));
});

function showView(name) {
  document.querySelectorAll(".tab").forEach((tab) => {
    const active = tab.dataset.view === name;
    tab.classList.toggle("active", active);
    tab.setAttribute("aria-selected", String(active));
  });
  document.querySelectorAll(".view").forEach((view) => {
    view.hidden = view.id !== `${name}-view`;
  });
  if (name === "map") {
    ensureMap();
    map.invalidateSize();
    redrawMap();
  }
}

// --- Map (Leaflet) ---------------------------------------------------------

const MAX_TRAIL_POINTS = 300;
const MIN_TRAIL_STEP_DEG = 0.00005;
let map = null;
let aircraftMarker = null;
let trailLine = null;
let trailPoints = [];
let currentPosition = null;
let currentHeading = 0;

function aircraftIconHtml(heading) {
  return `<div class="aircraft-icon" style="transform: rotate(${heading}deg)">` +
    `<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 2 L20 21 L12 17 L4 21 Z"/></svg></div>`;
}

function ensureMap() {
  if (map) return;
  if (typeof L === "undefined") {
    setText("map-position", "Map library not loaded");
    return;
  }
  map = L.map("map", { zoomControl: true, attributionControl: true }).setView([45.5, -122.4], 9);
  L.tileLayer("https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png", {
    maxZoom: 18,
    attribution: "&copy; OpenStreetMap contributors",
  }).addTo(map);

  for (const airport of [flightPlan.departure, flightPlan.destination]) {
    L.circleMarker([airport.lat, airport.lon], { radius: 6, color: "#e8edf0", weight: 2, fillOpacity: .3 })
      .bindTooltip(airport.icao)
      .addTo(map);
  }

  trailLine = L.polyline([], { color: "#7fd8b0", weight: 3, opacity: .85 }).addTo(map);
  aircraftMarker = L.marker([0, 0], {
    icon: L.divIcon({ className: "", html: aircraftIconHtml(0), iconSize: [28, 28], iconAnchor: [14, 14] }),
    interactive: false,
    keyboard: false,
  });
}

function updateMapPosition(data) {
  const lat = data.latitude_deg;
  const lon = data.longitude_deg;
  if (!Number.isFinite(lat) || !Number.isFinite(lon)) return;

  currentPosition = [lat, lon];
  currentHeading = Number.isFinite(data.heading_mag_deg) ? data.heading_mag_deg : currentHeading;

  const last = trailPoints[trailPoints.length - 1];
  if (!last || Math.abs(last[0] - lat) > MIN_TRAIL_STEP_DEG || Math.abs(last[1] - lon) > MIN_TRAIL_STEP_DEG) {
    trailPoints.push([lat, lon]);
    if (trailPoints.length > MAX_TRAIL_POINTS) trailPoints.shift();
  }

  setText("map-position", formatCoordinates(lat, lon));
  setText("map-trail-count", `${trailPoints.length} PTS`);
  if (map) redrawMap();
}

function redrawMap() {
  if (!map || !currentPosition) return;

  aircraftMarker.setLatLng(currentPosition);
  if (!map.hasLayer(aircraftMarker)) aircraftMarker.addTo(map);
  const element = aircraftMarker.getElement()?.querySelector(".aircraft-icon");
  if (element) element.style.transform = `rotate(${currentHeading}deg)`;

  trailLine.setLatLngs(trailPoints);
  if (!map.getBounds().contains(currentPosition)) {
    map.panTo(currentPosition, { animate: false });
  }
}

function validateChecklistModels(models) {
  if (!Array.isArray(models) || models.length === 0) {
    throw new Error("Checklist model data must contain at least one aircraft.");
  }

  const modelIds = new Set();
  for (const model of models) {
    if (!model || typeof model.id !== "string" || typeof model.name !== "string" ||
        typeof model.description !== "string" || !Array.isArray(model.phases) || model.phases.length === 0) {
      throw new Error("Each aircraft checklist needs an id, name, description, and one or more phases.");
    }
    if (modelIds.has(model.id)) throw new Error(`Duplicate aircraft checklist id: ${model.id}`);
    modelIds.add(model.id);

    const phaseIds = new Set();
    for (const phase of model.phases) {
      if (!phase || typeof phase.id !== "string" || typeof phase.title !== "string" ||
          !Array.isArray(phase.items) || phase.items.length === 0) {
        throw new Error(`Each phase in ${model.name} needs an id, title, and one or more checklist items.`);
      }
      if (phaseIds.has(phase.id)) throw new Error(`Duplicate phase id in ${model.name}: ${phase.id}`);
      phaseIds.add(phase.id);

      const itemIds = new Set();
      for (const item of phase.items) {
        if (!item || typeof item.id !== "string" || typeof item.label !== "string" || typeof item.detail !== "string") {
          throw new Error(`Each checklist item in ${model.name} / ${phase.title} needs an id, label, and detail.`);
        }
        if (itemIds.has(item.id)) throw new Error(`Duplicate item id in ${model.name} / ${phase.title}: ${item.id}`);
        itemIds.add(item.id);
      }
    }
  }
}

function checklistItemKey(model, phase, item) {
  return `${model.id}:${phase.id}:${item.id}`;
}

function updateChecklistProgress() {
  if (!activeChecklist || !activePhase) return;
  const phaseKeys = activePhase.items.map((item) => checklistItemKey(activeChecklist, activePhase, item));
  const profileKeys = activeChecklist.phases.flatMap((phase) =>
    phase.items.map((item) => checklistItemKey(activeChecklist, phase, item)));
  const phaseDone = phaseKeys.filter((key) => completedChecklistItems.has(key)).length;
  const profileDone = profileKeys.filter((key) => completedChecklistItems.has(key)).length;
  setText("checklist-count", `${profileDone}/${profileKeys.length}`);
  setText("checklist-progress", `PHASE ${phaseDone}/${phaseKeys.length} · TOTAL ${profileDone}/${profileKeys.length}`);
}

function renderChecklistItems() {
  const container = document.getElementById("checklist-items");
  const buttons = activePhase.items.map((item) => {
    const key = checklistItemKey(activeChecklist, activePhase, item);
    const button = document.createElement("button");
    button.className = "checklist-item";
    button.type = "button";
    button.setAttribute("aria-pressed", String(completedChecklistItems.has(key)));

    const box = document.createElement("span");
    box.className = "check-box";
    box.setAttribute("aria-hidden", "true");

    const copy = document.createElement("span");
    const label = document.createElement("strong");
    label.textContent = item.label;
    const detail = document.createElement("small");
    detail.textContent = item.detail;
    copy.append(label, detail);
    button.append(box, copy);
    button.addEventListener("click", () => {
      if (completedChecklistItems.has(key)) {
        completedChecklistItems.delete(key);
      } else {
        completedChecklistItems.add(key);
      }
      button.setAttribute("aria-pressed", String(completedChecklistItems.has(key)));
      updateChecklistProgress();
    });
    return button;
  });
  container.replaceChildren(...buttons);
  setText("checklist-title", activePhase.title);
  setText("checklist-description", `${activeChecklist.name} · ${activeChecklist.description}`);
  updateChecklistProgress();
}

function populateChecklistPhases() {
  const phaseSelect = document.getElementById("checklist-phase");
  const options = activeChecklist.phases.map((phase) => {
    const option = document.createElement("option");
    option.value = phase.id;
    option.textContent = phase.title;
    return option;
  });
  phaseSelect.replaceChildren(...options);
  activePhase = activeChecklist.phases[0];
  renderChecklistItems();
}

function initializeChecklistControls(models) {
  checklistModels = models;
  const aircraftSelect = document.getElementById("checklist-aircraft");
  const options = checklistModels.map((model) => {
    const option = document.createElement("option");
    option.value = model.id;
    option.textContent = model.name;
    return option;
  });
  aircraftSelect.replaceChildren(...options);
  activeChecklist = checklistModels[0];
  populateChecklistPhases();

  aircraftSelect.addEventListener("change", () => {
    activeChecklist = checklistModels.find((model) => model.id === aircraftSelect.value);
    populateChecklistPhases();
  });
  document.getElementById("checklist-phase").addEventListener("change", (event) => {
    activePhase = activeChecklist.phases.find((phase) => phase.id === event.target.value);
    renderChecklistItems();
  });
}

async function loadChecklistModels() {
  try {
    const response = await fetch("./data/checklist_models.txt");
    if (!response.ok) throw new Error(`Checklist data request failed (${response.status}).`);
    const models = await response.json();
    validateChecklistModels(models);
    initializeChecklistControls(models);
  } catch (error) {
    const message = error instanceof Error ? error.message : String(error);
    console.error("Could not load aircraft checklist models.", error);
    const errorElement = document.getElementById("checklist-error");
    errorElement.textContent = `Could not load aircraft checklists: ${message}`;
    errorElement.hidden = false;
    document.getElementById("checklist-controls").hidden = true;
  }
}

document.getElementById("connection-button").addEventListener("click", () => {
  if (socket) {
    socket.close();
    socket = null;
    setConnectionStatus(false, false, "Disconnected; demo data remains available");
  } else {
    connectToBridge();
  }
});

renderFlightPlan();
renderTelemetry(demoTelemetry);
loadChecklistModels();
