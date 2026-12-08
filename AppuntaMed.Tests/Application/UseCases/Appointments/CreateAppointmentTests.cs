using AppuntaMed.Application.Exceptions;
using AppuntaMed.Application.Idempotency;
using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Interfaces.Security;
using AppuntaMed.Application.Outbox;
using AppuntaMed.Application.UseCases.Appointments.Commands.CreateAppointment;
using AppuntaMed.Domain.Entities;
using AppuntaMed.Domain.Exceptions;
using AppuntaMed.Domain.ValueObjects;
using AppuntaMed.Tests.Utilities;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace AppuntaMed.Tests.Application.UseCases.Appointments
{
	public class CreateAppointmentTests
	{
		private readonly IAppointmentRepository _repository = Substitute.For<IAppointmentRepository>();
		private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
		private readonly IOutboxRepository _outbox = Substitute.For<IOutboxRepository>();
		private readonly IIdempotencyRepository _idempotency = Substitute.For<IIdempotencyRepository>();
		private readonly IPatientRepository _patients = Substitute.For<IPatientRepository>();
		private readonly IDoctorRepository _doctors = Substitute.For<IDoctorRepository>();
		private readonly IConsultingRoomRepository _rooms = Substitute.For<IConsultingRoomRepository>();
		private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
		private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2030, 1, 15, 12, 0, 0, TimeSpan.Zero));

		private CreateAppointmentHandler Handler() =>
			new(_repository, _unitOfWork, _outbox, _idempotency, _patients, _doctors, _rooms, _currentUser, _clock);

		/// <summary>A patient, a doctor and a room that exist, and a valid command to book them tomorrow.</summary>
		private (Patient Patient, Doctor Doctor, ConsultingRoom Room, CreateAppointmentCommand Command) Arrange()
		{
			_currentUser.UserId.Returns("user-1");

			var patient = TestData.Patient();
			var doctor = TestData.Doctor();
			var room = new ConsultingRoom("Room A");

			_patients.GetById(patient.Id).Returns(Task.FromResult<Patient?>(patient));
			_doctors.GetById(doctor.Id).Returns(Task.FromResult<Doctor?>(doctor));
			_rooms.GetById(room.Id).Returns(Task.FromResult<ConsultingRoom?>(room));

			var now = _clock.GetUtcNow().UtcDateTime;

			var command = new CreateAppointmentCommand
			{
				PatientId = patient.Id,
				DoctorId = doctor.Id,
				ConsultingRoomId = room.Id,
				Start = now.AddHours(1),
				End = now.AddHours(2)
			};

			return (patient, doctor, room, command);
		}

		private async Task AssertNothingWasSaved()
		{
			await _repository.DidNotReceive().Add(Arg.Any<Appointment>());
			await _outbox.DidNotReceive().Add(Arg.Any<OutboxMessage>());
			await _unitOfWork.DidNotReceive().Commit();
		}

		[Fact]
		public async Task Handle_ValidAppointment_SavesTheAppointmentAndTheConfirmationInOneCommit()
		{
			var(patient, doctor, room, command) = Arrange();
			Appointment? saved = null;
			_ = _repository.Add(Arg.Do<Appointment>(a => saved = a));

			var id = await Handler().Handle(command);

			Assert.NotNull(saved);
			Assert.Equal(saved.Id, id);
			Assert.Equal(patient.Id, saved.PatientId);
			Assert.Equal(doctor.Id, saved.DoctorId);
			Assert.Equal(room.Id, saved.ConsultingRoomId);

			await _outbox.Received(1).Add(Arg.Is<OutboxMessage>(m =>
				m.Type == OutboxMessageTypes.AppointmentConfirmation
				&& m.Payload.Contains(patient.Email.Value)
				&& m.Payload.Contains(saved.Id.ToString())));
			await _unitOfWork.Received(1).Commit();
			await _unitOfWork.DidNotReceive().Rollback();
 		}

		[Fact]
		public async Task Handle_ValidAppointment_LocksTheDoctorTheRoomAndThePatientBeforeChecking()
		{
			var (patient, doctor, room, command) = Arrange();

			await Handler().Handle(command);
			
			await _unitOfWork.Received(1).BeginExclusive(Arg.Is<IEnumerable<string>>(keys => 
				keys.Count() == 3
			    && keys.Any(k => k.Contains(doctor.Id.ToString()))
			    && keys.Any(k => k.Contains(room.Id.ToString()))
			    && keys.Any(k => k.Contains(patient.Id.ToString()))));
		}

		[Fact]
		public async Task Handle_DatesWithoutKind_AreStoredAsUtc()
		{
			var(_, _, _, command) = Arrange();
			command.Start = DateTime.SpecifyKind(command.Start, DateTimeKind.Unspecified);
			command.End = DateTime.SpecifyKind(command.End, DateTimeKind.Unspecified);
			Appointment? saved = null;
			_ = _repository.Add(Arg.Do<Appointment>(a => saved = a));

			await Handler().Handle(command);

			Assert.Equal(DateTimeKind.Utc, saved!.TimeInterval.Start.Kind);
			Assert.Equal(DateTimeKind.Utc, saved.TimeInterval.End.Kind);
		}

		[Fact]
		public async Task Handle_UnknownPatient_ThrowsNotFound_AndDoesNotLockNorSave()
		{
			var(_, _, _, command) = Arrange();
			command.PatientId = Guid.NewGuid();

			var ex = await Assert.ThrowsAsync<NotFoundException>(() => Handler().Handle(command));

			Assert.Contains("Patient", ex.Message);
			await _unitOfWork.DidNotReceive().BeginExclusive(Arg.Any<IEnumerable<string>>());
			await AssertNothingWasSaved();
		}

		[Fact]
		public async Task Handle_UnknownDoctor_ThrowsNotFound_AndDoesNotLockNorSave()
		{
			var (_, _, _, command) = Arrange();
			command.DoctorId = Guid.NewGuid();
			
			var ex = await Assert.ThrowsAsync<NotFoundException>(() => Handler().Handle(command));
			
			Assert.Contains("Doctor", ex.Message);
			await _unitOfWork.DidNotReceive().BeginExclusive(Arg.Any<IEnumerable<string>>());
			await AssertNothingWasSaved();
			       }

		[Fact]
		public async Task Handle_UnknownConsultingRoom_ThrowsNotFound_AndDoesNotLockNorSave()
		{
			var(_, _, _, command) = Arrange();
			command.ConsultingRoomId = Guid.NewGuid();

			var ex = await Assert.ThrowsAsync<NotFoundException>(() => Handler().Handle(command));

			Assert.Contains("Consulting room", ex.Message);
			await _unitOfWork.DidNotReceive().BeginExclusive(Arg.Any<IEnumerable<string>>());
			await AssertNothingWasSaved();
		}

		// ------------------------------------------------------------ clashes

		[Fact]
		public async Task Handle_DoctorAlreadyBooked_ThrowsValidationException_AndRollsBack()
		{
			var(_, doctor, _, command) = Arrange();
			_repository.DuplicateAppointmentTime(doctor.Id, command.Start, command.End).Returns(Task.FromResult(true));

			var ex = await Assert.ThrowsAsync<ValidationExceptions>(() => Handler().Handle(command));

			Assert.Contains(ex.ValidationErrors, e => e.Contains("Already exists an appointment"));
			await AssertNothingWasSaved();
			await _unitOfWork.Received(1).Rollback();
		}

		[Fact]
        public async Task Handle_ConsultingRoomAlreadyBooked_ThrowsValidationException_AndRollsBack()
        {
			var(_, _, room, command) = Arrange();
			_repository.OverlapsForConsultingRoom(room.Id, command.Start, command.End).Returns(Task.FromResult(true));
	
			var ex = await Assert.ThrowsAsync<ValidationExceptions>(() => Handler().Handle(command));
	
			Assert.Contains(ex.ValidationErrors, e => e.Contains("consulting room"));
			await AssertNothingWasSaved();
			await _unitOfWork.Received(1).Rollback();
	    }

		[Fact]
        public async Task Handle_PatientAlreadyHasAnAppointmentAtThatTime_ThrowsValidationException_AndRollsBack()
        {
			var(patient, _, _, command) = Arrange();
			_repository.OverlapsForPatient(patient.Id, command.Start, command.End).Returns(Task.FromResult(true));
	
			var ex = await Assert.ThrowsAsync<ValidationExceptions>(() => Handler().Handle(command));

			Assert.Contains(ex.ValidationErrors, e => e.Contains("patient"));
			await AssertNothingWasSaved();
			await _unitOfWork.Received(1).Rollback();
		}

		[Fact]
		public async Task Handle_RepositoryThrowsException_RollsBack()
		{
			var(_, _, _, command) = Arrange();
			_repository.Add(Arg.Any<Appointment>()).Throws(new Exception("DB error"));

			var ex = await Assert.ThrowsAsync<Exception>(() => Handler().Handle(command));

			Assert.Equal("DB error", ex.Message);
			await _unitOfWork.Received(1).Rollback();
			await _unitOfWork.DidNotReceive().Commit();
		}

		[Fact]
		public async Task Handle_CommitFails_RollsBack_AndTheErrorIsNotHidden()
		{
			var(_, _, _, command) = Arrange();
			_unitOfWork.Commit().Throws(new Exception("commit failed"));

			await Assert.ThrowsAsync<Exception>(() => Handler().Handle(command));
			await _unitOfWork.Received(1).Rollback();
		}

		[Fact]
		public async Task Handle_TheLockIsBusy_ThrowsConflict_AndSavesNothing()
		{
			var(_, _, _, command) = Arrange();
			_unitOfWork.BeginExclusive(Arg.Any<IEnumerable<string>>()).Throws(new ConflictException("busy"));

			await Assert.ThrowsAsync<ConflictException>(() => Handler().Handle(command));

			await AssertNothingWasSaved();
		}

		[Fact]
        public async Task Handle_StartBeforeTheInjectedClock_ThrowsBusinessRuleException_BeforeLocking()
        {
			var(_, _, _, command) = Arrange();
			command.Start = _clock.GetUtcNow().UtcDateTime.AddMinutes(-30);
			command.End = _clock.GetUtcNow().UtcDateTime.AddMinutes(30);
	
			await Assert.ThrowsAsync<BusinessRuleException>(() => Handler().Handle(command));
	
			await _unitOfWork.DidNotReceive().BeginExclusive(Arg.Any<IEnumerable<string>>());
			await AssertNothingWasSaved();
	    }

		// ------------------------------------------------------------ idempotency key

		private IdempotencyRecord PreviousRecord(string key, string hash, Guid appointmentId) =>
			new("user-1", CreateAppointmentHandler.Operation, key, hash, appointmentId, _clock.GetUtcNow().UtcDateTime);

		private static string FingerprintOf(Patient patient, Doctor doctor, ConsultingRoom room, CreateAppointmentCommand command) =>
			CreateAppointmentHandler.Fingerprint(patient.Id, doctor.Id, room.Id, new TimeInterval(command.Start, command.End));

		[Fact]
		public async Task Handle_WithAKey_SavesTheKeyInTheSameCommit_AndLocksIt()
		{
			var (patient, doctor, room, command) = Arrange();
			command.IdempotencyKey = "key-1";
			Appointment? saved = null;
			_ = _repository.Add(Arg.Do<Appointment>(a => saved = a));

			await Handler().Handle(command);

			await _idempotency.Received(1).Add(Arg.Is<IdempotencyRecord>(r =>
				r.UserId == "user-1"
				&& r.IdempotencyKey == "key-1"
				&& r.Operation == CreateAppointmentHandler.Operation
				&& r.ResourceId == saved!.Id
				&& r.IsSameRequest(FingerprintOf(patient, doctor, room, command))));
			await _unitOfWork.Received(1).BeginExclusive(Arg.Is<IEnumerable<string>>(keys =>
				keys.Count() == 4 && keys.Any(k => k.StartsWith("idempotency:"))));
			await _unitOfWork.Received(1).Commit();
		}

		[Fact]
		public async Task Handle_WithoutAKey_DoesNotTouchTheIdempotencyRecords()
		{
			var (_, _, _, command) = Arrange();

			await Handler().Handle(command);

			await _idempotency.DidNotReceiveWithAnyArgs().Find(default!, default!, default!);
			await _idempotency.DidNotReceiveWithAnyArgs().Add(default!);
			await _unitOfWork.Received(1).BeginExclusive(Arg.Is<IEnumerable<string>>(keys => keys.Count() == 3));
		}

		[Fact]
		public async Task Handle_TheSameKeyAndRequestAgain_ReturnsTheFirstAppointment_AndSavesNothing()
		{
			var (patient, doctor, room, command) = Arrange();
			command.IdempotencyKey = "key-1";
			var firstAppointmentId = Guid.NewGuid();
			_idempotency.Find("user-1", CreateAppointmentHandler.Operation, "key-1").Returns(Task.FromResult<IdempotencyRecord?>(
				PreviousRecord("key-1", FingerprintOf(patient, doctor, room, command), firstAppointmentId)));

			var id = await Handler().Handle(command);

			Assert.Equal(firstAppointmentId, id);
			await AssertNothingWasSaved();
			await _idempotency.DidNotReceiveWithAnyArgs().Add(default!);
			await _repository.DidNotReceiveWithAnyArgs().DuplicateAppointmentTime(default, default, default);
			await _unitOfWork.Received(1).Rollback(); // only to release the locks
		}

		[Fact]
		public async Task Handle_TheSameKeyWithAnotherRequest_ThrowsIdempotencyKeyReused_AndSavesNothing()
		{
			var (_, _, _, command) = Arrange();
			command.IdempotencyKey = "key-1";
			_idempotency.Find("user-1", CreateAppointmentHandler.Operation, "key-1").Returns(Task.FromResult<IdempotencyRecord?>(
				PreviousRecord("key-1", "the-hash-of-another-request", Guid.NewGuid())));

			await Assert.ThrowsAsync<IdempotencyKeyReusedException>(() => Handler().Handle(command));

			await AssertNothingWasSaved();
			await _unitOfWork.Received(1).Rollback();
		}

		[Fact]
		public async Task Handle_AClashWithAKey_DoesNotSaveTheKey_SoItCanBeRetried()
		{
			var (_, doctor, _, command) = Arrange();
			command.IdempotencyKey = "key-1";
			_repository.DuplicateAppointmentTime(doctor.Id, command.Start, command.End).Returns(Task.FromResult(true));

			await Assert.ThrowsAsync<ValidationExceptions>(() => Handler().Handle(command));

			await _idempotency.DidNotReceiveWithAnyArgs().Add(default!);
		}

		[Fact]
		public async Task Handle_AKeyWithoutAnAuthenticatedUser_ThrowsForbidden()
		{
			var (_, _, _, command) = Arrange();
			command.IdempotencyKey = "key-1";
			_currentUser.UserId.Returns((string?)null);

			await Assert.ThrowsAsync<ForbiddenException>(() => Handler().Handle(command));

			await _unitOfWork.DidNotReceive().BeginExclusive(Arg.Any<IEnumerable<string>>());
		}

		[Fact]
		public void Fingerprint_ChangesWithAnyPartOfTheRequest_AndIgnoresTheKindOfTheDates()
		{
			var (patient, doctor, room) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
			var start = new DateTime(2030, 1, 15, 14, 0, 0, DateTimeKind.Utc);
			var interval = new TimeInterval(start, start.AddHours(1));

			var same = CreateAppointmentHandler.Fingerprint(patient, doctor, room, interval);

			Assert.Equal(same, CreateAppointmentHandler.Fingerprint(patient, doctor, room,
				new TimeInterval(DateTime.SpecifyKind(start, DateTimeKind.Unspecified), start.AddHours(1))));
			Assert.NotEqual(same, CreateAppointmentHandler.Fingerprint(Guid.NewGuid(), doctor, room, interval));
			Assert.NotEqual(same, CreateAppointmentHandler.Fingerprint(patient, Guid.NewGuid(), room, interval));
			Assert.NotEqual(same, CreateAppointmentHandler.Fingerprint(patient, doctor, Guid.NewGuid(), interval));
			Assert.NotEqual(same, CreateAppointmentHandler.Fingerprint(patient, doctor, room, new TimeInterval(start, start.AddHours(2))));
		}

		[Fact]
		public void Handle_InvalidTimeInterval_ThrowsBusinessRuleException()
		{
			var start = DateTime.UtcNow.AddHours(3);
			var end = DateTime.UtcNow.AddHours(1); // End before Start

			Assert.Throws<BusinessRuleException>(() => new AppuntaMed.Domain.ValueObjects.TimeInterval(start, end));
		}
	}
}
