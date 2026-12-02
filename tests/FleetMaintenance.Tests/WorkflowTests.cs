using FleetMaintenance;

namespace FleetMaintenance.Tests;

public class WorkflowTests
{
    [Fact]
    public void Internal_job_requires_stock_reconciliation_before_handover()
    {
        var order = ReadyInternalJob();
        order.Apply(new(WorkAction.RequestPart, ActorRole.Workshop, PartCode: "filter", Quantity: 3));
        order.Apply(new(WorkAction.IssuePart, ActorRole.Stores, PartCode: "filter", Quantity: 2));
        order.Apply(new(WorkAction.ConsumePart, ActorRole.Workshop, PartCode: "filter", Quantity: 1));

        Assert.Throws<WorkflowException>(() => order.Apply(new(WorkAction.Handover, ActorRole.Workshop)));
        order.Apply(new(WorkAction.ReturnPart, ActorRole.Stores, PartCode: "filter", Quantity: 1));
        order.Apply(new(WorkAction.Handover, ActorRole.Workshop));
        order.Apply(new(WorkAction.Close, ActorRole.Fleet));

        Assert.Equal(WorkStatus.Closed, order.Status);
        Assert.Equal(8, order.Version);
    }

    [Fact]
    public void Low_score_needs_evidence_and_does_not_advance_on_failure()
    {
        var order = WorkOrder.Create("unit-01", "brake check", WorkshopType.Insurance);
        order.Apply(new(WorkAction.Approve, ActorRole.Fleet));

        Assert.Throws<WorkflowException>(() => order.Apply(new(WorkAction.Inspect, ActorRole.Workshop,
            InspectionScore: 40)));
        Assert.Equal(WorkStatus.AwaitingInspection, order.Status);
        Assert.Single(order.History);

        order.Apply(new(WorkAction.Inspect, ActorRole.Workshop,
            InspectionScore: 40, EvidenceReference: "demo-photo-1"));
        Assert.Equal(WorkStatus.InWorkshop, order.Status);
    }

    [Fact]
    public void Wrong_role_cannot_approve_or_issue_parts()
    {
        var order = WorkOrder.Create("unit-01", "repair", WorkshopType.Internal);
        Assert.Throws<WorkflowException>(() => order.Apply(new(WorkAction.Approve, ActorRole.Workshop)));
        Assert.Equal(0, order.Version);

        order = ReadyInternalJob();
        order.Apply(new(WorkAction.RequestPart, ActorRole.Workshop, PartCode: "filter", Quantity: 1));
        Assert.Throws<WorkflowException>(() => order.Apply(new(WorkAction.IssuePart, ActorRole.Workshop,
            PartCode: "filter", Quantity: 1)));
    }

    [Fact]
    public void Hold_and_resume_preserve_transition_history()
    {
        var order = ReadyInternalJob();
        order.Apply(new(WorkAction.Hold, ActorRole.Workshop, Note: "awaiting sample part"));
        Assert.Equal(WorkStatus.OnHold, order.Status);
        Assert.Throws<WorkflowException>(() => order.Apply(new(WorkAction.Handover, ActorRole.Workshop)));
        order.Apply(new(WorkAction.Resume, ActorRole.Workshop));
        Assert.Equal(WorkStatus.InWorkshop, order.Status);
        Assert.Equal(new[] { WorkAction.Approve, WorkAction.Inspect, WorkAction.Hold, WorkAction.Resume },
            order.History.Select(x => x.Action));
    }

    private static WorkOrder ReadyInternalJob()
    {
        var order = WorkOrder.Create("unit-01", "brake repair", WorkshopType.Internal);
        order.Apply(new(WorkAction.Approve, ActorRole.Fleet));
        order.Apply(new(WorkAction.Inspect, ActorRole.Workshop, InspectionScore: 80));
        return order;
    }
}
