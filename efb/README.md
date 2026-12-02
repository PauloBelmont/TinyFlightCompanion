# Waypoint EFB

A lightweight, responsive electronic flight bag starter for Microsoft Flight Simulator 2020. The frontend is dependency-free and can run in any modern browser. It includes a flight overview, navigation log, aircraft-and-phase based checklists, sample telemetry, and a WebSocket interface for a local SimConnect bridge.

## Run locally

From this directory, start a static web server:

```powershell
python -m http.server 8000
```

Open [http://localhost:8000](http://localhost:8000). The app starts in demo mode and does not require the simulator or a bridge.

## MSFS 2020 telemetry connection

A browser cannot access SimConnect directly. Run a local bridge on the simulator PC that reads SimConnect and exposes a WebSocket endpoint. The app expects `ws://127.0.0.1:8383` by default; override it with the `bridge` query parameter, for example:

```text
http://localhost:8000/?bridge=ws://127.0.0.1:9000
```

After starting the bridge, select **Connect to MSFS**. Send JSON messages in either of these forms:

```json
{
  "type": "telemetry",
  "data": {
    "aircraft": "Cessna 172 Skyhawk",
    "airspeed_ias_kt": 112,
    "altitude_msl_ft": 5500,
    "heading_mag_deg": 184,
    "vertical_speed_fpm": 250,
    "latitude_deg": 47.45,
    "longitude_deg": -122.31,
    "fuel_percent": 78
  }
}
```

```json
{
  "type": "status",
  "connected": true
}
```

Telemetry values use knots, feet, degrees, feet per minute, decimal degrees, and percent respectively. The bridge should send `telemetry` messages as values change and a `status` message when simulator connectivity changes. Missing numeric values display as `--`.

Aircraft checklist profiles and phases are stored as JSON in `data/checklist_models.txt`. Add or edit a profile there to customize aircraft names, phases, prompts, and descriptions. The provided checklists are generic simulator templates, not verified or copied from aircraft manuals; they are not approved for real-world flight.

The flight plan is sample data defined near the top of `app.js`. No flight-plan import, weather service, or SimConnect bridge is included yet.
