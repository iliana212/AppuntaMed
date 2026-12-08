using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.UseCases.Idempotency.PurgeIdempotencyKeys;
using AppuntaMed.Application.UseCases.Outbox.PurgeOutbox;
using AppuntaMed.Tests.Utilities;
using NSubstitute;

namespace AppuntaMed.Tests.Application.UseCases.Outbox
{
	public class PurgeHandlersTests
	{
		private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2030, 1, 15, 12, 0, 0, TimeSpan.Zero));

		[Fact]
		public async Task PurgeOutbox_DeletesWhatWasDeliveredBeforeNowMinusTheRetention_AndReturnsTheCount()
		{
			var outbox = Substitute.For<IOutboxRepository>();
			outbox.DeleteProcessedBefore(Arg.Any<DateTime>()).Returns(Task.FromResult(3));

			var deleted = await new PurgeOutboxHandler(outbox, _clock)
				.Handle(new PurgeOutboxCommand { Retention = TimeSpan.FromDays(7) });

			Assert.Equal(3, deleted);
			await outbox.Received(1).DeleteProcessedBefore(new DateTime(2030, 1, 8, 12, 0, 0, DateTimeKind.Utc));
		}

		[Theory]
		[InlineData(0)]
		[InlineData(-1)]
		public async Task PurgeOutbox_ARetentionOfZeroOrLess_IsRejected_AndDeletesNothing(int days)
		{
			var outbox = Substitute.For<IOutboxRepository>();

			await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
				new PurgeOutboxHandler(outbox, _clock).Handle(new PurgeOutboxCommand { Retention = TimeSpan.FromDays(days) }));

			await outbox.DidNotReceiveWithAnyArgs().DeleteProcessedBefore(default);
		}

		[Fact]
		public async Task PurgeIdempotencyKeys_DeletesWhatIsOlderThanNowMinusTheRetention_AndReturnsTheCount()
		{
			var keys = Substitute.For<IIdempotencyRepository>();
			keys.DeleteCreatedBefore(Arg.Any<DateTime>()).Returns(Task.FromResult(2));

			var deleted = await new PurgeIdempotencyKeysHandler(keys, _clock)
				.Handle(new PurgeIdempotencyKeysCommand { Retention = TimeSpan.FromHours(24) });

			Assert.Equal(2, deleted);
			await keys.Received(1).DeleteCreatedBefore(new DateTime(2030, 1, 14, 12, 0, 0, DateTimeKind.Utc));
		}

		[Fact]
		public async Task PurgeIdempotencyKeys_ARetentionOfZero_IsRejected_AndDeletesNothing()
		{
			var keys = Substitute.For<IIdempotencyRepository>();

			await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
				new PurgeIdempotencyKeysHandler(keys, _clock).Handle(new PurgeIdempotencyKeysCommand { Retention = TimeSpan.Zero }));

			await keys.DidNotReceiveWithAnyArgs().DeleteCreatedBefore(default);
		}
	}
}
