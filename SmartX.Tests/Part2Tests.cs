using System.Globalization;
using SmartX.Api.Models;
using SmartX.Api.Services;

// Automated tests for the Part 2 queues, sets and undo stack, added after
// lecturer feedback (Microsoft Docs, 2026; IIE, 2026).

namespace SmartX.Tests;

public class PipelineTests
{
	private static TelemetryEnvelope Moisture(string device, double value) => new()
	{
		DeviceId = device,
		SensorType = "Moisture",
		NumericValue = value,
		RawValue = value.ToString(CultureInfo.InvariantCulture),
		Unit = "%",
		Timestamp = DateTime.UtcNow
	};

	[Fact]
	public async Task CriticalAlert_OvertakesTheStandardBacklog()
	{
		var pipeline = new TelemetryPipeline();
		pipeline.Enqueue(Moisture("normal-1", 50));
		pipeline.Enqueue(Moisture("normal-2", 55));
		pipeline.Enqueue(Moisture("normal-3", 60));
		pipeline.Enqueue(Moisture("critical", 5));          // below 20 = critical

		var first = await pipeline.DequeueAsync(CancellationToken.None);

		Assert.Equal("critical", first.DeviceId);
		Assert.Equal(AlertSeverity.Critical, first.Severity);
		Assert.Equal(3, pipeline.StandardDepth);             // the backlog is untouched
	}

	[Fact]
	public async Task StandardLane_StaysFirstInFirstOut()
	{
		var pipeline = new TelemetryPipeline();
		pipeline.Enqueue(Moisture("first", 50));
		pipeline.Enqueue(Moisture("second", 55));

		var a = await pipeline.DequeueAsync(CancellationToken.None);
		var b = await pipeline.DequeueAsync(CancellationToken.None);

		Assert.Equal("first", a.DeviceId);
		Assert.Equal("second", b.DeviceId);
	}
}

public class AlertTrackerTests
{
	[Fact]
	public void RepeatedCriticalReadings_RaiseTheFaultOnlyOnce()
	{
		var tracker = new AlertTracker();
		var reading = new TelemetryEnvelope
		{
			DeviceId = "dev-1",
			SensorType = "Moisture",
			NumericValue = 5,
			Timestamp = DateTime.UtcNow
		};
		AlertClassifier.Classify(reading);

		tracker.Evaluate(reading);
		tracker.Evaluate(reading);                           // same fault again

		var counts = tracker.GetCounts();
		Assert.Equal(1, counts.ActiveFaults);                // the HashSet kept one copy
		Assert.Equal(1L, counts.DuplicatesSuppressed);
	}

	[Fact]
	public void Alerts_TrackUniqueCategoriesAndDates()
	{
		var tracker = new AlertTracker();

		// Two critical readings on the same sensor type, one on a different type.
		foreach (var (device, sensor) in new[] { ("dev-1", "Moisture"), ("dev-2", "Moisture"), ("dev-1", "Wattage") })
		{
			var reading = new TelemetryEnvelope
			{
				DeviceId = device,
				SensorType = sensor,
				NumericValue = sensor == "Moisture" ? 5 : 950,
				Timestamp = DateTime.UtcNow
			};
			AlertClassifier.Classify(reading);
			tracker.Evaluate(reading);
		}
		tracker.MarkDisconnected("dev-3");

		var snapshot = tracker.GetSnapshot();

		// Moisture appears twice but is stored once; the disconnect adds "Offline".
		Assert.Equal(new[] { "Moisture", "Offline", "Wattage" }, snapshot.AlertCategories);
		Assert.Single(snapshot.AlertDates);                  // everything happened today
	}
}

public class UndoTests
{
	private static CommandService NewService()
	{
		var registry = new DeviceRegistry();
		var engine = new SuggestionEngine(registry, new AlertTracker(), new TelemetryHistory());
		return new CommandService(registry, engine);
	}

	[Fact]
	public void Undo_OnAnEmptyStack_ReturnsNull()
	{
		var commands = NewService();

		Assert.Null(commands.Undo());
		Assert.Equal(0, commands.UndoDepth);
	}

	[Fact]
	public void AFailedCommand_IsNotPutOnTheUndoStack()
	{
		var commands = NewService();

		commands.Execute(new CommandRequest { DeviceId = "no-such-device", Actuator = "Valve", State = true });

		Assert.Equal(0, commands.UndoDepth);
	}

	private const string Mac = "24:6F:28:01:00:03";

	// Reads the current Valve override of a device (null = none).
	private static bool? ValveOverride(DeviceRegistry registry)
	{
		return registry.GetAllOverrides().TryGetValue(Mac, out var overrides)
			   && overrides.TryGetValue("Valve", out bool state)
			? state
			: null;
	}

	[Fact]
	public void Undo_RevertsCommandsNewestFirst()
	{
		var registry = new DeviceRegistry();
		registry.Register(new SensorRegistration { MacAddress = Mac, Location = "Zone 1", Category = "Actuator" });
		var engine = new SuggestionEngine(registry, new AlertTracker(), new TelemetryHistory());
		var commands = new CommandService(registry, engine);

		commands.Execute(new CommandRequest { DeviceId = Mac, Actuator = "Valve", State = true });
		commands.Execute(new CommandRequest { DeviceId = Mac, Actuator = "Valve", State = false });

		Assert.Equal(2, commands.UndoDepth);
		Assert.Equal<bool?>(false, ValveOverride(registry));   // the last command is active

		commands.Undo();                                        // reverts the newest: back to open
		Assert.Equal<bool?>(true, ValveOverride(registry));

		commands.Undo();                                        // reverts the first: back to automatic
		Assert.Null(ValveOverride(registry));
		Assert.Equal(0, commands.UndoDepth);
	}
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Unit testing C# in .NET using dotnet test and xUnit. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-csharp-with-xunit> [Accessed ...].
*/