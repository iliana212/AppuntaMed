using AppuntaMed.Domain.Exceptions;

namespace AppuntaMed.Domain.ValueObjects
{
	public record TimeInterval
	{
		public DateTime Start { get; }
		public DateTime End { get; }

		private TimeInterval() { }
		public TimeInterval(DateTime start, DateTime end)
		{
			start = ToUtc(start);
			end = ToUtc(end);
			
			if (start >= end)
				throw new BusinessRuleException("Start date must be earlier than End date");

			Start = start;
			End = end;
		}

		public static DateTime ToUtc(DateTime value) => value.Kind switch
		{
			DateTimeKind.Utc => value,
			DateTimeKind.Local => value.ToUniversalTime(),
			_ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
		};
	}
}
