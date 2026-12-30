using Wakeful.Core;

namespace Wakeful.Core.Tests;

public sealed class KeepAwakeServiceTests
{
    private sealed class FakeNative : IKeepAwakeNative
    {
        private readonly object _gate = new();

        public List<string> Calls { get; } = [];

        public bool FailKeyPress { get; set; }

        public bool FailRequest { get; set; }

        /// <summary>Whether Windows keeps the PC awake for Wakeful right now.</summary>
        public bool Requested { get; private set; }

        /// <summary>An app running as administrator is in front: Windows drops the press without a word.</summary>
        public bool Blocked { get; set; }

        /// <summary>The lock screen or a UAC prompt: Windows refuses the press.</summary>
        public bool Refused { get; set; }

        /// <summary>The fake GetTickCount clock.</summary>
        public uint Now { get; set; } = 1_000;

        /// <summary>The fake GetLastInputInfo value; a simulated press updates it like Windows does.</summary>
        public uint LastInput { get; set; } = 1_000;

        public List<uint> PressTimes { get; } = [];

        /// <summary>For each press, how long Windows had been without input.</summary>
        public List<uint> Gaps { get; } = [];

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
                Gaps.Add(unchecked(Now - LastInput));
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

            if (keepAwake && FailRequest)
            {
                throw new System.ComponentModel.Win32Exception(5);
            }

            Requested = keepAwake;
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
    public void Key_mode_presses_the_key_and_holds_the_request()
    {
        var native = new FakeNative();
        using var service = Manual(native, KeyOptions(30));

        service.Start();
        Assert.Equal(["stes:on"], native.Calls); // at once, not only with the first press
        RunSeconds(service, native, 58);
        service.Stop();

        Assert.Equal(["stes:on", "key:F15", "stes:off"], native.Calls);
        Assert.Equal(1, service.PulseCount);
    }

    /// <summary>The PC and the screen stay on whatever the interval is, and whether or not a press gets through.</summary>
    [Theory]
    [InlineData(1, false, false)]
    [InlineData(45, false, false)]
    [InlineData(1740, false, false)]
    [InlineData(3600, false, false)]
    [InlineData(45, true, false)]
    [InlineData(1740, false, true)]
    public void Key_mode_renews_the_request_every_59_seconds(int interval, bool blocked, bool userIsActive)
    {
        var native = new FakeNative { Blocked = blocked };
        using var service = Manual(native, KeyOptions(interval));
        service.Start();

        RunSeconds(service, native, 600, _ =>
        {
            Assert.True(native.Requested);
            if (userIsActive)
            {
                native.UserInput();
            }
        });

        Assert.InRange(native.Count("stes:on"), 10, 11); // at the start, then every 59 to 60 s
        Assert.Equal(0, native.Count("stes:off"));
    }

    /// <summary>Otherwise the PC would stay awake although Wakeful is off.</summary>
    [Theory]
    [InlineData(KeepAwakeMode.KeyPress, "stop")]
    [InlineData(KeepAwakeMode.KeyPress, "toggle")]
    [InlineData(KeepAwakeMode.KeyPress, "dispose")]
    [InlineData(KeepAwakeMode.ExecutionState, "stop")]
    [InlineData(KeepAwakeMode.ExecutionState, "toggle")]
    [InlineData(KeepAwakeMode.ExecutionState, "dispose")]
    public void The_request_is_gone_when_Wakeful_is_off(KeepAwakeMode mode, string how)
    {
        var native = new FakeNative();
        using var service = Manual(native, new KeepAwakeOptions(TimeSpan.FromSeconds(30), KeyCatalog.Default, mode));
        service.Start();
        native.Now += 130_000;
        service.Pulse(service.CurrentGeneration);
        Assert.True(native.Requested);
        var generation = service.CurrentGeneration;

        switch (how)
        {
            case "stop": service.Stop(); break;
            case "toggle": service.Toggle(); break;
            default: service.Dispose(); break;
        }

        Assert.False(native.Requested);
        native.Now += 120_000;
        service.Pulse(generation); // a check that was already on its way
        Assert.False(native.Requested);
        Assert.Equal(1, native.Count("stes:off"));
    }

    [Theory]
    [InlineData(KeepAwakeMode.KeyPress, KeepAwakeMode.ExecutionState)]
    [InlineData(KeepAwakeMode.ExecutionState, KeepAwakeMode.KeyPress)]
    [InlineData(KeepAwakeMode.KeyPress, KeepAwakeMode.KeyPress)]
    public void The_request_survives_new_settings_and_ends_after_them(KeepAwakeMode from, KeepAwakeMode to)
    {
        var native = new FakeNative();
        using var service = Manual(native, new KeepAwakeOptions(TimeSpan.FromSeconds(30), KeyCatalog.Default, from));
        service.Start();

        service.Configure(new KeepAwakeOptions(TimeSpan.FromSeconds(40), KeyCatalog.Default, to));
        Assert.True(native.Requested);

        service.Stop();
        Assert.False(native.Requested);
    }

    [Fact]
    public void Key_mode_still_presses_when_Windows_refuses_the_request()
    {
        var native = new FakeNative { FailRequest = true };
        using var service = Manual(native, KeyOptions(30));
        var failures = new List<bool>();
        service.PulseFailed += (_, e) => failures.Add(e.OnlyKeyPress);

        service.Start();
        RunSeconds(service, native, 50);
        Assert.True(service.IsActive);
        Assert.Equal(1, service.PulseCount);
        Assert.Equal([false], failures); // told once, and not every second

        native.FailRequest = false;
        RunSeconds(service, native, 15);
        Assert.True(native.Requested);
        Assert.Equal([false], failures);
    }

    [Fact]
    public void Execution_state_mode_does_not_start_when_Windows_refuses_the_request()
    {
        var native = new FakeNative { FailRequest = true };
        using var service = Manual(native, Options(KeepAwakeMode.ExecutionState));

        Assert.Throws<System.ComponentModel.Win32Exception>(service.Start);

        Assert.False(service.IsActive);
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
        using var service = Manual(native, Options(KeepAwakeMode.ExecutionState));
        service.Start();

        service.Configure(KeyOptions(30));
        RunSeconds(service, native, 30);

        Assert.True(service.IsActive);
        Assert.Equal(["stes:on", "stes:off", "stes:on", "key:F15"], native.Calls);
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

        Assert.Equal(["stes:on", "stes:off", "stes:on"], native.Calls); // only what starting and stopping do
    }

    [Fact]
    public void A_failed_pulse_raises_PulseFailed_and_keeps_running()
    {
        var native = new FakeNative { FailKeyPress = true };
        using var service = Manual(native, KeyOptions(30));
        Exception? reported = null;
        service.PulseFailed += (_, e) =>
        {
            Assert.True(e.OnlyKeyPress);
            reported = e.Error;
        };

        service.Start();
        RunSeconds(service, native, 30);

        Assert.IsType<InvalidOperationException>(reported);
        Assert.True(service.IsActive);
        Assert.True(native.Requested); // the PC stays on without the key press
        Assert.Equal(0, service.PulseCount);

        native.FailKeyPress = false;
        RunSeconds(service, native, 32);
        Assert.Equal(1, service.PulseCount);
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
        var native = new RealClockNative();
        using var service = new KeepAwakeService(native, Options(KeepAwakeMode.KeyPress, TimeSpan.FromMilliseconds(40)));

        service.Start();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (native.Presses < 3 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        service.Stop();
        var afterStop = native.Presses;
        await Task.Delay(200);

        Assert.True(afterStop >= 3, $"expected at least 3 pulses, got {afterStop}");
        Assert.Equal(afterStop, native.Presses);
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

    private static KeepAwakeOptions KeyOptions(int seconds) =>
        new(TimeSpan.FromSeconds(seconds), KeyCatalog.Default, KeepAwakeMode.KeyPress);

    /// <summary>A service without a timer of its own: <see cref="RunSeconds"/> plays the timer.</summary>
    private static KeepAwakeService Manual(FakeNative native, KeepAwakeOptions options) =>
        new(native, options) { RunTimer = false };

    /// <summary>
    /// Advances the fake clock, running each check at the moment the service asked for.
    /// <paramref name="eachSecond"/> runs at every whole second, before a check at the same moment.
    /// </summary>
    private static void RunSeconds(KeepAwakeService service, FakeNative native, int seconds, Action<int>? eachSecond = null)
    {
        var elapsed = 0L;
        var nextCheck = (long)Math.Ceiling(service.NextCheckIn.TotalMilliseconds);
        for (var second = 1; second <= seconds; second++)
        {
            while (nextCheck < second * 1000L)
            {
                native.Now = unchecked(native.Now + (uint)(nextCheck - elapsed));
                elapsed = nextCheck;
                service.Pulse(service.CurrentGeneration);
                nextCheck = elapsed + (long)Math.Ceiling(service.NextCheckIn.TotalMilliseconds);
            }

            native.Now = unchecked(native.Now + (uint)((second * 1000L) - elapsed));
            elapsed = second * 1000L;
            eachSecond?.Invoke(second);
            if (nextCheck == elapsed)
            {
                service.Pulse(service.CurrentGeneration);
                nextCheck = elapsed + (long)Math.Ceiling(service.NextCheckIn.TotalMilliseconds);
            }
        }

        // Finish with a check, so that the state is current.
        service.Pulse(service.CurrentGeneration);
    }

    private static IEnumerable<uint> SecondsSince(uint start, FakeNative native) =>
        native.PressTimes.Select(t => (t - start) / 1000);

    [Fact]
    public void Never_presses_while_the_user_is_active()
    {
        var native = new FakeNative();
        using var service = Manual(native, KeyOptions(20));
        service.Start();

        // The user does something every 19 seconds for 10 minutes.
        RunSeconds(service, native, 600, s => { if (s % 19 == 0) native.UserInput(); });

        Assert.Empty(native.PressTimes);
        Assert.True(service.IsWaitingForUser);
    }

    /// <summary>
    /// Regression: input arriving between the two clock reads of one check made the idle time wrap
    /// to about 49 days, so Wakeful pressed while the user was typing.
    /// </summary>
    [Fact]
    public void Does_not_press_when_input_arrives_during_the_check()
    {
        var native = new FakeNative();
        using var service = Manual(native, KeyOptions(20));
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
        Assert.True(service.IsWaitingForUser);
    }

    [Fact]
    public void Presses_after_each_interval_without_input()
    {
        var native = new FakeNative();
        var start = native.Now;
        using var service = Manual(native, KeyOptions(30));
        service.Start();

        RunSeconds(service, native, 125);

        // Wakeful's own presses must not be mistaken for the user coming back.
        Assert.Equal([30u, 60u, 90u, 120u], SecondsSince(start, native));
        Assert.False(service.IsWaitingForUser);
    }

    /// <summary>
    /// Users set the interval close to a timeout they want to beat, so a press may not wait for a check
    /// that comes only once a second.
    /// </summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(45, false)]
    [InlineData(45, true)]
    [InlineData(1740, false)]
    public void A_press_comes_at_the_moment_the_interval_is_up(int interval, bool stampLate)
    {
        var native = new FakeNative { StampLate = stampLate };
        native.LastInput = native.Now - 137; // not on a whole second
        using var service = Manual(native, KeyOptions(interval));
        service.Start();

        RunSeconds(service, native, interval * 20);

        Assert.InRange(native.PressTimes.Count, 19, 20);
        Assert.All(native.Gaps, gap => Assert.InRange(gap, (uint)interval * 1000, ((uint)interval * 1000) + 20));
    }

    [Fact]
    public void Time_without_input_before_the_start_counts()
    {
        var native = new FakeNative { Now = 500_000, LastInput = 100_000 }; // away for 400 s already
        using var service = Manual(native, KeyOptions(240));
        service.Start();

        RunSeconds(service, native, 1);

        Assert.Single(native.PressTimes);
    }

    [Fact]
    public void Pauses_when_the_user_returns_and_resumes_after_a_new_interval()
    {
        var native = new FakeNative();
        var start = native.Now;
        using var service = Manual(native, KeyOptions(20));
        service.Start();

        // Away until 60 s, back from 60 s to 90 s, then away again.
        RunSeconds(service, native, 135, s => { if (s is >= 60 and <= 90) native.UserInput(); });

        Assert.Equal([20u, 40u, 110u, 130u], SecondsSince(start, native));
    }

    [Fact]
    public void Survives_the_tick_counter_wrapping_around()
    {
        var native = new FakeNative { Now = uint.MaxValue - 25_000, LastInput = uint.MaxValue - 25_000 };
        using var service = Manual(native, KeyOptions(20));
        service.Start();

        RunSeconds(service, native, 90);

        Assert.Equal(4, native.PressTimes.Count); // at 20, 40, 60 and 80 s, across the wrap at ~25 s
    }

    [Fact]
    public void StateChanged_fires_when_the_user_leaves_and_returns()
    {
        var native = new FakeNative();
        using var service = Manual(native, KeyOptions(5));
        service.Start();
        var changes = 0;
        service.StateChanged += (_, _) => changes++;

        RunSeconds(service, native, 12);          // waiting -> pressing
        RunSeconds(service, native, 1, _ => native.UserInput()); // user back: pressing -> waiting

        Assert.Equal(2, changes);
        Assert.True(service.IsWaitingForUser);
    }

    /// <summary>
    /// Regression: with a 1 s interval, every user input lands within 1 s of Wakeful's last
    /// press, and was mistaken for that press, so presses never paused once they had started.
    /// </summary>
    [Theory]
    [InlineData(false, 300)]
    [InlineData(false, 50)]
    [InlineData(true, 300)]
    public void Notices_the_user_right_after_a_press(bool stampLate, int msAfterPress)
    {
        var native = new FakeNative { StampLate = stampLate };
        using var service = Manual(native, KeyOptions(1));
        service.Start();
        RunSeconds(service, native, 10);
        Assert.False(service.IsWaitingForUser);
        var pressed = native.PressTimes.Count;

        // Back shortly after a press, and moving the mouse every half second from then on.
        native.LastInput = native.PressTimes[^1] + (uint)msAfterPress;
        native.Now = native.LastInput;
        for (var i = 0; i < 40; i++)
        {
            service.Pulse(service.CurrentGeneration);
            native.Now += 500;
            native.UserInput();
        }

        service.Pulse(service.CurrentGeneration);
        Assert.Equal(pressed, native.PressTimes.Count);
        Assert.True(service.IsWaitingForUser);
    }

    [Fact]
    public void Recognizes_its_own_press_when_windows_records_it_late()
    {
        var native = new FakeNative { StampLate = true };
        var start = native.Now;
        using var service = Manual(native, KeyOptions(30));
        service.Start();
        var changes = 0;
        service.StateChanged += (_, _) => changes++;

        RunSeconds(service, native, 125);

        Assert.Equal([30u, 60u, 90u, 120u], SecondsSince(start, native));
        Assert.Equal(1, changes); // away once, never mistaken for the user coming back
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_blocked_press_is_reported_once_and_tried_again_every_second(bool refused)
    {
        var native = new FakeNative { Blocked = !refused, Refused = refused };
        var start = native.Now;
        using var service = Manual(native, KeyOptions(240));
        var reports = 0;
        service.KeyPressBlocked += (_, _) => reports++;
        service.PulseFailed += (_, _) => Assert.Fail("a refused press is a blocked press, not an error");
        service.Start();

        RunSeconds(service, native, 300);
        Assert.True(service.IsBlocked);
        Assert.Equal(1, reports);
        Assert.Equal(240u, (native.PressTimes[0] - start) / 1000);
        Assert.InRange(native.PressTimes.Count, 61, 62); // at 240 s, then every second up to 300 s

        native.Blocked = native.Refused = false; // a normal window comes to the front
        RunSeconds(service, native, 2);
        Assert.False(service.IsBlocked);
        var pressed = native.PressTimes.Count;
        RunSeconds(service, native, 200);
        Assert.Equal(pressed, native.PressTimes.Count); // back to the usual interval
        Assert.Equal(1, reports);
    }

    [Fact]
    public void With_a_short_interval_a_block_is_reported_only_once_the_user_is_away()
    {
        var native = new FakeNative { Blocked = true };
        using var service = Manual(native, KeyOptions(5));
        var reports = 0;
        service.KeyPressBlocked += (_, _) => reports++;
        service.Start();

        RunSeconds(service, native, 110);
        Assert.True(service.IsBlocked);
        Assert.Equal(0, reports); // may still be reading in that window

        RunSeconds(service, native, 15);
        Assert.Equal(1, reports);
    }

    [Fact]
    public void A_block_is_reported_again_after_the_user_has_been_back()
    {
        var native = new FakeNative { Blocked = true };
        using var service = Manual(native, KeyOptions(30));
        var reports = 0;
        service.KeyPressBlocked += (_, _) => reports++;
        service.Start();

        RunSeconds(service, native, 150);
        Assert.Equal(1, reports);

        RunSeconds(service, native, 5, _ => native.UserInput());
        Assert.False(service.IsBlocked);
        Assert.Equal(1, reports);

        RunSeconds(service, native, 150);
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
        using var service = Manual(native, KeyOptions(20));
        service.Start();
        RunSeconds(service, native, 60);
        var tries = native.PressTimes.Count;

        native.LastInput = native.PressTimes[^1] + 50; // 50 ms after the last try
        RunSeconds(service, native, 19);

        Assert.Equal(tries, native.PressTimes.Count);
        Assert.True(service.IsWaitingForUser);
    }

    [Theory]
    [InlineData(10, 0)] // back within 30 s: the first notice was just seen
    [InlineData(60, 1)]
    public void The_user_hears_about_a_block_again_when_back(int secondsAfterReport, int expected)
    {
        var native = new FakeNative { Blocked = true };
        using var service = Manual(native, KeyOptions(120));
        var back = 0;
        service.UserBackAfterBlock += (_, _) => back++;
        service.Start();

        RunSeconds(service, native, 121 + secondsAfterReport);
        Assert.Equal(0, back); // still away

        RunSeconds(service, native, 5, _ => native.UserInput());
        Assert.Equal(expected, back); // and only once
    }

    [Fact]
    public void The_user_is_told_even_when_the_block_ended_by_itself()
    {
        var native = new FakeNative { Blocked = true };
        using var service = Manual(native, KeyOptions(30));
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
    [Fact]
    public void A_late_press_that_ends_a_block_is_not_the_user()
    {
        var native = new FakeNative { Blocked = true };
        using var service = Manual(native, KeyOptions(30));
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
        using var service = Manual(native, KeyOptions(20));
        service.UserBackAfterBlock += (_, _) => Assert.Fail("nothing was blocked");
        service.Start();

        RunSeconds(service, native, 200);
        RunSeconds(service, native, 5, _ => native.UserInput());
    }

    [Fact]
    public void A_press_that_Windows_records_late_is_not_blocked()
    {
        var native = new FakeNative { StampLate = true };
        using var service = Manual(native, KeyOptions(30));
        service.KeyPressBlocked += (_, _) => Assert.Fail("not blocked");
        service.Start();

        RunSeconds(service, native, 300);

        Assert.InRange(native.PressTimes.Count, 9, 10);
    }

    [Fact]
    public async Task After_a_block_the_real_timer_goes_back_to_the_interval()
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

        Assert.InRange(native.Presses - before, 2, 5); // about 5, and never more often than every 300 ms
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
