using System.IO.Pipes;
using System.Text.Json;

namespace Wakeful;

/// <summary>
/// Makes sure only one Wakeful runs per user session. The first instance owns a named mutex and
/// listens on a named pipe; later instances send their command-line arguments down the pipe and exit.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    // Local\ scopes the mutex to the current logon session. The GUID avoids clashes with other apps.
    private const string Id = "Wakeful-6f1c2a4e-3b7d-4e0a-9c5f-2d8e1b7a4c90";
    private static readonly string MutexName = $@"Local\{Id}";
    private static readonly string PipeName = BuildPipeName();

    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _cts = new();
    private Task? _listenTask;

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    /// <summary>Returns the instance guard when this is the first instance, otherwise null.</summary>
    public static SingleInstance? TryAcquire()
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (createdNew)
        {
            return new SingleInstance(mutex);
        }

        mutex.Dispose();
        return null;
    }

    /// <summary>Sends <paramref name="args"/> to the running instance. Returns false if it did not answer.</summary>
    public static bool SendToFirstInstance(IReadOnlyList<string> args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(TimeSpan.FromSeconds(3));
            JsonSerializer.Serialize(client, args);
            client.Flush();
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Starts listening for later instances. <paramref name="onArguments"/> runs on a background
    /// thread; marshal to the UI thread yourself.
    /// </summary>
    public void Listen(Action<string[]> onArguments)
    {
        ArgumentNullException.ThrowIfNull(onArguments);
        _listenTask = Task.Run(() => ListenLoopAsync(onArguments, _cts.Token));
    }

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            _listenTask?.Wait(TimeSpan.FromSeconds(1));
        }
        catch (AggregateException)
        {
            // Cancellation surfaces here; nothing to do.
        }

        _cts.Dispose();
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }

    // Pipes are machine-wide, so include the user and Windows session in the name.
    // PipeOptions.CurrentUserOnly additionally stops other users from connecting.
    private static string BuildPipeName()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return $"{Id}-{Environment.UserName}-{process.SessionId}";
    }

    private static async Task ListenLoopAsync(Action<string[]> onArguments, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                var args = await JsonSerializer.DeserializeAsync<string[]>(server, cancellationToken: token)
                    .ConfigureAwait(false);
                onArguments(args ?? []);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                // A client that disconnects early or sends junk must not stop the listener.
                await Task.Delay(200, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }
}
