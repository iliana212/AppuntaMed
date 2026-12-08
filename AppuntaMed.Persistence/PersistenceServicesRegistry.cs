using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Persistence.Repositories;
using AppuntaMed.Persistence.Seeding;
using AppuntaMed.Persistence.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AppuntaMed.Persistence
{
	public static class PersistenceServicesRegistry
	{
		public static IServiceCollection AddPersistenceServices(this IServiceCollection services, bool seedDemoData = false) // Opt-in (Seeding:DemoData)
		{
			//services.AddDbContext<AppuntaMedDbContext>(options => options.UseSqlServer("name=AppuntaMedSqlServer"));
			services.AddDbContext<AppuntaMedDbContext>((serviceProvider, options) =>
			{
				options.UseSqlServer("name=AppuntaMedSqlServer");
				
				if (seedDemoData)
				{
					var timeProvider = serviceProvider.GetService<TimeProvider>() ?? TimeProvider.System;

					options
					.UseSeeding((context, _) => DemoDataSeeder.Seed(context, timeProvider.GetUtcNow().UtcDateTime))
                    .UseAsyncSeeding((context, _, cancellationToken) => DemoDataSeeder.SeedAsync(context, timeProvider.GetUtcNow().UtcDateTime, cancellationToken));
				}
			});

			services.AddScoped<IConsultingRoomRepository, ConsultingRoomRepository>();

			services.AddScoped<IPatientRepository, PatientRepository>();

			services.AddScoped<IDoctorRepository, DoctorRepository>();

			services.AddScoped<IAppointmentRepository, AppointmentRepository>();

			services.AddScoped<IProfessionRepository, ProfessionRepository>();

			services.AddScoped<IOutboxRepository, OutboxRepository>();

			services.AddScoped<IIdempotencyRepository, IdempotencyRepository>();

			services.AddScoped<IUnitOfWork, UnitOfWorkEFCore>();
			
			return services;
		}
	}
}
