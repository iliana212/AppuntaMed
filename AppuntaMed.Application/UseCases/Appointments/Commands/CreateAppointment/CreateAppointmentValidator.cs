using AppuntaMed.Domain.ValueObjects;
using FluentValidation;

namespace AppuntaMed.Application.UseCases.Appointments.Commands.CreateAppointment
{
	public class CreateAppointmentValidator : AbstractValidator<CreateAppointmentCommand>
	{
		public CreateAppointmentValidator(TimeProvider timeProvider)
		{
			RuleFor(x => x.Start)
				.Must((command, start) => TimeInterval.ToUtc(start) < TimeInterval.ToUtc(command.End))
                .WithMessage("Start date cannot be greater than End date")
                .Must(start => TimeInterval.ToUtc(start) > timeProvider.GetUtcNow().UtcDateTime)
                .WithMessage("Start date cannot be in the past");
		}
	}
}
