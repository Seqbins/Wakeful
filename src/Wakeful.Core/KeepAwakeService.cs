using System.ComponentModel;

namespace Wakeful.Core;

/// <summary>What the keep-awake loop does and how often.</summary>
/// <param name="Interval">
/// In key-press mode, how long there must be no input before a press; in execution-state mode, the
/// time between renewals of the request.
/// </param>
/// <param name="Key">Key to press in key-press mode.</param>
/// <param name="Mode">Key press or execution state.</param>
public sealed record KeepAwakeOptions(TimeSpan Interval, VirtualKey Key, KeepAwakeMode Mode)
{
    /// <summary>
    /// How often the request to stay awake is renewed, in both modes. Windows keeps the request until
    /// it is taken back, so this is only a safety net and nothing the user needs to choose.
    /// </summary>
    public static TimeSpan ExecutionStateRenewal { get; } = TimeSpan.FromSeconds(59);

    public static KeepAwakeOptions FromSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = SettingsValidator.Normalize(settings);
        var key = KeyCatalog.TryParse(normalized.Key, out var parsed) ? parsed : KeyCatalog.Default;
        var interval = normalized.Mode == KeepAwakeMode.ExecutionState
            ? ExecutionStateRenewal
            : TimeSpan.FromSeconds(normalized.IntervalSeconds);
        return new KeepAwakeOptions(interval, key, normalized.Mode);
    }
}

/// <summary>Raised when the request to stay awake or a key press fails.</summary>
public sealed class KeepAwakeErrorEventArgs(Exception error, bool onlyKeyPress) : EventArgs
{
    public Exception Error { get; } = error;

    /// <summary>True when only the key press failed: the request still keeps the PC awake.</summary>
    public bool OnlyKeyPress { get; } = onlyKeyPress;
}

/// <summary>
/// Runs the keep-awake loop. While active, it holds <c>SetThreadExecutionState</c>, which keeps the PC
/// and the screen on. In key-press mode it also simulates a key press whenever Windows has had no
/// input for <see cref="KeepAwakeOptions.Interval"/>, for apps that watch the last input.
/// </summary>
/// <remarks>
/// <para>
/// The user and Wakeful's own presses both reset Windows' last-input time, so one rule covers
/// everything: nothing is pressed while the user is at the PC, the first press comes one interval
/// after they stopped, and the next ones an interval apart. The timer is set for the exact moment
/// the interval is up, and at least every second to notice the user coming back.
/// </para>
/// <para>
/// Windows silently drops presses while an app running as administrator is in front. A press that
/// counted moves the last-input time, so when it hasn't moved a second later, the press was
/// blocked. It is then still due, so the service tries again every second until one gets through.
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
    private uint? _requestedAt;       // GetTickCount of the last request in key-press mode; null: due now
    private bool _disposed;

    // Key-press bookkeeping, all on the GetTickCount clock (ms, wraps every 49.7 days).
    private uint _lastObservedInput;
    private uint _lastUserInput;
    private uint? _lastOwnPress;      // GetTickCount when Wakeful last pressed
    private uint? _ownPressStamp;     // the last-input time that press produced, once known

    private bool _blockReported;
    private uint? _reportedAt;        // GetTickCount of the last report, until the user is back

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

    /// <summary>
    /// Raised when Windows blocks the key presses while the user is away. Raised again only after a
    /// press has got through or the user has been back.
    /// </summary>
    public event EventHandler? KeyPressBlocked;

    /// <summary>
    /// Raised when the user comes back after <see cref="KeyPressBlocked"/>, for a user who wasn't
    /// there to see it. Not raised within <see cref="JustReported"/> of it.
    /// </summary>
    public event EventHandler? UserBackAfterBlock;

    public KeepAwakeOptions Options { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>Number of pulses sent since the service was created.</summary>
    public long PulseCount { get; private set; }

    public DateTimeOffset? LastPulseAt { get; private set; }

    /// <summary>
    /// True in key-press mode while presses are on hold because the user is at the PC.
    /// <see cref="StateChanged"/> is raised when it changes.
    /// </summary>
    public bool IsWaitingForUser { get; private set; }

    /// <summary>True while Windows blocks the key presses.</summary>
    public bool IsBlocked { get; private set; }

    /// <summary>False in tests that drive <see cref="Pulse"/> themselves on a fake clock.</summary>
    internal bool RunTimer { get; init; } = true;

    /// <summary>What the timer was last set to in key-press mode.</summary>
    internal TimeSpan NextCheckIn { get; private set; }

    /// <summary>
    /// The longest time between two checks in key-press mode, so that the tooltip follows the user
    /// quickly. Also how long to wait before trying a blocked press again.
    /// </summary>
    private static readonly TimeSpan CheckPeriod = TimeSpan.FromSeconds(1);

    /// <summary>The shortest time between two checks: the input clock only moves every 10 to 16 ms.</summary>
    private static readonly TimeSpan MinCheckPeriod = TimeSpan.FromMilliseconds(10);

    /// <summary>
    /// Only used when Windows had not yet recorded Wakeful's press by the time SendInput
    /// returned: newer input this soon after the press is taken to be the press.
    /// </summary>
    internal const uint OwnInputFallbackWindowMs = 100;

    /// <summary>
    /// With a short interval, presses also start while the user is only reading. After this long
    /// without input they are away, and a blocked press is worth a notification.
    /// </summary>
    internal static readonly TimeSpan AwayAfter = TimeSpan.FromMinutes(2);

    /// <summary>A user who is back this soon has just seen the report.</summary>
    internal static readonly TimeSpan JustReported = TimeSpan.FromSeconds(30);

    /// <summary>The input clock is this coarse, so an input time just before a press can still be that press.</summary>
    private const int TickSlackMs = 50;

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
        Exception? keyFailure = null;
        var waitingChanged = false;
        var reportBlocked = false;
        var reportBack = false;
        lock (_gate)
        {
            // Ignore ticks queued by a timer that has since been stopped or replaced.
            if (_disposed || !IsActive || generation != _generation)
            {
                return;
            }

#pragma warning disable CA1031 // A failed pulse must never crash the tray app.
            if (Options.Mode == KeepAwakeMode.KeyPress)
            {
                try
                {
                    // Set first, so that the loop goes on even if this check fails.
                    ScheduleCheck(CheckPeriod);
                    waitingChanged = CheckInput(out reportBlocked, out reportBack);
                }
                catch (Exception ex)
                {
                    keyFailure = ex;
                }
            }

            try
            {
                if (Options.Mode == KeepAwakeMode.KeyPress)
                {
                    RenewRequestWhenDue();
                }
                else
                {
                    Request();
                    RecordPulse();
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
#pragma warning restore CA1031
        }

        if (waitingChanged)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        if (reportBack)
        {
            UserBackAfterBlock?.Invoke(this, EventArgs.Empty);
        }

        if (reportBlocked)
        {
            KeyPressBlocked?.Invoke(this, EventArgs.Empty);
        }

        if ((failure ?? keyFailure) is { } error)
        {
            PulseFailed?.Invoke(this, new KeepAwakeErrorEventArgs(error, onlyKeyPress: failure is null));
        }
    }

    /// <summary>Asks Windows to keep the PC and the screen on. Asking again replaces the last request.</summary>
    private void Request()
    {
        _native.SetKeepAwake(true);
        _holdingExecutionState = true;
    }

    /// <summary>
    /// Key-press mode checks the input about every second, whatever the interval is, and renews the
    /// request on the way. After a failure it tries again at the next renewal.
    /// </summary>
    private void RenewRequestWhenDue()
    {
        var now = _native.GetTickCount();
        if (_requestedAt is uint requested && Elapsed(requested, now) < KeepAwakeOptions.ExecutionStateRenewal)
        {
            return;
        }

        _requestedAt = now;
        Request();
    }

    /// <summary>
    /// One check in key-press mode: press when there has been no input for the interval, then set the
    /// timer for the next check. Returns true when <see cref="IsWaitingForUser"/> changed.
    /// </summary>
    private bool CheckInput(out bool reportBlocked, out bool reportBack)
    {
        reportBack = false;

        // Read in this order, so the last input is never newer than "now".
        var lastInput = _native.GetLastInputTick();
        var now = _native.GetTickCount();

        if (lastInput != _lastObservedInput)
        {
            // Normally the press's exact input time is known (read right after sending), so
            // anything else is the user. A time window is only the fallback, and it must stay
            // short: with a 1 s interval, all of the user's input falls within 1 s of a press.
            // While presses are blocked and tried again every second, new input is always taken
            // to be the user. Guessing wrong never makes Wakeful press too early or too late, it
            // only shows "paused" for one more interval.
            var isOwnPress = _ownPressStamp is uint stamp
                ? lastInput == stamp
                : !IsBlocked && _lastOwnPress is uint own && IsRightAfter(own, lastInput);
            if (isOwnPress)
            {
                _ownPressStamp = lastInput;
            }
            else
            {
                // The user did something. Right after a try it may also be that press, recorded late,
                // so say nothing about a block yet; a user who is back does more than one thing.
                var maybeOwn = _lastOwnPress is uint attempt && IsRightAfter(attempt, lastInput);
                _lastUserInput = lastInput;
                _lastOwnPress = null;
                _ownPressStamp = null;
                EndBlock();
                reportBack = !maybeOwn && TakeReportForUser(now);
            }

            _lastObservedInput = lastInput;
        }

        if (_lastOwnPress is uint press)
        {
            CheckPress(press, lastInput);
        }

        var waiting = Elapsed(_lastUserInput, now) < Options.Interval;
        var changed = waiting != IsWaitingForUser;
        IsWaitingForUser = waiting;

        var withoutInput = Elapsed(lastInput, now);
        var untilDue = Options.Interval - withoutInput;
        if (untilDue <= TimeSpan.Zero)
        {
            // Recorded before sending so the press is recognized even if sending throws part-way.
            _lastOwnPress = now;
            _ownPressStamp = null;
            Press();

            var afterPress = _native.GetLastInputTick();
            if (afterPress != lastInput)
            {
                // Windows has recorded the press: remember its exact time.
                _ownPressStamp = afterPress;
                _lastObservedInput = afterPress;
                untilDue = Options.Interval - Elapsed(afterPress, _native.GetTickCount());
            }
            else
            {
                // Not yet, or it was blocked. Look again soon.
                untilDue = CheckPeriod < Options.Interval ? CheckPeriod : Options.Interval;
            }
        }

        ScheduleCheck(untilDue);
        reportBlocked = withoutInput >= AwayAfter && ShouldReportBlock(now);
        return changed;
    }

    /// <summary>Sets the timer for the next check, a second from now at the latest.</summary>
    private void ScheduleCheck(TimeSpan untilDue)
    {
        NextCheckIn = NextCheck(untilDue);
        _timer?.Change(NextCheckIn, Timeout.InfiniteTimeSpan);
    }

    private static TimeSpan NextCheck(TimeSpan untilDue) =>
        untilDue < MinCheckPeriod ? MinCheckPeriod : untilDue > CheckPeriod ? CheckPeriod : untilDue;

    /// <summary>
    /// The time from <paramref name="from"/> to <paramref name="to"/> on the GetTickCount clock. Input
    /// can be stamped a moment after "now"; that counts as no time at all, not as 49 days.
    /// </summary>
    private static TimeSpan Elapsed(uint from, uint to)
    {
        var elapsed = unchecked(to - from);
        return elapsed > uint.MaxValue - 1_000 ? TimeSpan.Zero : TimeSpan.FromMilliseconds(elapsed);
    }

    /// <summary>
    /// Presses the key. When Windows says it refused, that is the same as dropping the press
    /// silently: the last-input time doesn't move, and the next check sees it.
    /// </summary>
    private void Press()
    {
        try
        {
            _native.SendKeyPress(Options.Key);
        }
        catch (Win32Exception)
        {
            return;
        }

        RecordPulse();
    }

    /// <summary>True when input came so soon after a press that it can be that press.</summary>
    private static bool IsRightAfter(uint press, uint lastInput) => unchecked(lastInput - press) <= OwnInputFallbackWindowMs;

    /// <summary>True when Windows has seen input since <paramref name="press"/>: that press, or the user.</summary>
    private static bool HasCounted(uint press, uint lastInput) => unchecked((int)(lastInput - press)) >= -TickSlackMs;

    private void CheckPress(uint press, uint lastInput)
    {
        if (HasCounted(press, lastInput))
        {
            EndBlock();
        }
        else
        {
            IsBlocked = true;
        }
    }

    private void EndBlock()
    {
        IsBlocked = false;
        _blockReported = false;
    }

    private bool ShouldReportBlock(uint now)
    {
        if (!IsBlocked || _blockReported)
        {
            return false;
        }

        _blockReported = true;
        _reportedAt = now;
        return true;
    }

    /// <summary>The user is back: true when they should hear about a block they probably missed.</summary>
    private bool TakeReportForUser(uint now)
    {
        var missed = _reportedAt is uint reported
            && Elapsed(reported, now) >= JustReported;
        _reportedAt = null;
        return missed;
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
        // Takes effect at once; the timer only renews it.
        try
        {
            _requestedAt = _native.GetTickCount();
            Request();
        }
        catch (Win32Exception) when (Options.Mode == KeepAwakeMode.KeyPress)
        {
            // The key presses can still do the job. The first check asks again and reports a failure.
            // In execution-state mode there is nothing else, so there it throws and nothing has changed.
            _requestedAt = null;
        }

        _lastOwnPress = null;
        _ownPressStamp = null;
        _reportedAt = null;
        EndBlock();

        IsActive = true;
        var generation = ++_generation;
        if (Options.Mode == KeepAwakeMode.KeyPress)
        {
            // Whatever happened before Wakeful became active counts as the user's last input.
            _lastObservedInput = _lastUserInput = _native.GetLastInputTick();
            IsWaitingForUser = true;
            var untilDue = Options.Interval - Elapsed(_lastUserInput, _native.GetTickCount());
            _timer = RunTimer ? new Timer(OnTimer, generation, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan) : null;
            ScheduleCheck(untilDue);
        }
        else
        {
            _timer = RunTimer ? new Timer(OnTimer, generation, Options.Interval, Options.Interval) : null;
        }
    }

    private void StopCore()
    {
        IsActive = false;
        IsWaitingForUser = false;
        EndBlock();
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
