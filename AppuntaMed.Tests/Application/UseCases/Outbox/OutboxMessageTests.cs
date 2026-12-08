using AppuntaMed.Application.Outbox;

namespace AppuntaMed.Tests.Application.UseCases.Outbox
{
	public class OutboxMessageTests
	{
		private static readonly DateTime Now = new(2030, 1, 15, 12, 0, 0, DateTimeKind.Utc);

		private static OutboxMessage NewMessage() => new(OutboxMessageTypes.AppointmentConfirmation, "{}", Now);

		[Fact]
		public void New_IsPendingAndDueRightAway()
		{
			var message = NewMessage();

			Assert.Null(message.ProcessedAtUtc);
			Assert.Equal(0, message.Attempts);
			Assert.Equal(Now, message.NextAttemptAtUtc);
			Assert.False(message.IsDead);
		}

		[Fact]
		public void MarkFailed_RetriesWithBackoff_1_2_4_8_Minutes()
		{
			var message = NewMessage();

			message.MarkFailed(Now, "smtp down");
			Assert.Equal(Now.AddMinutes(1), message.NextAttemptAtUtc);

			message.MarkFailed(Now, "smtp down");
			Assert.Equal(Now.AddMinutes(2), message.NextAttemptAtUtc);

			message.MarkFailed(Now, "smtp down");
			Assert.Equal(Now.AddMinutes(4), message.NextAttemptAtUtc);

			message.MarkFailed(Now, "smtp down");
			Assert.Equal(Now.AddMinutes(8), message.NextAttemptAtUtc);

			Assert.Equal(4, message.Attempts);
			Assert.False(message.IsDead);
		}

		[Fact]
		public void MarkFailed_AfterMaxAttempts_IsDead_AndKeepsTheLastError()
		{
			var message = NewMessage();

			for (var i = 0; i < OutboxMessage.MaxAttempts; i++)
				message.MarkFailed(Now, "mailbox does not exist");

			Assert.True(message.IsDead);
			Assert.Null(message.ProcessedAtUtc);
			Assert.Equal("mailbox does not exist", message.LastError);
		}

		[Fact]
		public void MarkFailed_VeryLongError_IsTruncated()
		{
			var message = NewMessage();

			message.MarkFailed(Now, new string('x', 5000));

			Assert.Equal(2000, message.LastError!.Length);
		}

		[Fact]
		public void MarkProcessed_SetsTheDate_AndClearsTheError()
		{
			var message = NewMessage();
			message.MarkFailed(Now, "smtp down");

			message.MarkProcessed(Now.AddMinutes(1));

			Assert.Equal(Now.AddMinutes(1), message.ProcessedAtUtc);
			Assert.Null(message.LastError);
			Assert.False(message.IsDead);
		}
	}
}
