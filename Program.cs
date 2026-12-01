using System.Collections.Concurrent;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var incidents = new ConcurrentDictionary<Guid, Incident>();
var units = new ConcurrentDictionary<string, Unit>(StringComparer.OrdinalIgnoreCase);
units["UNIT-101"] = new Unit("UNIT-101", "Available");
units["UNIT-102"] = new Unit("UNIT-102", "Available");

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapGet("/api/units", () => Results.Ok(units.Values.OrderBy(x => x.Id)));
app.MapGet("/api/incidents", () => Results.Ok(incidents.Values.OrderByDescending(x => x.CreatedAt)));

app.MapPost("/api/incidents", (CreateIncident request) =>
{
    if (string.IsNullOrWhiteSpace(request.Area) || string.IsNullOrWhiteSpace(request.Category))
        return Results.BadRequest(new { error = "Area and category are required." });

    var priority = request.Priority.Trim().ToLowerInvariant();
    if (priority is not ("low" or "medium" or "high"))
        return Results.BadRequest(new { error = "Priority must be low, medium, or high." });

    var incident = new Incident(Guid.NewGuid(), request.Area.Trim(), request.Category.Trim(),
        priority, "Open", null, DateTimeOffset.UtcNow);
    incidents[incident.Id] = incident;
    return Results.Created($"/api/incidents/{incident.Id}", incident);
});

app.MapPost("/api/incidents/{id:guid}/assign", (Guid id, AssignUnit request) =>
{
    if (!incidents.TryGetValue(id, out var incident))
        return Results.NotFound();
    if (!units.TryGetValue(request.UnitId ?? "", out var unit))
        return Results.BadRequest(new { error = "Unknown unit." });
    if (incident.Status != "Open" || unit.Status != "Available")
        return Results.Conflict(new { error = "Incident or unit is unavailable." });

    var updated = incident with { Status = "Assigned", UnitId = unit.Id };
    incidents[id] = updated;
    units[unit.Id] = unit with { Status = "Assigned" };
    return Results.Ok(updated);
});

app.MapGet("/api/dashboard", () => Results.Ok(new
{
    total = incidents.Count,
    open = incidents.Values.Count(x => x.Status == "Open"),
    assigned = incidents.Values.Count(x => x.Status == "Assigned"),
    availableUnits = units.Values.Count(x => x.Status == "Available"),
    byPriority = incidents.Values.GroupBy(x => x.Priority).ToDictionary(x => x.Key, x => x.Count())
}));

app.Run();

record CreateIncident(string Area, string Category, string Priority);
record AssignUnit(string? UnitId);
record Incident(Guid Id, string Area, string Category, string Priority, string Status,
    string? UnitId, DateTimeOffset CreatedAt);
record Unit(string Id, string Status);
