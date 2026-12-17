using AppuntaMed.Application.Exceptions;
using AppuntaMed.Application.Idempotency;
using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Interfaces.Security;
using AppuntaMed.Application.Outbox;
using AppuntaMed.Application.Security;
using AppuntaMed.Application.Telemetry;
using AppuntaMed.Application.Utilities.Mediator;
using AppuntaMed.Domain.Entities;
using AppuntaMed.Domain.ValueObjects;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AppuntaMed.Application.UseCases.Appointments.Commands.CreateAppointment
{
	public class CreateAppointmentHandler(IAppointmentRepository repository, IUnitOfWork unitOfWork, IOutboxRepository outbox,
		IIdempotencyRepository idempotency, IPatientRepository patientRepo, IDoctorRepository doctorRepo, IConsultingRoomRepository consultingRoomRepo, 
		ICurrentUserService currentUser, TimeProvider timeProvider) : IRequestHandler<CreateAppointmentCommand, Guid>
	{
		public const string Operation = "CreateAppointment";

		public async Task<Guid> Handle(CreateAppointmentCommand request)
		{
			using var activity = AppTelemetry.Source.StartActivity("appuntamed.appointments.create");
			activity?.SetTag("doctor.id", request.DoctorId);
			activity?.SetTag("idempotency.key_sent", request.IdempotencyKey is not null);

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

			var idempotencyKey = request.IdempotencyKey;
			var userId = idempotencyKey is null ? null : currentUser.UserId
				?? throw new ForbiddenException("An idempotency key needs an authenticated user");
			var fingerprint = Fingerprint(patient.Id, doctor.Id, consultingRoom.Id, interval);

			// The checks below and the insert must not be interleaved with another booking of the same doctor,
			// room or patient: the locks are held until Commit (or Rollback), so the second request waits and then
			// sees the first one's appointment.
			var locks = new List<string>
            { 
				$"appointment:doctor:{doctor.Id}",
                $"appointment:consulting-room:{consultingRoom.Id}",
                $"appointment:patient:{patient.Id}"
			};

			// Two requests with the same key at the same time also wait for each other: the second one finds the first one's record.
			if (idempotencyKey is not null)
				locks.Add($"idempotency:{Hash($"{userId}|{Operation}|{idempotencyKey}")}");
			
			await unitOfWork.BeginExclusive(locks);

			try
			{
				if (idempotencyKey is not null)
				{
					var previous = await idempotency.Find(userId!, Operation, idempotencyKey);

					if (previous is not null)
					{
						if (!previous.IsSameRequest(fingerprint))
							throw new IdempotencyKeyReusedException("This Idempotency-Key was already used with a different request");
						
						// A retry: nothing to save. Rolling back only releases the locks.
						await unitOfWork.Rollback();
						activity?.SetTag("idempotency.replay", true);
						return previous.ResourceId;
					}
				}

				if (await repository.DuplicateAppointmentTime(doctor.Id, interval.Start, interval.End))
					throw new ValidationExceptions("Already exists an appointment scheduled on that time");
				
	            if (await repository.OverlapsForConsultingRoom(consultingRoom.Id, interval.Start, interval.End))
					throw new ValidationExceptions("The consulting room is already booked on that time");
				
	            if (await repository.OverlapsForPatient(patient.Id, interval.Start, interval.End))
					throw new ValidationExceptions("The patient already has an appointment scheduled on that time");
				
				await repository.Add(appointment);

				var now = timeProvider.GetUtcNow().UtcDateTime;

				// Same transaction as the appointment: either both are saved or none. The email is sent later by the outbox job.
				await outbox.Add(new OutboxMessage(
					OutboxMessageTypes.AppointmentConfirmation,
					JsonSerializer.Serialize(appointment.ToDTO()),
					now));

				if (idempotencyKey is not null)
					await idempotency.Add(new IdempotencyRecord(userId!, Operation, idempotencyKey, fingerprint, appointment.Id, now));

				await unitOfWork.Commit();
			}
			catch (Exception)
			{
				await unitOfWork.Rollback();
				throw;
			}

			activity?.SetTag("appointment.id", appointment.Id);

			return appointment.Id;
		}

		/// <summary>What identifies a request: the same key with another fingerprint is a mistake of the client, not a retry.</summary>
		public static string Fingerprint(Guid patientId, Guid doctorId, Guid consultingRoomId, TimeInterval interval) => 
			Hash($"{patientId}|{doctorId}|{consultingRoomId}|{interval.Start.Ticks}|{interval.End.Ticks}");

		private static string Hash(string value) => 
			Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
	}
}
