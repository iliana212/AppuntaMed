using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Outbox;
using NSubstitute;

namespace AppuntaMed.Tests.Utilities
{
	public static class OutboxClaims
	{
		/// <summary>Makes ClaimNext hand out these messages one by one and then nothing, like a table that runs out of due messages.</summary>
		public static void WillClaim(this IOutboxRepository outbox, params OutboxMessage[] messages)
		{
			var results = messages
               .Select(m => Task.FromResult<OutboxMessage?>(m))
               .Append(Task.FromResult<OutboxMessage?>(null))
               .ToArray();

			outbox.ClaimNext(Arg.Any<DateTime>()).Returns(results[0], results.Skip(1).ToArray());
		}
   }
}
