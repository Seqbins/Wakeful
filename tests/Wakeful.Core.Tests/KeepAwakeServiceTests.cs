using Wakeful.Core;

namespace Wakeful.Core.Tests;

public sealed class KeepAwakeServiceTests
{
    private sealed class FakeNative : IKeepAwakeNative
    {
        private readonly object _gate = new();

        public List<string> Calls { get; } = [];

        public bool FailKeyPress { get; set; }

        public void SendKeyPress(VirtualKey key)
        {
            lock (_gate)
            {
                Calls.Add("key:" + key.Name);
            }

            if (FailKeyPress)
            {
                throw new InvalidOperationException("blocked");
            }
        }

        public void SetKeepAwake(bool keepAwake)
        {
            lock (_gate)
            {
                Calls.Add(keepAwake ? "stes:on" : "stes:off");
            }
        }

        public int Count(string call)
        {
            lock (_gate)
            {
                return Calls.Count(c => c == call);
            }
        }
    }

    private static readonly TimeSpan Long = TimeSpan.FromHours(1);

    private static KeepAwakeOptions Options(KeepAwakeMode mode, TimeSpan? interval = null) =>
        new(interval ?? Long, KeyCatalog.Default, mode);

    [Fact]
    public void Key_mode_presses_the_key_on_each_pulse_and_never_touches_execution_state()
    {
        var native = new FakeNative();
        using var service = new KeepAwakeService(native, Options(KeepAwakeMode.KeyPress));

        service.Start();
        service.Pulse(service.CurrentGeneration);
        service.Pulse(service.CurrentGeneration);
        service.Stop();

        Assert.Equal(["key:F15", "key:F15"], native.Calls);
        Assert.Equal(2, service.PulseCount);
    }

    [Fact]
    public void Execution_state_mode_sets_the_state_on_start_and_clears_it_on_stop()
    {
        var native = new FakeNative();
        using var service = new KeepAwakeService(native, Options(KeepAwakeMode.ExecutionState));

        service.Start();
        Assert.Equal(["stes:on"], native.Calls);

        service.Stop();
        Assert.Equal(["stes:on", "stes:off"], native.Calls);
        Assert.Equal(0, native.Count("key:F15"));
    }

    [Fact]
    public void Dispose_clears_the_execution_state()
    {
        var native = new FakeNative();
        var service = new KeepAwakeService(native, Options(KeepAwakeMode.ExecutionState));
        service.Start();

        service.Dispose();
        service.Dispose();

        Assert.Equal(["stes:on", "stes:off"], native.Calls);
        Assert.False(service.IsActive);
    }

    [Fact]
    public void Configure_switches_mode_immediately_while_active()
    {
        var native = new FakeNative();
        using var service = new KeepAwakeService(native, Options(KeepAwakeMode.ExecutionState));
        service.Start();

        service.Configure(Options(KeepAwakeMode.KeyPress));
        service.Pulse(service.CurrentGeneration);

        Assert.True(service.IsActive);
        Assert.Equal(["stes:on", "stes:off", "key:F15"], native.Calls);
    }

    [Fact]
    public void Configure_while_inactive_does_not_start()
    {
        var native = new FakeNative();
        using var service = new KeepAwakeService(native, Options(KeepAwakeMode.KeyPress));

        service.Configure(Options(KeepAwakeMode.ExecutionState));

        Assert.False(service.IsActive);
        Assert.Empty(native.Calls);
    }

    [Fact]
    public void Ticks_from_a_stopped_timer_are_ignored()
    {
        var native = new FakeNative();
        using var service = new KeepAwakeService(native, Options(KeepAwakeMode.KeyPress));
        service.Start();
        var oldGeneration = service.CurrentGeneration;

        service.Stop();
        service.Pulse(oldGeneration);
        service.Start();
        service.Pulse(oldGeneration);

        Assert.Empty(native.Calls);
    }

    [Fact]
    public void A_failed_pulse_raises_PulseFailed_and_keeps_running()
    {
        var native = new FakeNative { FailKeyPress = true };
        using var service = new KeepAwakeService(native, Options(KeepAwakeMode.KeyPress));
        Exception? reported = null;
        service.PulseFailed += (_, e) => reported = e.Error;

        service.Start();
        service.Pulse(service.CurrentGeneration);

        Assert.IsType<InvalidOperationException>(reported);
        Assert.True(service.IsActive);
        Assert.Equal(0, service.PulseCount);
    }

    [Fact]
    public void StateChanged_fires_on_toggle()
    {
        using var service = new KeepAwakeService(new FakeNative(), Options(KeepAwakeMode.KeyPress));
        var changes = 0;
        service.StateChanged += (_, _) => changes++;

        service.Toggle();
        service.Toggle();
        service.Stop(); // already stopped: no event

        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task The_timer_pulses_repeatedly_while_active()
    {
        var native = new FakeNative();
        using var service = new KeepAwakeService(native, Options(KeepAwakeMode.KeyPress, TimeSpan.FromMilliseconds(40)));

        service.Start();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (native.Count("key:F15") < 3 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        service.Stop();
        var afterStop = native.Count("key:F15");
        await Task.Delay(200);

        Assert.True(afterStop >= 3, $"expected at least 3 pulses, got {afterStop}");
        Assert.Equal(afterStop, native.Count("key:F15"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3601)]
    public void Intervals_outside_the_allowed_range_are_rejected(int seconds) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new KeepAwakeService(new FakeNative(), Options(KeepAwakeMode.KeyPress, TimeSpan.FromSeconds(seconds))));

    [Fact]
    public void Options_are_built_from_settings()
    {
        var options = KeepAwakeOptions.FromSettings(new AppSettings { IntervalSeconds = 30, Key = "f20", Mode = KeepAwakeMode.ExecutionState });

        Assert.Equal(TimeSpan.FromSeconds(30), options.Interval);
        Assert.Equal("F20", options.Key.Name);
        Assert.Equal(KeepAwakeMode.ExecutionState, options.Mode);
    }
}
