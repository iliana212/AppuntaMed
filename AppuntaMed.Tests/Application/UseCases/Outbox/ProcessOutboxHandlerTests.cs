using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Interfaces.Notifications;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Outbox;
using AppuntaMed.Application.UseCases.Outbox.ProcessOutbox;
using AppuntaMed.Tests.Utilities;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System.Text.Json;

namespace AppuntaMed.Tests.Application.UseCases.Outbox
{
	public class ProcessOutboxHandlerTests
	{
		private readonly IOutboxRepository _outbox = Substitute.For<IOutboxRepository>();
		private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
		private readonly INotificationService _notifications = Substitute.For<INotificationService>();
		private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2030, 1, 15, 12, 0, 0, TimeSpan.Zero));

		private ProcessOutboxHandler Handler() => new(_outbox, _unitOfWork, _notifications, _clock);

		private OutboxMessage Confirmation(string patient)
		{
			var dto = new ConfirmedAppointmentDTO(Guid.NewGuid(), patient, "p@example.com", "Carlos Pérez", "Room A", _clock.GetUtcNow().UtcDateTime.AddDays(1));

			return new OutboxMessage(OutboxMessageTypes.AppointmentConfirmation, JsonSerializer.Serialize(dto), _clock.GetUtcNow().UtcDateTime);
		}

		[Fact]
		public async Task Handle_NothingToClaim_SendsNothing_AndOnlyReleasesTheTransaction()
		{
			_outbox.WillClaim();

			await Handler().Handle(new ProcessOutboxCommand());

			await _notifications.DidNotReceive().SendConfirmationAppointment(Arg.Any<ConfirmedAppointmentDTO>());
			await _unitOfWork.DidNotReceive().Commit();
			await _unitOfWork.Received(1).Rollback();
		}

		[Fact]
		public async Task Handle_SendsTheConfirmation_AndMarksTheMessageAsProcessed()
		{
			var message = Confirmation("Ana López");
			_outbox.WillClaim(message);

			await Handler().Handle(new ProcessOutboxCommand());

			await _notifications.Received(1).SendConfirmationAppointment(Arg.Is<ConfirmedAppointmentDTO>(d =>
				d.Patient == "Ana López" && d.Patient_Email == "p@example.com" && d.Doctor == "Carlos Pérez"));
			Assert.Equal(_clock.GetUtcNow().UtcDateTime, message.ProcessedAtUtc);
			await _unitOfWork.Received(1).Commit();
		}

		[Fact]
		public async Task Handle_ClaimsInsideATransaction_AndCommitsAfterSending()
		{
			_outbox.WillClaim(Confirmation("Ana López"));

			await Handler().Handle(new ProcessOutboxCommand());

			// The row is locked from the claim until the commit: the email is sent while holding it.
			Received.InOrder(() =>
			{
				_unitOfWork.BeginTransaction();
				_outbox.ClaimNext(Arg.Any<DateTime>());
				_notifications.SendConfirmationAppointment(Arg.Any<ConfirmedAppointmentDTO>());
				_unitOfWork.Commit();

				_unitOfWork.BeginTransaction();
				_outbox.ClaimNext(Arg.Any<DateTime>());
			});
		}

		[Fact]
		public async Task Handle_EachMessageIsClaimedInItsOwnTransaction()
		{
			_outbox.WillClaim(Confirmation("A"), Confirmation("B"));

			await Handler().Handle(new ProcessOutboxCommand());

			await _unitOfWork.Received(3).BeginTransaction(); // A, B, and the attempt that finds nothing
			await _unitOfWork.Received(2).Commit();
			await _unitOfWork.Received(1).Rollback();
		}

		[Fact]
		public async Task Handle_ClaimsWithTheClockOfTheApplication()
		{
			_outbox.WillClaim();

			await Handler().Handle(new ProcessOutboxCommand());

			await _outbox.Received(1).ClaimNext(_clock.GetUtcNow().UtcDateTime);
		}

		[Fact]
		public async Task Handle_TheEmailFails_KeepsTheMessageForALaterRetry_AndDoesNotThrow()
		{
			var message = Confirmation("Ana López");
			_outbox.WillClaim(message);
			_notifications.SendConfirmationAppointment(Arg.Any<ConfirmedAppointmentDTO>())
				.Returns(Task.FromException(new InvalidOperationException("SMTP down")));

			await Handler().Handle(new ProcessOutboxCommand());

			Assert.Null(message.ProcessedAtUtc);
			Assert.Equal(1, message.Attempts);
			Assert.Equal("SMTP down", message.LastError);
			Assert.Equal(_clock.GetUtcNow().UtcDateTime.AddMinutes(1), message.NextAttemptAtUtc);
			await _unitOfWork.Received(1).Commit();
		}

		[Fact]
		public async Task Handle_OneMessageFails_TheOthersAreStillDelivered_EachSavedOnItsOwn()
		{
			var failing = Confirmation("Fails");
			var working = Confirmation("Works");
			_outbox.WillClaim(failing, working);
			_notifications.SendConfirmationAppointment(Arg.Is<ConfirmedAppointmentDTO>(d => d.Patient == "Fails"))
				.Returns(Task.FromException(new InvalidOperationException("SMTP down")));

			await Handler().Handle(new ProcessOutboxCommand());

			Assert.Null(failing.ProcessedAtUtc);
			Assert.NotNull(working.ProcessedAtUtc);
			await _unitOfWork.Received(2).Commit();
		}

		[Fact]
		public async Task Handle_UnknownMessageType_IsMarkedAsFailed()
		{
			var message = new OutboxMessage("SomethingElse", "{}", _clock.GetUtcNow().UtcDateTime);
			_outbox.WillClaim(message);

			await Handler().Handle(new ProcessOutboxCommand());

			Assert.Null(message.ProcessedAtUtc);
			Assert.Contains("SomethingElse", message.LastError);
		}

		[Fact]
		public async Task Handle_StopsAtTheBatchSize_EvenIfThereIsMore()
		{
			_outbox.ClaimNext(Arg.Any<DateTime>()).Returns(_ => Task.FromResult<OutboxMessage?>(Confirmation("Endless")));

			var result = await Handler().Handle(new ProcessOutboxCommand());

			Assert.Equal(ProcessOutboxHandler.BatchSize, result.Delivered);
			await _outbox.Received(ProcessOutboxHandler.BatchSize).ClaimNext(Arg.Any<DateTime>());
		}

		[Fact]
		public async Task Handle_IfTheCommitFails_RollsBack_AndTheErrorIsNotHidden()
		{
			_outbox.WillClaim(Confirmation("Ana López"));
			_unitOfWork.Commit().Throws(new InvalidOperationException("database is down"));

			await Assert.ThrowsAsync<InvalidOperationException>(() => Handler().Handle(new ProcessOutboxCommand()));
			await _unitOfWork.Received(1).Rollback(); // the lock on the row is released: another turn can try again
		}

		[Fact]
		public async Task Handle_IfClaimingFails_RollsBack_AndTheErrorIsNotHidden()
		{
			_outbox.ClaimNext(Arg.Any<DateTime>()).Throws(new InvalidOperationException("database is down"));

			await Assert.ThrowsAsync<InvalidOperationException>(() => Handler().Handle(new ProcessOutboxCommand()));

			await _unitOfWork.Received(1).Rollback();
			await _notifications.DidNotReceive().SendConfirmationAppointment(Arg.Any<ConfirmedAppointmentDTO>());

		}
	}
}
