using AppuntaMed.Application.Exceptions;
using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Interfaces.Security;
using AppuntaMed.Application.Outbox;
using AppuntaMed.Application.Security;
using AppuntaMed.Application.Utilities.Mediator;
using AppuntaMed.Domain.Entities;
using AppuntaMed.Domain.ValueObjects;
using System.Text.Json;

namespace AppuntaMed.Application.UseCases.Appointments.Commands.CreateAppointment
{
	public class CreateAppointmentHandler(IAppointmentRepository repository, IUnitOfWork unitOfWork, IOutboxRepository outbox,
		IPatientRepository patientRepo, IDoctorRepository doctorRepo, IConsultingRoomRepository consultingRoomRepo,
		ICurrentUserService currentUser, TimeProvider timeProvider) : IRequestHandler<CreateAppointmentCommand, Guid>
	{
		public async Task<Guid> Handle(CreateAppointmentCommand request)
		{
			await currentUser.EnsureActsAsPatient(request.PatientId, patientRepo);

			var patient = await patientRepo.GetById(request.PatientId)
                ?? throw new NotFoundException("Patient not found");
			var doctor = await doctorRepo.GetById(request.DoctorId)
				?? throw new NotFoundException("Doctor not found");
			var consultingRoom = await consultingRoomRepo.GetById(request.ConsultingRoomId)
			    ?? throw new NotFoundException("Consulting room not found");


			var interval = new TimeInterval(request.Start, request.End);
			var appointment = new Appointment(patient.Id, doctor.Id, consultingRoom.Id, interval, timeProvider);
			appointment.AssignReferences(patient, doctor, consultingRoom);

			// The checks below and the insert must not be interleaved with another booking of the same doctor,
			// room or patient: the locks are held until Commit (or Rollback), so the second request waits and then
			// sees the first one's appointment.
			await unitOfWork.BeginExclusive(
			[
				$"appointment:doctor:{doctor.Id}",
                $"appointment:consulting-room:{consultingRoom.Id}",
                $"appointment:patient:{patient.Id}"
			]);

			try
			{
				if (await repository.DuplicateAppointmentTime(doctor.Id, interval.Start, interval.End))
					throw new ValidationExceptions("Already exists an appointment scheduled on that time");
				
	            if (await repository.OverlapsForConsultingRoom(consultingRoom.Id, interval.Start, interval.End))
					throw new ValidationExceptions("The consulting room is already booked on that time");
				
	            if (await repository.OverlapsForPatient(patient.Id, interval.Start, interval.End))
					throw new ValidationExceptions("The patient already has an appointment scheduled on that time");
				
				await repository.Add(appointment);
				
	            // Same transaction as the appointment: either both are saved or none. The email is sent later by the outbox job.
				var confirmation = new OutboxMessage(
					OutboxMessageTypes.AppointmentConfirmation,
					JsonSerializer.Serialize(appointment.ToDTO()),
					timeProvider.GetUtcNow().UtcDateTime);
				
				await outbox.Add(confirmation);
				await unitOfWork.Commit();
			}
			catch (Exception)
			{
				await unitOfWork.Rollback();
				throw;
			}

			return appointment.Id;
		}
	}
}
