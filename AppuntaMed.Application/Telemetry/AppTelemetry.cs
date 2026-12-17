using System.Diagnostics;

namespace AppuntaMed.Application.Telemetry
{
	/// <summary>
	/// The application's own trace spans (System.Diagnostics, part of .NET: the Application layer needs no package).
	/// StartActivity returns null when nobody is listening, so using it costs nothing without OpenTelemetry.
	/// Tags carry ids and flags only: never names, emails or other personal data.
	/// </summary>
	public static class AppTelemetry
	{
		public const string SourceName = "AppuntaMed";

		public static readonly ActivitySource Source = new(SourceName);
	}
}
