namespace Wakeful.Core;

/// <summary>What the keep-awake loop does and how often.</summary>
public sealed record KeepAwakeOptions(TimeSpan Interval, VirtualKey Key, KeepAwakeMode Mode)
{
    public static KeepAwakeOptions FromSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = SettingsValidator.Normalize(settings);
        var key = KeyCatalog.TryParse(normalized.Key, out var parsed) ? parsed : KeyCatalog.Default;
        return new KeepAwakeOptions(TimeSpan.FromSeconds(normalized.IntervalSeconds), key, normalized.Mode);
    }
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

    public KeepAwakeService(IKeepAwakeNative native, KeepAwakeOptions options, SynchronizationContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(native);
        ArgumentNullException.ThrowIfNull(options);
        ValidateInterval(options.Interval);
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
        lock (_gate)
        {
            // Ignore ticks queued by a timer that has since been stopped or replaced.
            if (_disposed || !IsActive || generation != _generation)
            {
                return;
            }

            try
            {
                if (Options.Mode == KeepAwakeMode.KeyPress)
                {
                    _native.SendKeyPress(Options.Key);
                }
                else
                {
                    _native.SetKeepAwake(true);
                    _holdingExecutionState = true;
                }

                PulseCount++;
                LastPulseAt = DateTimeOffset.Now;
            }
#pragma warning disable CA1031 // A failed pulse must never crash the tray app.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failure = ex;
            }
        }

        if (failure is not null)
        {
            PulseFailed?.Invoke(this, new KeepAwakeErrorEventArgs(failure));
        }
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

        IsActive = true;
        var generation = ++_generation;
        _timer = new Timer(OnTimer, generation, Options.Interval, Options.Interval);
    }

    private void StopCore()
    {
        IsActive = false;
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

    private static void ValidateInterval(TimeSpan interval)
    {
        if (interval <= TimeSpan.Zero || interval > TimeSpan.FromSeconds(AppSettings.MaxIntervalSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(interval), interval, SettingsValidator.IntervalRangeMessage);
        }
    }
}
