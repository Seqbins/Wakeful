using Wakeful.Core;

namespace Wakeful.Core.Tests;

public sealed class KeepAwakeServiceTests
{
    private sealed class FakeNative : IKeepAwakeNative
    {
        private readonly object _gate = new();

        public List<string> Calls { get; } = [];

        public bool FailKeyPress { get; set; }

        /// <summary>An app running as administrator is in front: Windows drops the press without a word.</summary>
        public bool Blocked { get; set; }

        /// <summary>The lock screen or a UAC prompt: Windows refuses the press.</summary>
        public bool Refused { get; set; }

        /// <summary>The fake GetTickCount clock.</summary>
        public uint Now { get; set; } = 1_000;

        /// <summary>The fake GetLastInputInfo value; a simulated press updates it like Windows does.</summary>
        public uint LastInput { get; set; } = 1_000;

        public List<uint> PressTimes { get; } = [];

        /// <summary>
        /// When true, Windows records a press only after SendInput returns: the read straight
        /// after the press still sees the old time, the next check sees the new one.
        /// </summary>
        public bool StampLate { get; set; }

        private uint? _lateStamp;
        private bool _lateStampSkipped;

        /// <summary>When set, runs once, right after the next clock read of either kind.</summary>
        public Action? AfterNextRead { get; set; }

        private uint ThenRunHook(uint value)
        {
            var hook = AfterNextRead;
            AfterNextRead = null;
            hook?.Invoke();
            return value;
        }

        public uint GetLastInputTick()
        {
            if (_lateStamp is uint stamp)
            {
                if (_lateStampSkipped)
                {
                    // Windows keeps the newest input time: a later user input wins.
                    if ((int)unchecked(stamp - LastInput) > 0)
                    {
                        LastInput = stamp;
                    }

                    _lateStamp = null;
                }
                else
                {
                    _lateStampSkipped = true;
                }
            }

            return ThenRunHook(LastInput);
        }

        public uint GetTickCount() => ThenRunHook(Now);

        /// <summary>The user touches the mouse or keyboard right now.</summary>
        public void UserInput() => LastInput = Now;

        public void SendKeyPress(VirtualKey key)
        {
            lock (_gate)
            {
                Calls.Add("key:" + key.Name);
                PressTimes.Add(Now);
            }

            if (Refused)
            {
                throw new System.ComponentModel.Win32Exception(5);
            }

            if (Blocked)
            {
                return;
            }

            if (StampLate)
            {
                _lateStamp = Now + 15;
                _lateStampSkipped = false;
            }
            else
            {
                LastInput = Now + 15; // Windows stamps the injected event a moment later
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

        Assert.Equal(TimeSpan.FromSeconds(59), options.Interval); // renewals don't follow the interval
        Assert.Equal("F20", options.Key.Name);
        Assert.Equal(KeepAwakeMode.ExecutionState, options.Mode);
    }

    private static KeepAwakeOptions IdleOptions(int intervalSeconds, int idleSeconds) =>
        new(TimeSpan.FromSeconds(intervalSeconds), KeyCatalog.Default, KeepAwakeMode.KeyPress, TimeSpan.FromSeconds(idleSeconds));

    /// <summary>Advances the fake clock one second at a time, running the idle check each second.</summary>
    private static void RunSeconds(KeepAwakeService service, FakeNative native, int seconds, Action<int>? eachSecond = null)
    {
        for (var i = 1; i <= seconds; i++)
        {
            native.Now = unchecked(native.Now + 1000);
            eachSecond?.Invoke(i);
            service.Pulse(service.CurrentGeneration);
        }
    }

    [Fact]
    public void Only_when_idle_never_presses_while_the_user_is_active()
    {
        var native = new FakeNative();
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 30, idleSeconds: 20));
        service.Start();

        // The user does something every 5 seconds for 10 minutes.
        RunSeconds(service, native, 600, s => { if (s % 5 == 0) native.UserInput(); });

        Assert.Empty(native.PressTimes);
        Assert.True(service.IsWaitingForIdle);
    }

    /// <summary>
    /// Regression: input arriving between the two clock reads of one check made the idle time wrap
    /// to about 49 days, so Wakeful pressed while the user was typing.
    /// </summary>
    [Fact]
    public void Only_when_idle_does_not_press_when_input_arrives_during_the_check()
    {
        var native = new FakeNative();
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 30, idleSeconds: 20));
        service.Start();

        RunSeconds(service, native, 5, _ =>
        {
            native.UserInput();
            native.AfterNextRead = () =>
            {
                native.Now += 16;
                native.UserInput();
            };
        });

        Assert.Empty(native.PressTimes);
        Assert.True(service.IsWaitingForIdle);
    }

    [Fact]
    public void Only_when_idle_starts_after_the_idle_time_then_presses_every_interval()
    {
        var native = new FakeNative();
        var start = native.Now;
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 30, idleSeconds: 20));
        service.Start();

        RunSeconds(service, native, 120);

        // First press once the user has been away 20 s, then every 30 s: Wakeful's own presses
        // must not be mistaken for the user coming back.
        Assert.Equal([20u, 50u, 80u, 110u], native.PressTimes.Select(t => (t - start) / 1000));
        Assert.False(service.IsWaitingForIdle);
    }

    [Fact]
    public void Only_when_idle_pauses_when_the_user_returns_and_resumes_after_a_new_idle_period()
    {
        var native = new FakeNative();
        var start = native.Now;
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 30, idleSeconds: 20));
        service.Start();

        // Away until 60 s (presses at 20 and 50), back from 60 s to 90 s, then away again.
        RunSeconds(service, native, 150, s => { if (s is >= 60 and <= 90) native.UserInput(); });

        Assert.Equal([20u, 50u, 110u, 140u], native.PressTimes.Select(t => (t - start) / 1000));
    }

    [Fact]
    public void Only_when_idle_with_an_idle_time_longer_than_the_interval()
    {
        var native = new FakeNative();
        var start = native.Now;
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 10, idleSeconds: 45));
        service.Start();

        RunSeconds(service, native, 80);

        Assert.Equal([45u, 55u, 65u, 75u], native.PressTimes.Select(t => (t - start) / 1000));
    }

    [Fact]
    public void Only_when_idle_survives_the_tick_counter_wrapping_around()
    {
        var native = new FakeNative { Now = uint.MaxValue - 25_000, LastInput = uint.MaxValue - 25_000 };
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 30, idleSeconds: 20));
        service.Start();

        RunSeconds(service, native, 90);

        Assert.Equal(3, native.PressTimes.Count); // at 20, 50 and 80 s, across the wrap at ~25 s
    }

    [Fact]
    public void Only_when_idle_raises_StateChanged_when_waiting_flips()
    {
        var native = new FakeNative();
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 30, idleSeconds: 5));
        service.Start();
        var changes = 0;
        service.StateChanged += (_, _) => changes++;

        RunSeconds(service, native, 10);          // becomes idle: waiting -> pressing
        RunSeconds(service, native, 1, _ => native.UserInput()); // user back: pressing -> waiting

        Assert.Equal(2, changes);
        Assert.True(service.IsWaitingForIdle);
    }

    [Fact]
    public void Only_when_idle_is_ignored_in_execution_state_mode()
    {
        var options = KeepAwakeOptions.FromSettings(new AppSettings
        {
            Mode = KeepAwakeMode.ExecutionState,
            OnlyWhenIdle = true,
        });

        Assert.Null(options.IdleThreshold);
        Assert.False(options.OnlyWhenIdle);
    }

    [Fact]
    public void Only_when_idle_comes_from_settings()
    {
        var options = KeepAwakeOptions.FromSettings(new AppSettings { OnlyWhenIdle = true, IdleSeconds = 25 });

        Assert.Equal(TimeSpan.FromSeconds(25), options.IdleThreshold);
        Assert.True(options.OnlyWhenIdle);
    }

    /// <summary>
    /// Regression: with a 1 s interval, every user input lands within 1 s of Wakeful's last
    /// press, and was mistaken for that press, so presses never paused once they had started.
    /// </summary>
    [Theory]
    [InlineData(false, 300)]
    [InlineData(false, 50)]
    [InlineData(true, 300)]
    public void Only_when_idle_notices_the_user_right_after_a_press(bool stampLate, int msAfterPress)
    {
        var native = new FakeNative { StampLate = stampLate };
        var start = native.Now;
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 1, idleSeconds: 3));
        service.Start();

        // Away for 10 s (presses from 3 s on), then the user moves the mouse shortly after
        // every press, from 10 s to 30 s.
        RunSeconds(service, native, 30, s =>
        {
            if (s is > 10 and <= 30)
            {
                native.LastInput = native.Now - 1000 + (uint)msAfterPress;
            }
        });

        var pressesAfterReturn = native.PressTimes.Count(t => (t - start) / 1000 > 10);
        Assert.Equal(0, pressesAfterReturn);
        Assert.True(service.IsWaitingForIdle);
        Assert.Equal(8, native.PressTimes.Count); // 3 s to 10 s while away
    }

    [Fact]
    public void Only_when_idle_recognizes_its_own_press_when_windows_records_it_late()
    {
        var native = new FakeNative { StampLate = true };
        var start = native.Now;
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 30, idleSeconds: 20));
        service.Start();

        RunSeconds(service, native, 120);

        Assert.Equal([20u, 50u, 80u, 110u], native.PressTimes.Select(t => (t - start) / 1000));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_blocked_press_is_reported_once_and_tried_again_every_second(bool refused)
    {
        var native = new FakeNative { Blocked = !refused, Refused = refused };
        var start = native.Now;
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 240, idleSeconds: 240));
        var reports = 0;
        service.KeyPressBlocked += (_, _) => reports++;
        service.PulseFailed += (_, _) => Assert.Fail("a refused press is a blocked press, not an error");
        service.Start();

        RunSeconds(service, native, 300);
        Assert.True(service.IsBlocked);
        Assert.Equal(1, reports);
        Assert.Equal(240u, (native.PressTimes[0] - start) / 1000);
        Assert.Equal(61, native.PressTimes.Count); // at 240 s, then every second up to 300 s

        native.Blocked = native.Refused = false; // a normal window comes to the front
        RunSeconds(service, native, 2);
        Assert.False(service.IsBlocked);
        var pressed = native.PressTimes.Count;
        RunSeconds(service, native, 200);
        Assert.Equal(pressed, native.PressTimes.Count); // back to the usual interval
        Assert.Equal(1, reports);
    }

    [Fact]
    public void A_block_is_reported_again_after_the_user_has_been_back()
    {
        var native = new FakeNative { Blocked = true };
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 30, idleSeconds: 20));
        var reports = 0;
        service.KeyPressBlocked += (_, _) => reports++;
        service.Start();

        RunSeconds(service, native, 60);
        Assert.Equal(1, reports);

        RunSeconds(service, native, 5, _ => { native.Now += 500; native.UserInput(); });
        Assert.False(service.IsBlocked);
        Assert.Equal(1, reports);

        RunSeconds(service, native, 60);
        Assert.Equal(2, reports);
    }

    /// <summary>
    /// Regression: while blocked, input right after one of the tries was mistaken for that press, so
    /// Wakeful pressed again although the user was back.
    /// </summary>
    [Fact]
    public void Input_right_after_a_blocked_try_is_the_user()
    {
        var native = new FakeNative { Blocked = true };
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 30, idleSeconds: 20));
        service.Start();
        RunSeconds(service, native, 60);
        var tries = native.PressTimes.Count;

        native.LastInput = native.Now + 50; // 50 ms after the last try
        RunSeconds(service, native, 19);

        Assert.Equal(tries, native.PressTimes.Count);
        Assert.True(service.IsWaitingForIdle);
    }

    [Theory]
    [InlineData(10, 0)] // back within 30 s: the first notice was just seen
    [InlineData(60, 1)]
    public void The_user_hears_about_a_block_again_when_back(int secondsBlocked, int expected)
    {
        var native = new FakeNative { Blocked = true };
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 30, idleSeconds: 20));
        var back = 0;
        service.UserBackAfterBlock += (_, _) => back++;
        service.Start();

        RunSeconds(service, native, 21 + secondsBlocked);
        Assert.Equal(0, back); // still away

        RunSeconds(service, native, 5, _ => native.UserInput());
        Assert.Equal(expected, back); // and only once
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_user_is_told_even_when_the_block_ended_by_itself(bool onlyWhenIdle)
    {
        var native = new FakeNative { Blocked = true };
        using var service = new KeepAwakeService(native, onlyWhenIdle ? IdleOptions(30, 20) : Options(KeepAwakeMode.KeyPress));
        var back = 0;
        service.UserBackAfterBlock += (_, _) => back++;
        service.Start();
        RunSeconds(service, native, 200);

        native.Blocked = false; // an installer finished and closed its window
        RunSeconds(service, native, 60);
        Assert.False(service.IsBlocked);
        Assert.Equal(0, back);

        RunSeconds(service, native, 2, _ => native.UserInput());
        Assert.Equal(1, back);
    }

    /// <summary>
    /// Regression: the press that ended a block, recorded late, was taken to be the user coming
    /// back, so the notice showed to an empty room and not again later.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_late_press_that_ends_a_block_is_not_the_user(bool onlyWhenIdle)
    {
        var native = new FakeNative { Blocked = true };
        using var service = new KeepAwakeService(native, onlyWhenIdle ? IdleOptions(30, 20) : Options(KeepAwakeMode.KeyPress));
        var back = 0;
        service.UserBackAfterBlock += (_, _) => back++;
        service.Start();
        RunSeconds(service, native, 200);

        native.StampLate = true;
        native.Blocked = false;
        RunSeconds(service, native, 5);
        Assert.False(service.IsBlocked);
        Assert.Equal(0, back);

        RunSeconds(service, native, 3, _ => native.UserInput());
        Assert.Equal(1, back);
    }

    [Fact]
    public void Coming_back_without_a_block_says_nothing()
    {
        var native = new FakeNative();
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 30, idleSeconds: 20));
        service.UserBackAfterBlock += (_, _) => Assert.Fail("nothing was blocked");
        service.Start();

        RunSeconds(service, native, 100);
        RunSeconds(service, native, 5, _ => native.UserInput());
    }

    [Fact]
    public void A_press_that_Windows_records_late_is_not_blocked()
    {
        var native = new FakeNative { StampLate = true };
        using var service = new KeepAwakeService(native, IdleOptions(intervalSeconds: 30, idleSeconds: 20));
        service.KeyPressBlocked += (_, _) => Assert.Fail("not blocked");
        service.Start();

        RunSeconds(service, native, 120);

        Assert.Equal(4, native.PressTimes.Count);
    }

    /// <summary>
    /// Without "only when I'm away" the service checks a press a second later, so here each pulse
    /// stands for one second while it is checking.
    /// </summary>
    [Fact]
    public void Pressing_on_every_interval_also_notices_a_block()
    {
        var native = new FakeNative { Blocked = true };
        using var service = new KeepAwakeService(native, Options(KeepAwakeMode.KeyPress));
        var reports = 0;
        service.KeyPressBlocked += (_, _) => reports++;
        service.Start();

        RunSeconds(service, native, 60);
        Assert.True(service.IsBlocked);
        Assert.Equal(0, reports); // may still be reading in that window

        RunSeconds(service, native, 90);
        Assert.Equal(1, reports);

        native.UserInput(); // the user is back
        RunSeconds(service, native, 1, _ => native.UserInput());
        Assert.False(service.IsBlocked);

        native.Blocked = false;
        RunSeconds(service, native, 3);
        Assert.False(service.IsBlocked);
        Assert.Equal(1, reports);
    }

    [Fact]
    public async Task After_a_block_the_timer_goes_back_to_the_interval()
    {
        var native = new RealClockNative { Blocked = true };
        using var service = new KeepAwakeService(native, Options(KeepAwakeMode.KeyPress, TimeSpan.FromMilliseconds(300)));
        service.Start();
        await Task.Delay(1_000);
        Assert.True(service.IsBlocked);

        native.Blocked = false;
        await Task.Delay(1_000);
        Assert.False(service.IsBlocked);
        var before = native.Presses;
        await Task.Delay(1_500);

        Assert.InRange(native.Presses - before, 2, 7); // about 5
    }

    private sealed class RealClockNative : IKeepAwakeNative
    {
        private uint _lastInput = unchecked((uint)Environment.TickCount);
        private int _presses;

        public volatile bool Blocked;

        public int Presses => Volatile.Read(ref _presses);

        public uint GetLastInputTick() => _lastInput;

        public uint GetTickCount() => unchecked((uint)Environment.TickCount);

        public void SetKeepAwake(bool keepAwake)
        {
        }

        public void SendKeyPress(VirtualKey key)
        {
            Interlocked.Increment(ref _presses);
            if (!Blocked)
            {
                _lastInput = GetTickCount();
            }
        }
    }
}
