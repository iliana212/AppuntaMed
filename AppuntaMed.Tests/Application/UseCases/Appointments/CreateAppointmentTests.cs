using AppuntaMed.Application.Exceptions;
using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Interfaces.Security;
using AppuntaMed.Application.Outbox;
using AppuntaMed.Application.UseCases.Appointments.Commands.CreateAppointment;
using AppuntaMed.Domain.Entities;
using AppuntaMed.Domain.Exceptions;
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
		private readonly IPatientRepository _patients = Substitute.For<IPatientRepository>();
		private readonly IDoctorRepository _doctors = Substitute.For<IDoctorRepository>();
		private readonly IConsultingRoomRepository _rooms = Substitute.For<IConsultingRoomRepository>();
		private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
		private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2030, 1, 15, 12, 0, 0, TimeSpan.Zero));

		private CreateAppointmentHandler Handler() => 
			new(_repository, _unitOfWork, _outbox, _patients, _doctors, _rooms, _currentUser, _clock);

		/// <summary>A patient, a doctor and a room that exist, and a valid command to book them tomorrow.</summary>
		private (Patient Patient, Doctor Doctor, ConsultingRoom Room, CreateAppointmentCommand Command) Arrange()
		{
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

		[Fact]
		public void Handle_InvalidTimeInterval_ThrowsBusinessRuleException()
		{
			var start = DateTime.UtcNow.AddHours(3);
			var end = DateTime.UtcNow.AddHours(1); // End before Start

			Assert.Throws<BusinessRuleException>(() => new AppuntaMed.Domain.ValueObjects.TimeInterval(start, end));
		}
	}
}
