namespace AppuntaMed.Application.Outbox
{
	/// <summary>What the outbox looks like right now (for the health check).</summary>
	/// <param name="Pending">Not delivered yet and still being retried.</param>
	/// <param name="Stuck">Pending, and its attempt was due for longer than the allowed time: the job is not delivering.</param>
	/// <param name="Dead">Failed too many times: they are not retried anymore, someone has to look at them.</param>
	public record OutboxStats(int Pending, int Stuck, int Dead);
}
