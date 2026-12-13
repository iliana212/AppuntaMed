using AppuntaMed.Application.Interfaces.Repositories.Models;
using AppuntaMed.Application.Utilities.Mediator;
using AppuntaMed.Application.Utilities.Shared;

namespace AppuntaMed.Application.UseCases.Appointments.Queries.GetAppointmentsList
{
	public class GetAppointmentsListQuery : AppointmentsFilterDTO, IRequest<PaginationDTO<AppointmentsListDTO>>
	{
		public int Page { get; set; } = 1;
		public int PageSize { get; set; } = 10;
	}
}
