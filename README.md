# Fleet Maintenance Workflow Demo

A compact, original ASP.NET Core API that models a vehicle work order from Fleet approval through inspection, workshop processing, parts reconciliation, handover, and closure. It focuses on **business invariants**, state transitions, and auditability rather than a large user interface.

> **Independent portfolio work.** My work at Sindh Integrated Emergency & Health Services includes fleet work order and job card workflows. This repository is a fresh implementation with fictional vehicles and simplified rules. It contains no SIEHS code, schema, data, configuration, or workflow definitions.

**Professional context:** The fleet modules I worked on use ASP.NET MVC/Web API, C#, EF6, SQL Server, jQuery, and Bootstrap. My contributions include approval routing, scored inspections, workshop processing, parts requisition and returns, handover validation, reporting, and audit history. The runnable demo below uses a different, intentionally smaller implementation.

## Implemented stack and architecture

| Layer | Implementation |
| --- | --- |
| HTTP | .NET 9 ASP.NET Core minimal API |
| Domain | `FleetWorkflow.cs`: work order aggregate, transition rules, parts accounting, audit events |
| Storage | In-memory concurrent dictionary; per-order lock makes each transition atomic |
| Tests | xUnit domain tests for stock reconciliation, role routing, evidence, and hold/resume |

```mermaid
flowchart LR
  Client[REST client] --> API[ASP.NET Core endpoints]
  API --> Order[WorkOrder aggregate]
  Order --> Rules[Transition and stock rules]
  Order --> Audit[Versioned audit events]
  API --> Memory[In-memory order store]
```

The API is a **single service**, not a distributed microservice system. SQL persistence, identity-based authorization, document storage, and notifications are intentionally outside this runnable sample. The `Role` field demonstrates routing rules; it is **not an authentication mechanism**.

## Workflow and invariants

```mermaid
stateDiagram-v2
  [*] --> PendingApproval
  PendingApproval --> AwaitingInspection: Fleet approve
  AwaitingInspection --> InWorkshop: Workshop inspect
  InWorkshop --> OnHold: Workshop hold
  OnHold --> InWorkshop: Workshop resume
  InWorkshop --> ReadyForReview: Workshop handover
  ReadyForReview --> Closed: Fleet close
```

- Inspection score must be 0-100. Scores below 60 require an evidence reference.
- Internal workshop jobs can request, partially issue, consume, and return parts. External and insurance jobs cannot use this sample's internal stock flow.
- Issued quantity cannot exceed requested quantity. Consumed plus returned quantity cannot exceed issued quantity.
- Handover is blocked until every issued part is either consumed or returned.
- Failed transitions leave the state, version, and audit history unchanged.
- Each successful command increments `Version` and appends an audit event.

## Run and verify

Requires the .NET 9 SDK.

```bash
dotnet run
dotnet test tests/FleetMaintenance.Tests/FleetMaintenance.Tests.csproj
```

Use the printed local URL. Create a work order:

```http
POST /api/work-orders
Content-Type: application/json

{"vehicleId":"DEMO-101","issue":"Brake inspection","workshopType":"Internal"}
```

Use the returned `id` to apply actions in sequence:

```http
POST /api/work-orders/{id}/actions
Content-Type: application/json

{"action":"Approve","role":"Fleet"}
```

Then `Inspect` as `Workshop` with `inspectionScore`, optional part actions (`RequestPart`, `IssuePart`, `ConsumePart`, `ReturnPart`), `Handover` as `Workshop`, and `Close` as `Fleet`. Read `GET /api/work-orders/{id}` for the audit trail or `GET /api/dashboard` for status counts.

## Production design considerations

For a real deployment, persist orders, parts, and audit events in SQL within one transaction; use optimistic concurrency tokens for multi-instance writes; resolve roles from authenticated claims; and store evidence documents outside the database with access controls. These are design considerations, **not implemented integrations** in this demo.
