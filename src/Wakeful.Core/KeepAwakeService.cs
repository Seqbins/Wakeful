namespace Wakeful.Core;

/// <summary>What the keep-awake loop does and how often.</summary>
/// <param name="Interval">Time between pulses.</param>
/// <param name="Key">Key to press in key-press mode.</param>
/// <param name="Mode">Key press or execution state.</param>
/// <param name="IdleThreshold">
/// Key-press mode only. When set, presses are skipped while the user is at the PC and start once
/// there has been no real input for this long. Null presses on every interval.
/// </param>
public sealed record KeepAwakeOptions(TimeSpan Interval, VirtualKey Key, KeepAwakeMode Mode, TimeSpan? IdleThreshold = null)
{
    public static KeepAwakeOptions FromSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = SettingsValidator.Normalize(settings);
        var key = KeyCatalog.TryParse(normalized.Key, out var parsed) ? parsed : KeyCatalog.Default;
        TimeSpan? idle = normalized.OnlyWhenIdle && normalized.Mode == KeepAwakeMode.KeyPress
            ? TimeSpan.FromSeconds(normalized.IdleSeconds)
            : null;
        return new KeepAwakeOptions(TimeSpan.FromSeconds(normalized.IntervalSeconds), key, normalized.Mode, idle);
    }

    /// <summary>True when presses only happen while the user is away.</summary>
    public bool OnlyWhenIdle => Mode == KeepAwakeMode.KeyPress && IdleThreshold is not null;
}

/// <summary>Raised when a keep-awake pulse fails, e.g. because Windows blocked the input.</summary>
public sealed class KeepAwakeErrorEventArgs(Exception error) : EventArgs
{
    public Exception Error { get; } = error;
}

/// <summary>
/// Runs the keep-awake loop. While active, every <see cref="KeepAwakeOptions.Interval"/> it either
/// simulates a key press or re-asserts <c>SetThreadExecutionState</c>, depending on the mode.
/// </summary>
/// <remarks>
/// <para>
/// With <see cref="KeepAwakeOptions.IdleThreshold"/> set, the timer checks every second instead.
/// Windows' last-input time also counts Wakeful's own presses, so the service remembers when it
/// pressed: a newer input time that does not match one of its own presses is the user.
/// </para>
/// <c>SetThreadExecutionState</c> belongs to the calling thread, so call this class from one thread
/// (the UI thread) and pass that thread's <see cref="SynchronizationContext"/>: timer ticks are then
/// run on it too, and the execution state is always set and cleared on the same thread.
/// </remarks>
public sealed class KeepAwakeService : IDisposable
{
    private readonly IKeepAwakeNative _native;
    private readonly SynchronizationContext? _context;
    private readonly object _gate = new();
    private Timer? _timer;
    private int _generation;
    private bool _holdingExecutionState;
    private bool _disposed;

    // "Only when idle" bookkeeping, all on the GetTickCount clock (ms, wraps every 49.7 days).
    private uint _lastObservedInput;
    private uint _lastUserInput;
    private uint? _lastOwnPress;      // GetTickCount when Wakeful last pressed
    private uint? _ownPressStamp;     // the last-input time that press produced, once known

    public KeepAwakeService(IKeepAwakeNative native, KeepAwakeOptions options, SynchronizationContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(native);
        ArgumentNullException.ThrowIfNull(options);
        ValidateInterval(options.Interval);
        ValidateIdleThreshold(options.IdleThreshold);
        _native = native;
        _context = context;
        Options = options;
    }

    /// <summary>Raised after the service is started, stopped or reconfigured.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Raised when a pulse fails. The service keeps running.</summary>
    public event EventHandler<KeepAwakeErrorEventArgs>? PulseFailed;

    public KeepAwakeOptions Options { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>Number of pulses sent since the service was created.</summary>
    public long PulseCount { get; private set; }

    public DateTimeOffset? LastPulseAt { get; private set; }

    /// <summary>
    /// True while presses are on hold because the user is at the PC (only with
    /// <see cref="KeepAwakeOptions.IdleThreshold"/>). <see cref="StateChanged"/> is raised when it changes.
    /// </summary>
    public bool IsWaitingForIdle { get; private set; }

    /// <summary>How often the timer checks for idleness when presses only happen while the user is away.</summary>
    internal static TimeSpan IdleCheckPeriod { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Only used when Windows had not yet recorded Wakeful's press by the time SendInput
    /// returned: newer input this soon after the press is taken to be the press.
    /// </summary>
    internal const uint OwnInputFallbackWindowMs = 100;

    public void Start() => SetActive(true);

    public void Stop() => SetActive(false);

    public void Toggle() => SetActive(!IsActive);

    public void SetActive(bool active)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (active == IsActive)
            {
                return;
            }

            if (active)
            {
                StartCore();
            }
            else
            {
                StopCore();
            }
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Applies new options at once; if the service is active it keeps running with them.</summary>
    public void Configure(KeepAwakeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ValidateInterval(options.Interval);
        ValidateIdleThreshold(options.IdleThreshold);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (options == Options)
            {
                return;
            }

            var wasActive = IsActive;
            if (wasActive)
            {
                StopCore();
            }

            Options = options;
            if (wasActive)
            {
                StartCore();
            }
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops the timer and clears the execution state.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (IsActive)
            {
                StopCore();
            }

            _disposed = true;
        }
    }

    /// <summary>One keep-awake pulse. Called by the timer; internal so tests can drive it.</summary>
    internal void Pulse(int generation)
    {
        Exception? failure = null;
        var waitingChanged = false;
        lock (_gate)
        {
            // Ignore ticks queued by a timer that has since been stopped or replaced.
            if (_disposed || !IsActive || generation != _generation)
            {
                return;
            }

            try
            {
                if (Options.OnlyWhenIdle)
                {
                    waitingChanged = PulseWhenIdle();
                }
                else if (Options.Mode == KeepAwakeMode.KeyPress)
                {
                    _native.SendKeyPress(Options.Key);
                    RecordPulse();
                }
                else
                {
                    _native.SetKeepAwake(true);
                    _holdingExecutionState = true;
                    RecordPulse();
                }
            }
#pragma warning disable CA1031 // A failed pulse must never crash the tray app.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failure = ex;
            }
        }

        if (waitingChanged)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        if (failure is not null)
        {
            PulseFailed?.Invoke(this, new KeepAwakeErrorEventArgs(failure));
        }
    }

    /// <summary>
    /// One check in "only when idle" mode: press when the user has been away for the idle
    /// threshold and the interval has passed since Wakeful's last press. Returns true when
    /// <see cref="IsWaitingForIdle"/> changed.
    /// </summary>
    private bool PulseWhenIdle()
    {
        // Read in this order, so the last input is never newer than "now". The other way round,
        // input arriving between the two reads would make the idle time wrap to about 49 days
        // and Wakeful would press while the user is typing.
        var lastInput = _native.GetLastInputTick();
        var now = _native.GetTickCount();

        if (lastInput != _lastObservedInput)
        {
            // Normally the press's exact input time is known (read right after sending), so
            // anything else is the user. A time window is only the fallback, and it must stay
            // short: with a 1 s interval, all of the user's input falls within 1 s of a press.
            var isOwnPress = _ownPressStamp is uint stamp
                ? lastInput == stamp
                : _lastOwnPress is uint own && unchecked(lastInput - own) <= OwnInputFallbackWindowMs;
            if (isOwnPress)
            {
                _ownPressStamp = lastInput;
            }
            else
            {
                // The user did something: wait for a fresh idle period before pressing again.
                _lastUserInput = lastInput;
                _lastOwnPress = null;
                _ownPressStamp = null;
            }

            _lastObservedInput = lastInput;
        }

        var userIdle = TimeSpan.FromMilliseconds(unchecked(now - _lastUserInput));
        var waiting = userIdle < Options.IdleThreshold!.Value;
        var changed = waiting != IsWaitingForIdle;
        IsWaitingForIdle = waiting;

        if (!waiting)
        {
            var due = _lastOwnPress is not uint previous
                || TimeSpan.FromMilliseconds(unchecked(now - previous)) >= Options.Interval;
            if (due)
            {
                // Recorded before sending so the press is recognised even if sending throws part-way.
                _lastOwnPress = now;
                _ownPressStamp = null;
                _native.SendKeyPress(Options.Key);
                RecordPulse();

                var afterPress = _native.GetLastInputTick();
                if (afterPress != lastInput)
                {
                    // Windows has recorded the press: remember its exact time.
                    _ownPressStamp = afterPress;
                    _lastObservedInput = afterPress;
                }
            }
        }

        return changed;
    }

    private void RecordPulse()
    {
        PulseCount++;
        LastPulseAt = DateTimeOffset.Now;
    }

    internal int CurrentGeneration
    {
        get
        {
            lock (_gate)
            {
                return _generation;
            }
        }
    }

    private void StartCore()
    {
        if (Options.Mode == KeepAwakeMode.ExecutionState)
        {
            // Takes effect at once; the timer only re-asserts it. If it throws, nothing has changed.
            _native.SetKeepAwake(true);
            _holdingExecutionState = true;
        }

        var period = Options.Interval;
        if (Options.OnlyWhenIdle)
        {
            // Whatever happened before Wakeful became active counts as the user's last input.
            _lastObservedInput = _lastUserInput = _native.GetLastInputTick();
            _lastOwnPress = null;
            _ownPressStamp = null;
            IsWaitingForIdle = true;
            period = IdleCheckPeriod < Options.Interval ? IdleCheckPeriod : Options.Interval;
        }

        IsActive = true;
        var generation = ++_generation;
        _timer = new Timer(OnTimer, generation, period, period);
    }

    private void StopCore()
    {
        IsActive = false;
        IsWaitingForIdle = false;
        _generation++;
        _timer?.Dispose();
        _timer = null;

        if (_holdingExecutionState)
        {
            _holdingExecutionState = false;
            try
            {
                _native.SetKeepAwake(false);
            }
#pragma warning disable CA1031 // Nothing useful can be done; Windows also clears it when the process exits.
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }
    }

    private void OnTimer(object? state)
    {
        var generation = (int)state!;
        if (_context is null)
        {
            Pulse(generation);
        }
        else
        {
            _context.Post(static s =>
            {
                var (service, gen) = ((KeepAwakeService, int))s!;
                service.Pulse(gen);
            }, (this, generation));
        }
    }

    private static void ValidateIdleThreshold(TimeSpan? threshold)
    {
        if (threshold is { } value
            && (value <= TimeSpan.Zero || value > TimeSpan.FromSeconds(AppSettings.MaxIdleSeconds)))
        {
            throw new ArgumentOutOfRangeException(nameof(threshold), threshold, SettingsValidator.IdleRangeMessage);
        }
    }

    private static void ValidateInterval(TimeSpan interval)
    {
        if (interval <= TimeSpan.Zero || interval > TimeSpan.FromSeconds(AppSettings.MaxIntervalSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(interval), interval, SettingsValidator.IntervalRangeMessage);
        }
    }
}
