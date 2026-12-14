namespace AppuntaMed.Application.UseCases.Outbox.ProcessOutbox
{
	public class ProcessOutboxResult
	{
		public int Delivered { get; set; }

		/// <summary>Every delivery that failed in this run, including the ones that were the last attempt.</summary>
		public List<OutboxFailure> Failures { get; } = [];

		public int Failed => Failures.Count;

		/// <summary>The failures that used the last attempt: those messages are not retried anymore.</summary>
		public int Dead => Failures.Count(f => f.IsDead);
	}

	public record OutboxFailure(Guid MessageId, string Type, int Attempts, bool IsDead, string Error);
}
