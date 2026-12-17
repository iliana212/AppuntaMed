using AppuntaMed.Application.Telemetry;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace AppuntaMed.Tests.Utilities
{
	/// <summary>
	/// Collects the spans of the application's ActivitySource while it is alive. The source is global to the process
	/// and tests run in parallel, so a test must pick its spans by something that is unique to it (an id).
	/// </summary>
	public sealed class ActivityCapture : IDisposable
	{
		private readonly ActivityListener _listener;

		public ConcurrentBag<Activity> Stopped { get; } = [];

		public ActivityCapture()
		{
			_listener = new ActivityListener
			{
				ShouldListenTo = source => source.Name == AppTelemetry.SourceName,
				Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
				ActivityStopped = Stopped.Add
			};

			ActivitySource.AddActivityListener(_listener);
		}

        public void Dispose() => _listener.Dispose();
    }
}
