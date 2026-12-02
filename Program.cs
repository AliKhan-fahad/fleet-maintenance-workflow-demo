using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using FleetMaintenance;

var builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
var app = builder.Build();
var orders = new ConcurrentDictionary<Guid, WorkOrder>();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapGet("/api/work-orders", () => Results.Ok(orders.Values.Select(Snapshot)
    .OrderByDescending(x => x.CreatedAt)));
app.MapGet("/api/work-orders/{id:guid}", (Guid id) =>
    orders.TryGetValue(id, out var order) ? Results.Ok(Snapshot(order)) : Results.NotFound());

app.MapPost("/api/work-orders", (CreateWorkOrder request) =>
{
    try
    {
        var order = WorkOrder.Create(request.VehicleId, request.Issue, request.WorkshopType);
        orders[order.Id] = order;
        return Results.Created($"/api/work-orders/{order.Id}", Snapshot(order));
    }
    catch (WorkflowException error) { return Results.BadRequest(new { error = error.Message }); }
});

app.MapPost("/api/work-orders/{id:guid}/actions", (Guid id, WorkOrderAction request) =>
{
    if (!orders.TryGetValue(id, out var order)) return Results.NotFound();
    try
    {
        lock (order)
        {
            order.Apply(request);
            return Results.Ok(order.Snapshot());
        }
    }
    catch (WorkflowException error) { return Results.Conflict(new { error = error.Message }); }
});

app.MapGet("/api/dashboard", () => Results.Ok(new
{
    total = orders.Count,
    byStatus = orders.Values.GroupBy(x => x.Status).ToDictionary(x => x.Key.ToString(), x => x.Count()),
    onHold = orders.Values.Count(x => x.Status == WorkStatus.OnHold),
    awaitingFleetReview = orders.Values.Count(x => x.Status == WorkStatus.ReadyForReview)
}));

app.Run();

static WorkOrderSnapshot Snapshot(WorkOrder order)
{
    lock (order) return order.Snapshot();
}
