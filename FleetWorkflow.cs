namespace FleetMaintenance;

public enum WorkshopType { Internal, ExternalRoutine, Insurance }
public enum WorkStatus { PendingApproval, AwaitingInspection, InWorkshop, OnHold, ReadyForReview, Closed }
public enum ActorRole { Fleet, Workshop, Stores }
public enum WorkAction { Approve, Inspect, RequestPart, IssuePart, ConsumePart, ReturnPart, Hold, Resume, Handover, Close }

public sealed record CreateWorkOrder(string VehicleId, string Issue, WorkshopType WorkshopType);
public sealed record WorkOrderAction(WorkAction Action, ActorRole Role, string? Note = null,
    int? InspectionScore = null, string? EvidenceReference = null, string? PartCode = null, int? Quantity = null);
public sealed record AuditEvent(int Version, DateTimeOffset At, ActorRole Role, WorkAction Action, string Detail);
public sealed record PartLine(string Code, int Requested, int Issued, int Consumed, int Returned);
public sealed record WorkOrderSnapshot(Guid Id, string VehicleId, string Issue, WorkshopType WorkshopType,
    WorkStatus Status, DateTimeOffset CreatedAt, int? InspectionScore, string? EvidenceReference,
    string? HoldReason, int Version, AuditEvent[] History, PartLine[] Parts);
public sealed class WorkflowException(string message) : Exception(message);

public sealed class WorkOrder
{
    private readonly List<AuditEvent> _history = [];
    private readonly Dictionary<string, PartLine> _parts = new(StringComparer.OrdinalIgnoreCase);

    private WorkOrder(string vehicleId, string issue, WorkshopType workshopType)
    {
        Id = Guid.NewGuid();
        VehicleId = vehicleId;
        Issue = issue;
        WorkshopType = workshopType;
        CreatedAt = DateTimeOffset.UtcNow;
    }

    public Guid Id { get; }
    public string VehicleId { get; }
    public string Issue { get; }
    public WorkshopType WorkshopType { get; }
    public WorkStatus Status { get; private set; } = WorkStatus.PendingApproval;
    public DateTimeOffset CreatedAt { get; }
    public int? InspectionScore { get; private set; }
    public string? EvidenceReference { get; private set; }
    public string? HoldReason { get; private set; }
    public int Version { get; private set; }
    public IReadOnlyList<AuditEvent> History => _history;
    public IReadOnlyCollection<PartLine> Parts => _parts.Values;

    public WorkOrderSnapshot Snapshot() => new(Id, VehicleId, Issue, WorkshopType, Status, CreatedAt,
        InspectionScore, EvidenceReference, HoldReason, Version, [.. _history], [.. _parts.Values]);

    public static WorkOrder Create(string? vehicleId, string? issue, WorkshopType type)
    {
        if (string.IsNullOrWhiteSpace(vehicleId) || string.IsNullOrWhiteSpace(issue))
            throw new WorkflowException("Vehicle ID and issue are required.");
        if (!Enum.IsDefined(type)) throw new WorkflowException("Unknown workshop type.");
        if (vehicleId.Trim().Length > 32 || issue.Trim().Length > 500)
            throw new WorkflowException("Vehicle ID or issue is too long.");
        return new WorkOrder(vehicleId.Trim().ToUpperInvariant(), issue.Trim(), type);
    }

    public void Apply(WorkOrderAction command)
    {
        if (!Enum.IsDefined(command.Action) || !Enum.IsDefined(command.Role))
            throw new WorkflowException("Unknown action or role.");

        switch (command.Action)
        {
            case WorkAction.Approve:
                Require(WorkStatus.PendingApproval, ActorRole.Fleet, command.Role);
                Status = WorkStatus.AwaitingInspection;
                break;
            case WorkAction.Inspect:
                Require(WorkStatus.AwaitingInspection, ActorRole.Workshop, command.Role);
                if (command.InspectionScore is < 0 or > 100 or null)
                    throw new WorkflowException("Inspection score must be between 0 and 100.");
                if (command.InspectionScore < 60 && string.IsNullOrWhiteSpace(command.EvidenceReference))
                    throw new WorkflowException("A low inspection score requires an evidence reference.");
                InspectionScore = command.InspectionScore;
                EvidenceReference = command.EvidenceReference?.Trim();
                Status = WorkStatus.InWorkshop;
                break;
            case WorkAction.RequestPart:
                RequireInternal(ActorRole.Workshop, command.Role);
                ChangePart(command, line =>
                {
                    var quantity = Positive(command.Quantity);
                    if (line.Requested > 10000 - quantity)
                        throw new WorkflowException("Requested quantity cannot exceed 10000 per part.");
                    return line with { Requested = line.Requested + quantity };
                });
                break;
            case WorkAction.IssuePart:
                RequireInternal(ActorRole.Stores, command.Role);
                ChangePart(command, line =>
                {
                    var quantity = Positive(command.Quantity);
                    if (line.Issued + quantity > line.Requested)
                        throw new WorkflowException("Issued quantity cannot exceed requested quantity.");
                    return line with { Issued = line.Issued + quantity };
                });
                break;
            case WorkAction.ConsumePart:
                RequireInternal(ActorRole.Workshop, command.Role);
                ChangePart(command, line =>
                {
                    var quantity = Positive(command.Quantity);
                    if (line.Consumed + line.Returned + quantity > line.Issued)
                        throw new WorkflowException("Consumed quantity cannot exceed issued stock.");
                    return line with { Consumed = line.Consumed + quantity };
                });
                break;
            case WorkAction.ReturnPart:
                RequireInternal(ActorRole.Stores, command.Role);
                ChangePart(command, line =>
                {
                    var quantity = Positive(command.Quantity);
                    if (line.Consumed + line.Returned + quantity > line.Issued)
                        throw new WorkflowException("Returned quantity cannot exceed unused issued stock.");
                    return line with { Returned = line.Returned + quantity };
                });
                break;
            case WorkAction.Hold:
                Require(WorkStatus.InWorkshop, ActorRole.Workshop, command.Role);
                if (string.IsNullOrWhiteSpace(command.Note))
                    throw new WorkflowException("A hold reason is required.");
                HoldReason = command.Note.Trim();
                Status = WorkStatus.OnHold;
                break;
            case WorkAction.Resume:
                Require(WorkStatus.OnHold, ActorRole.Workshop, command.Role);
                HoldReason = null;
                Status = WorkStatus.InWorkshop;
                break;
            case WorkAction.Handover:
                Require(WorkStatus.InWorkshop, ActorRole.Workshop, command.Role);
                if (_parts.Values.Any(x => x.Issued != x.Consumed + x.Returned))
                    throw new WorkflowException("Issued parts must be consumed or returned before handover.");
                Status = WorkStatus.ReadyForReview;
                break;
            case WorkAction.Close:
                Require(WorkStatus.ReadyForReview, ActorRole.Fleet, command.Role);
                Status = WorkStatus.Closed;
                break;
        }

        Version++;
        _history.Add(new AuditEvent(Version, DateTimeOffset.UtcNow, command.Role,
            command.Action, command.Note?.Trim() ?? ""));
    }

    private void ChangePart(WorkOrderAction command, Func<PartLine, PartLine> change)
    {
        var code = command.PartCode?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code) || code.Length > 32)
            throw new WorkflowException("A part code of at most 32 characters is required.");
        var line = _parts.GetValueOrDefault(code) ?? new PartLine(code, 0, 0, 0, 0);
        if (command.Action != WorkAction.RequestPart && line.Requested == 0)
            throw new WorkflowException("Request the part before issuing or recording its use.");
        _parts[code] = change(line);
    }

    private void Require(WorkStatus status, ActorRole expected, ActorRole actual)
    {
        if (Status != status || actual != expected)
            throw new WorkflowException($"This action requires {status} status and {expected} role.");
    }

    private void RequireInternal(ActorRole expected, ActorRole actual)
    {
        if (WorkshopType != WorkshopType.Internal)
            throw new WorkflowException("Parts requisitions are modeled for internal workshops only.");
        Require(WorkStatus.InWorkshop, expected, actual);
    }

    private static int Positive(int? quantity)
    {
        if (quantity is null or <= 0 or > 10000)
            throw new WorkflowException("Quantity must be between 1 and 10000.");
        return quantity.Value;
    }
}
