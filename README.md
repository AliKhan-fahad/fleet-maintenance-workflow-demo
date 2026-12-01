# Dispatch Operations Demo

An original ASP.NET Core API for fictional incident intake, unit assignment, and dashboard summaries. This demo uses in-memory data and has no connection to a real dispatch system.

## Run

Requires .NET 9 SDK. Run dotnet run from this folder, then use the URL printed by the application.

## API

| Method | Route | Purpose |
| --- | --- | --- |
| GET | /health | Health check |
| GET | /api/units | List fictional units |
| GET | /api/incidents | List incidents |
| POST | /api/incidents | Create an incident |
| POST | /api/incidents/{id}/assign | Assign an available unit |
| GET | /api/dashboard | View counts by state and priority |

Example create request: {"area":"North District","category":"Road assistance","priority":"high"}.

## Scope

This is a portfolio sample written from scratch with fictional data. It contains no employer code, operational data, or production integrations.
