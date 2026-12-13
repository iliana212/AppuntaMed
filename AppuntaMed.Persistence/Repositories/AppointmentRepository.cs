using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Interfaces.Repositories.Models;
using AppuntaMed.Domain.Entities;
using AppuntaMed.Persistence.Utilities;
using Microsoft.EntityFrameworkCore;

namespace AppuntaMed.Persistence.Repositories
{
	public class AppointmentRepository : Repository<Appointment>, IAppointmentRepository
	{
		private readonly AppuntaMedDbContext _context;

		public AppointmentRepository(AppuntaMedDbContext context) : base(context)
		{
			_context = context;
		}

		public async Task<bool> AnyForConsultingRoom(Guid consultingRoomId)
		{
			return await _context.Appointments.AnyAsync(x => x.ConsultingRoomId == consultingRoomId);
		}

		public async Task<bool> AnyForDoctor(Guid doctorId)
		{
			return await _context.Appointments.AnyAsync(x => x.DoctorId == doctorId);
		}

		public async Task<bool> AnyForPatient(Guid patientId)
		{
			return await _context.Appointments.AnyAsync(x => x.PatientId == patientId);
		}

		public async Task<bool> DuplicateAppointmentTime(Guid doctorId, DateTime start, DateTime end)
		{
			return await _context.Appointments.Where(x => x.DoctorId == doctorId
				&& x.Status == Domain.Enums.AppointmentStatus.Scheduled
				&& start < x.TimeInterval.End
				&& end > x.TimeInterval.Start).AnyAsync();
		}

		new public async Task<Appointment?> GetById(Guid id)
		{
			return await _context.Appointments
				.Include(x => x.Doctor)
				.Include(x => x.Patient)
				.Include(x => x.ConsultingRoom)
				.FirstOrDefaultAsync(x => x.Id == id);
		}

		public async Task<IEnumerable<Appointment>> GetFilterData(AppointmentsFilterDTO filterDTO)
		{
			return await Filter(filterDTO)
				.Include(x => x.Doctor)
				.Include(x => x.Patient)
				.Include(x => x.ConsultingRoom)
				.OrderBy(x => x.TimeInterval.Start)
                .ThenBy(x => x.Id)
                .ToListAsync();
		}

		public async Task<IEnumerable<Appointment>> GetPage(AppointmentsFilterDTO filterDTO, int page, int pageSize)
		{
			return await Filter(filterDTO)
				.Include(x => x.Doctor)
				.Include(x => x.Patient)
				.Include(x => x.ConsultingRoom)				
				.OrderBy(x => x.TimeInterval.Start) // Start alone is not unique: without the id, two appointments at the same time could swap pages.
				.ThenBy(x => x.Id)
				.Pagination(page, pageSize)
				.ToListAsync();
		}

		public async Task<int> CountFilterData(AppointmentsFilterDTO filterDTO)
		{
			return await Filter(filterDTO).CountAsync();
		}

        private IQueryable<Appointment> Filter(AppointmentsFilterDTO filterDTO)
        {
			var queryable = _context.Appointments.AsQueryable();

			if (filterDTO.ConsultingRoomId is not null)
				queryable = queryable.Where(x => x.ConsultingRoomId == filterDTO.ConsultingRoomId);

			if (filterDTO.DoctorId is not null)
				queryable = queryable.Where(x => x.DoctorId == filterDTO.DoctorId);

			if (filterDTO.PatientId is not null)
				queryable = queryable.Where(x => x.PatientId == filterDTO.PatientId);

			if (filterDTO.Status is not null)
				queryable = queryable.Where(x => x.Status == filterDTO.Status);

			return queryable.Where(x => x.TimeInterval.Start >= filterDTO.Start
                && x.TimeInterval.End <= filterDTO.End);
		}

		public async Task<bool> OverlapsForConsultingRoom(Guid consultingRoomId, DateTime start, DateTime end)
		{
			return await _context.Appointments.AnyAsync(x => x.ConsultingRoomId == consultingRoomId
				&& x.Status == Domain.Enums.AppointmentStatus.Scheduled
                && start < x.TimeInterval.End
                && end > x.TimeInterval.Start);
		}

		public async Task<bool> OverlapsForPatient(Guid patientId, DateTime start, DateTime end)
		{
			return await _context.Appointments.AnyAsync(x => x.PatientId == patientId
                && x.Status == Domain.Enums.AppointmentStatus.Scheduled
                && start < x.TimeInterval.End
                && end > x.TimeInterval.Start);
		}
	}
}
