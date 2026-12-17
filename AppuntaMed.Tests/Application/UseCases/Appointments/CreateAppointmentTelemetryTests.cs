using AppuntaMed.Application.Idempotency;
using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Interfaces.Security;
using AppuntaMed.Application.UseCases.Appointments.Commands.CreateAppointment;
using AppuntaMed.Domain.Entities;
using AppuntaMed.Domain.ValueObjects;
using AppuntaMed.Tests.Utilities;
using NSubstitute;
using System.Diagnostics;

namespace AppuntaMed.Tests.Application.UseCases.Appointments
{
	public class CreateAppointmentTelemetryTests
	{
		private readonly IAppointmentRepository _repository = Substitute.For<IAppointmentRepository>();
		private readonly IIdempotencyRepository _idempotency = Substitute.For<IIdempotencyRepository>();
		private readonly IPatientRepository _patients = Substitute.For<IPatientRepository>();
		private readonly IDoctorRepository _doctors = Substitute.For<IDoctorRepository>();
		private readonly IConsultingRoomRepository _rooms = Substitute.For<IConsultingRoomRepository>();
		private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
		private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2030, 1, 15, 12, 0, 0, TimeSpan.Zero));

		private (Doctor Doctor, CreateAppointmentCommand Command, Patient Patient, ConsultingRoom Room) Arrange()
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

			return (doctor, command, patient, room);
		}

		private CreateAppointmentHandler Handler() =>
			new(_repository, Substitute.For<IUnitOfWork>(), Substitute.For<IOutboxRepository>(), _idempotency,
				_patients, _doctors, _rooms, _currentUser, _clock);

		private static Activity SpanOf(ActivityCapture capture, Doctor doctor) =>
			Assert.Single(capture.Stopped, a => a.GetTagItem("doctor.id") is Guid id && id == doctor.Id);

		[Fact]
		public async Task ABooking_HasASpan_WithTheIdOfTheNewAppointment()
		{
			using var capture = new ActivityCapture();
			var (doctor, command, _, _) = Arrange();

			var id = await Handler().Handle(command);

			var span = SpanOf(capture, doctor);
			Assert.Equal("appuntamed.appointments.create", span.OperationName);
			Assert.Equal(id, span.GetTagItem("appointment.id"));
			Assert.Equal(false, span.GetTagItem("idempotency.key_sent"));
			Assert.Null(span.GetTagItem("idempotency.replay"));
		}

		[Fact]
		public async Task ARetryWithTheSameKey_IsMarkedAsAReplayInTheSpan()
		{
			using var capture = new ActivityCapture();
			var (doctor, command, patient, room) = Arrange();
			command.IdempotencyKey = "key-1";
			var fingerprint = CreateAppointmentHandler.Fingerprint(patient.Id, doctor.Id, room.Id, new TimeInterval(command.Start, command.End));
			_idempotency.Find("user-1", CreateAppointmentHandler.Operation, "key-1").Returns(Task.FromResult<IdempotencyRecord?>(
				new IdempotencyRecord("user-1", CreateAppointmentHandler.Operation, "key-1", fingerprint, Guid.NewGuid(), _clock.GetUtcNow().UtcDateTime)));

			await Handler().Handle(command);

			var span = SpanOf(capture, doctor);
			Assert.Equal(true, span.GetTagItem("idempotency.key_sent"));
			Assert.Equal(true, span.GetTagItem("idempotency.replay"));
			Assert.Null(span.GetTagItem("appointment.id"));
		}
	}
}
