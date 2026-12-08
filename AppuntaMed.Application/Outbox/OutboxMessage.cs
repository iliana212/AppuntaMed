namespace AppuntaMed.Application.Outbox
{
    public static class OutboxMessageTypes
	{
		public const string AppointmentConfirmation = "AppointmentConfirmation";
	}

    /// <summary>
    /// A side effect (an email) saved in the SAME transaction as the business change that caused it.
    /// A background job delivers it later and retries with backoff, so an SMTP failure never fails the request.
    /// Delivery is at-least-once: if the process dies right after sending, the message is sent again.
    /// </summary>
    public class OutboxMessage
    {
        public const int MaxAttempts = 5;
        private const int MaxErrorLength = 2000;

        public Guid Id { get; private set; }
        public string Type { get; private set; } = null!;
        public string Payload { get; private set; } = null!;
        public DateTime CreatedAtUtc { get; private set; }
        public DateTime NextAttemptAtUtc { get; private set; }
        public DateTime? ProcessedAtUtc { get; private set; }
        public int Attempts { get; private set; }
        public string? LastError { get; private set; }

        private OutboxMessage() { }
        public OutboxMessage(string type, string payload, DateTime nowUtc)
        {
	        Id = Guid.CreateVersion7();
	        Type = type;
	        Payload = payload;
	        CreatedAtUtc = nowUtc;
	        NextAttemptAtUtc = nowUtc;
	    }

        /// <summary>It failed MaxAttempts times: it is not retried anymore and LastError says why.</summary>
        public bool IsDead => ProcessedAtUtc is null && Attempts >= MaxAttempts;

        public void MarkProcessed(DateTime nowUtc)
        {
	        ProcessedAtUtc = nowUtc;
	        LastError = null;
	    }

        /// <summary>Backoff: retries after 1, 2, 4 and 8 minutes.</summary>
        public void MarkFailed(DateTime nowUtc, string error)
        {
	        Attempts++;
	        LastError = error.Length > MaxErrorLength ? error[..MaxErrorLength] : error;
	        NextAttemptAtUtc = nowUtc.AddMinutes(Math.Pow(2, Attempts - 1));
	    }
    }
}