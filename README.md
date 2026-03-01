# Helsinki Dashboard

A personal terminal-style dashboard that shows Helsinki weather, public transport departures and Google Calendar events in a retro amber-on-black UI.

## Features

- **Weather** — current temperature and feels-like from the Finnish Meteorological Institute (FMI), using FMI's own formula
- **Bus departures** — real-time and scheduled departures for a configured HSL stop via the Digitransit API
- **Flag days** — Finnish flag day indicator when applicable
- **Google Calendar** — upcoming events across all your selected calendars after signing in with Google
- Auto-refreshes every 5 minutes

## Architecture

```
frontend/          Static web app (HTML + CSS + JS, no framework)
api/               Azure Functions (.NET 8 isolated worker)
  Services/
    FmiWeatherService.cs   FMI WFS open data + FMI feelsLike formula
    WeatherService.cs      FMI WFS open data + wind chill (alternative)
    TransportService.cs    Digitransit GraphQL API
    FlagDayService.cs      Built-in Finnish flag day list
    CalendarService.cs     Google Calendar API v3 (all selected calendars)
.github/workflows/ GitHub Actions — deploy to Azure on push to main
```

## Local development

### Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download)
- [Azure Functions Core Tools v4](https://learn.microsoft.com/azure/azure-functions/functions-run-local)
- A [Digitransit API key](https://digitransit.fi/en/developers/api-registration/)

### Backend

Create `api/local.settings.json`:

```json
{
  "IsEncrypted": false,
  "Values": {
    "AzureWebJobsStorage": "UseDevelopmentStorage=true",
    "FUNCTIONS_WORKER_RUNTIME": "dotnet-isolated",
    "DIGITRANSIT_API_KEY": "<your-key>",
    "BUS_STOP_ID": "HSL:1352148",
    "BUS_LINE": "67",
    "BUS_HEADSIGN": "Rautatientori via Maunula",
    "BUS_DEPARTURES_COUNT": "5",
    "WEATHER_PLACE": "101009"
  },
  "Host": { "CORS": "*" }
}
```

`WEATHER_PLACE` is an FMI station ID (numeric) or a place name such as `Helsinki`.

```bash
cd api
func start
# API runs at http://localhost:7071/api
```

### Frontend

Open `frontend/index.html` with a local server (e.g. VS Code Live Server on port 5500).
Set `window.API_BASE` in `index.html` if your functions port differs from `7071`.

### Google Calendar (optional)

1. Go to [Google Cloud Console](https://console.cloud.google.com) and enable the **Google Calendar API**
2. Create an **OAuth 2.0 Client ID** (Web application)
   - Authorised JavaScript origins: `http://localhost:5500` and your production URL
3. Set `window.GOOGLE_CLIENT_ID` in `frontend/index.html` to your Client ID
4. Add yourself as a test user under **Google Auth Platform → Audience**

## Deployment to Azure

### Azure resources needed

| Resource | Purpose |
|---|---|
| Azure Function App (.NET 8 isolated) | Backend API |
| Azure Static Web App | Frontend hosting |

### GitHub Actions secrets

Add these secrets to your GitHub repository (`Settings → Secrets → Actions`):

| Secret | How to get it |
|---|---|
| `AZURE_FUNCTIONAPP_PUBLISH_PROFILE` | Function App → Overview → **Get publish profile** |
| `AZURE_STATIC_WEB_APPS_API_TOKEN` | Static Web App → Manage deployment token |

Push to `main` to trigger automatic deployment.

### Azure Function App settings

Set these application settings in your Function App (equivalent to `local.settings.json`):

```
DIGITRANSIT_API_KEY
BUS_STOP_ID
BUS_LINE
BUS_HEADSIGN
BUS_DEPARTURES_COUNT
WEATHER_PLACE
```

### Static Web App

Update `window.API_BASE` in `frontend/index.html` to point to your deployed Function App URL, and update `window.GOOGLE_CLIENT_ID` with your OAuth Client ID.
