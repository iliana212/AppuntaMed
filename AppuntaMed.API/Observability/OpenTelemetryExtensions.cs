using AppuntaMed.Application.Telemetry;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace AppuntaMed.API.Observability
{
	public static class OpenTelemetryExtensions
	{
		/// <summary>
		/// Traces, metrics and logs with OpenTelemetry. The code keeps using ILogger: OpenTelemetry only also sends the logs
		/// (with their trace id, so a log line can be found from its trace and the other way around).
		/// Nothing is exported unless a collector is configured with OTEL_EXPORTER_OTLP_ENDPOINT, so without one
		/// (tests, a plain "dotnet run") it only costs the in-process instrumentation.
		/// </summary>
		public static WebApplicationBuilder AddAppTelemetry(this WebApplicationBuilder builder)
		{
			builder.Logging.AddOpenTelemetry(logging =>
			{
				logging.IncludeFormattedMessage = true;
				logging.IncludeScopes = true;
			});

			var telemetry = builder.Services.AddOpenTelemetry()
               .ConfigureResource(resource => resource.AddService(builder.Environment.ApplicationName))
               .WithMetrics(metrics => metrics
                   .AddAspNetCoreInstrumentation()
                   .AddHttpClientInstrumentation()
                   .AddRuntimeInstrumentation()
                   .AddMeter(AppMetrics.MeterName))
               .WithTracing(tracing => tracing
                   .AddSource(AppTelemetry.SourceName)
                   // The health checks run every few seconds (Docker, monitors): they would bury the real requests.
                   .AddAspNetCoreInstrumentation(options =>
					options.Filter = context => !context.Request.Path.StartsWithSegments("/health"))
                   .AddHttpClientInstrumentation()
                   // SQL spans do not include the statement text (the default): only the duration and the database.
                   .AddSqlClientInstrumentation());

			if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
				telemetry.UseOtlpExporter();

			return builder;
		}
	}
}
