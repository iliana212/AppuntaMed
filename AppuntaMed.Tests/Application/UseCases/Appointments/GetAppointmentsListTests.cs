using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Interfaces.Repositories.Models;
using AppuntaMed.Application.Interfaces.Security;
using AppuntaMed.Application.UseCases.Appointments.Queries.GetAppointmentsList;
using AppuntaMed.Domain.Entities;
using AppuntaMed.Domain.ValueObjects;
using AppuntaMed.Persistence.Repositories;
using NSubstitute;

namespace AppuntaMed.Tests.Application.UseCases.Appointments
{
	public class GetAppointmentsListTests
	{
		private readonly IAppointmentRepository _repository = Substitute.For<IAppointmentRepository>();
		private readonly IDoctorRepository _doctorRepo = Substitute.For<IDoctorRepository>();
		private readonly IPatientRepository _patientRepo = Substitute.For<IPatientRepository>();
		private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();

		[Fact]
		public async Task Handle_ReturnsListOfAppointments_WhenAppointmentsExist()
		{
			// Arrange
			var patient = new Patient("Ana", "López", new DateTime(1990, 1, 1), new PhoneNumber("5551234"), new Email("ana@example.com"), "xxxxx");
			var doctor = new Doctor("Carlos", "Pérez", Guid.NewGuid(), null, new Email("carlos@example.com"), new PhoneNumber("5555678"), "xxxxx"); var consultingRoom = new ConsultingRoom("Room A");
			var interval = new TimeInterval(DateTime.UtcNow.AddHours(1), DateTime.UtcNow.AddHours(2));

			var appointment = new Appointment(patient.Id, doctor.Id, consultingRoom.Id, interval);
			appointment.AssignReferences(patient, doctor, consultingRoom);
			
			var appointments = new List<Appointment>
			{
				appointment
			};

			_repository.GetPage(Arg.Any<AppointmentsFilterDTO>(), Arg.Any<int>(), Arg.Any<int>())
				.Returns(Task.FromResult(appointments.AsEnumerable()));

			_repository.CountFilterData(Arg.Any<AppointmentsFilterDTO>()).Returns(Task.FromResult(1));

			var handler = new GetAppointmentsListHandler(_repository, _doctorRepo, _patientRepo, _currentUser);
			var query = new GetAppointmentsListQuery();

			// Act
			var result = await handler.Handle(query);

			// Assert
			Assert.NotNull(result);
			Assert.Single(result.Items);
			Assert.Equal(1, result.Total);
			Assert.Equal($"{patient.FirstName} {patient.LastName}", result.Items[0].Patient);
			Assert.Equal($"{doctor.FirstName} {doctor.LastName}", result.Items[0].Doctor);
			Assert.Equal(consultingRoom.Name, result.Items[0].ConsultingRoom);
			Assert.Equal(interval.Start, result.Items[0].Start);
			Assert.Equal(interval.End, result.Items[0].End);
		}

		[Fact]
		public async Task Handle_ReturnsEmptyList_WhenNoAppointmentsExist()
		{
			// Arrange
			_repository.GetPage(Arg.Any<AppointmentsFilterDTO>(), Arg.Any<int>(), Arg.Any<int>())
				.Returns(Task.FromResult(Enumerable.Empty<Appointment>()));

			_repository.CountFilterData(Arg.Any<AppointmentsFilterDTO>()).Returns(Task.FromResult(0));

			var handler = new GetAppointmentsListHandler(_repository, _doctorRepo, _patientRepo, _currentUser);
			var query = new GetAppointmentsListQuery();

			// Act
			var result = await handler.Handle(query);

			// Assert
			Assert.NotNull(result);
			Assert.Empty(result.Items);
			Assert.Equal(0, result.Total);
		}

		[Fact]
		public async Task Handle_AsksTheRepositoryForTheRequestedPage_AndReturnsTheTotalOfAllThePages()
		{
			_repository.GetPage(Arg.Any<AppointmentsFilterDTO>(), 3, 5)
				.Returns(Task.FromResult(Enumerable.Empty<Appointment>()));
			_repository.CountFilterData(Arg.Any<AppointmentsFilterDTO>()).Returns(Task.FromResult(42));

			var handler = new GetAppointmentsListHandler(_repository, _doctorRepo, _patientRepo, _currentUser);

			var result = await handler.Handle(new GetAppointmentsListQuery { Page = 3, PageSize = 5 });

			Assert.Equal(42, result.Total);
			await _repository.Received(1).GetPage(Arg.Any<AppointmentsFilterDTO>(), 3, 5);
		}

		[Fact]
		public async Task Handle_TheDefaultPageIsTheFirstOneWithTenItems()
		{
			_repository.GetPage(Arg.Any<AppointmentsFilterDTO>(), Arg.Any<int>(), Arg.Any<int>())
				.Returns(Task.FromResult(Enumerable.Empty<Appointment>()));

			var handler = new GetAppointmentsListHandler(_repository, _doctorRepo, _patientRepo, _currentUser);

			await handler.Handle(new GetAppointmentsListQuery());

			await _repository.Received(1).GetPage(Arg.Any<AppointmentsFilterDTO>(), 1, 10);
		}

		[Fact]
		public async Task Handle_MapsAppointmentsToDTOsCorrectly()
		{
			// Arrange
			var patient = new Patient("Ana", "López", new DateTime(1990, 1, 1), new PhoneNumber("5551234"), new Email("ana@example.com"), "xxxxx");
			var doctor = new Doctor("Carlos", "Pérez", Guid.NewGuid(), null, new Email("carlos@example.com"), new PhoneNumber("5555678"), "xxxxx"); var consultingRoom = new ConsultingRoom("Room A");
			var interval = new TimeInterval(DateTime.UtcNow.AddHours(1), DateTime.UtcNow.AddHours(2));

			var appointment = new Appointment(patient.Id, doctor.Id, consultingRoom.Id, interval);
			appointment.AssignReferences(patient, doctor, consultingRoom);

			_repository.GetPage(Arg.Any<AppointmentsFilterDTO>(), Arg.Any<int>(), Arg.Any<int>())
				.Returns(Task.FromResult(new List<Appointment> { appointment }.AsEnumerable()));

			_repository.CountFilterData(Arg.Any<AppointmentsFilterDTO>()).Returns(Task.FromResult(1));

			var handler = new GetAppointmentsListHandler(_repository, _doctorRepo, _patientRepo, _currentUser);
			var query = new GetAppointmentsListQuery();

			// Act
			var result = await handler.Handle(query);
			var dto = result.Items.First();

			// Assert
			Assert.Equal($"{patient.FirstName} {patient.LastName}", dto.Patient);
			Assert.Equal($"{doctor.FirstName} {doctor.LastName}", dto.Doctor);
			Assert.Equal(consultingRoom.Name, dto.ConsultingRoom);
			Assert.Equal(interval.Start, dto.Start);
			Assert.Equal(interval.End, dto.End);
			Assert.Equal(appointment.Status.ToString(), dto.Status);
		}
	}
}
