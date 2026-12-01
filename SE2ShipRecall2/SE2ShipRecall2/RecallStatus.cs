namespace SE2ShipRecall2;

internal sealed record RecallStatus(RecallPhase Phase, string Ship, double Distance)
{
	public static readonly RecallStatus Idle = new RecallStatus(RecallPhase.Idle, "", 0.0);
}
