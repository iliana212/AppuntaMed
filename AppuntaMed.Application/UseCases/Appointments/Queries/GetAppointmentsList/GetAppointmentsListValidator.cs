using FluentValidation;

namespace AppuntaMed.Application.UseCases.Appointments.Queries.GetAppointmentsList
{
	public class GetAppointmentsListValidator : AbstractValidator<GetAppointmentsListQuery>
	{
		public GetAppointmentsListValidator()
		{
			// Without a range the query silently returned nothing (both dates defaulted to DateTime.MinValue).
			RuleFor(x => x.End)
				.GreaterThan(x => x.Start).WithMessage("End must be after Start");

			RuleFor(x => x.Page)
                .GreaterThanOrEqualTo(1).WithMessage("{PropertyName} must be 1 or greater");
			
			RuleFor(x => x.PageSize)
				.InclusiveBetween(1, 100).WithMessage("{PropertyName} must be between {From} and {To}");
		}
	}
}
