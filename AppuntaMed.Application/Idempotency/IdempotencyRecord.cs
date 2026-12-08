namespace AppuntaMed.Application.Idempotency
{
	public class IdempotencyRecord
	{
		public const int MaxKeyLength = 100;

		public Guid Id { get; private set; }
		public string UserId { get; private set; } = null!;
		public string Operation { get; private set; } = null!;
		public string IdempotencyKey { get; private set; } = null!;
		/// <summary>Fingerprint of the request that used the key, to detect the key reused for something else.</summary>
		public string RequestHash { get; private set; } = null!;
		public Guid ResourceId { get; private set; }
		public DateTime CreatedAtUtc { get; private set; }

		private IdempotencyRecord() { }

		public IdempotencyRecord(string userId, string operation, string idempotencyKey, string requestHash, Guid resourceId, DateTime nowUtc)
		{
			Id = Guid.CreateVersion7();
			UserId = userId;
			Operation = operation;
			IdempotencyKey = idempotencyKey;
			RequestHash = requestHash;
			ResourceId = resourceId;
			CreatedAtUtc = nowUtc;
		}

		public bool IsSameRequest(string requestHash) => string.Equals(RequestHash, requestHash, StringComparison.Ordinal);
	}
}
