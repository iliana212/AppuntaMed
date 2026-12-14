using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Interfaces.Notifications;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Outbox;
using AppuntaMed.Application.UseCases.Outbox.ProcessOutbox;
using AppuntaMed.Tests.Utilities;
using NSubstitute;
using System.Text.Json;

namespace AppuntaMed.Tests.Application.UseCases.Outbox
{
	/// <summary>The handler reports what happened, so the job can log it and count it.</summary>
	public class ProcessOutboxResultTests
	{
		private readonly IOutboxRepository _outbox = Substitute.For<IOutboxRepository>();
		private readonly INotificationService _notifications = Substitute.For<INotificationService>();
		private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2030, 1, 15, 12, 0, 0, TimeSpan.Zero));

		private OutboxMessage Confirmation(string patient)
		{
			var dto = new ConfirmedAppointmentDTO(Guid.NewGuid(), patient, "p@example.com", "Carlos Pérez", "Room A", _clock.GetUtcNow().UtcDateTime.AddDays(1));
			return new OutboxMessage(OutboxMessageTypes.AppointmentConfirmation, JsonSerializer.Serialize(dto), _clock.GetUtcNow().UtcDateTime);
		}

		private Task<ProcessOutboxResult> Run(params OutboxMessage[] due)
		{
			_outbox.GetDue(Arg.Any<DateTime>(), Arg.Any<int>()).Returns(Task.FromResult<IReadOnlyList<OutboxMessage>>(due));
			return new ProcessOutboxHandler(_outbox, Substitute.For<IUnitOfWork>(), _notifications, _clock).Handle(new ProcessOutboxCommand());
		}

		[Fact]
		public async Task NothingDue_ReportsNothing()
		{
			var result = await Run();

			Assert.Equal(0, result.Delivered);
			Assert.Empty(result.Failures);
		}

		[Fact]
		public async Task Delivered_AreCounted()
		{
			var result = await Run(Confirmation("A"), Confirmation("B"));

			Assert.Equal(2, result.Delivered);
			Assert.Equal(0, result.Failed);
			Assert.Equal(0, result.Dead);
		}

		[Fact]
		public async Task AFailure_IsReported_WithTheMessageAndTheAttempt_AndIsNotDeadYet()
		{
			var message = Confirmation("Fails");
			_notifications.SendConfirmationAppointment(Arg.Any<ConfirmedAppointmentDTO>())
				.Returns(Task.FromException(new InvalidOperationException("SMTP down")));

			var result = await Run(message);

			var failure = Assert.Single(result.Failures);
			Assert.Equal(message.Id, failure.MessageId);
			Assert.Equal(OutboxMessageTypes.AppointmentConfirmation, failure.Type);
			Assert.Equal(1, failure.Attempts);
			Assert.False(failure.IsDead);
			Assert.Equal("SMTP down", failure.Error);
			Assert.Equal(1, result.Failed);
			Assert.Equal(0, result.Dead);
		}

		[Fact]
		public async Task TheLastFailedAttempt_IsReportedAsDead()
		{
			var message = Confirmation("Fails");
			for (var i = 0; i < OutboxMessage.MaxAttempts - 1; i++)
				message.MarkFailed(_clock.GetUtcNow().UtcDateTime, "earlier failure");
			_notifications.SendConfirmationAppointment(Arg.Any<ConfirmedAppointmentDTO>())
				.Returns(Task.FromException(new InvalidOperationException("mailbox does not exist")));

			var result = await Run(message);

			var failure = Assert.Single(result.Failures);
			Assert.True(failure.IsDead);
			Assert.Equal(OutboxMessage.MaxAttempts, failure.Attempts);
			Assert.Equal(1, result.Dead);
		}

		[Fact]
		public async Task SuccessesAndFailuresInTheSameRun_AreCountedApart()
		{
			_notifications.SendConfirmationAppointment(Arg.Is<ConfirmedAppointmentDTO>(d => d.Patient == "Fails"))
				.Returns(Task.FromException(new InvalidOperationException("SMTP down")));

			var result = await Run(Confirmation("Fails"), Confirmation("Works"), Confirmation("Works too"));

			Assert.Equal(2, result.Delivered);
			Assert.Equal(1, result.Failed);
		}
	}
}
