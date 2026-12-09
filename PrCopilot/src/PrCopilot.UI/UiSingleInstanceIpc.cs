// Licensed under the MIT License.

using System.IO.Pipes;
using PrCopilot.Inbox;

namespace PrCopilot.UI;

internal sealed class UiSingleInstanceIpc : IDisposable
{
    public const string DefaultPipeName = "pr-copilot-ui-activation";

    private readonly string _pipeName;
    private readonly FileStream? _instanceLock;
    private readonly Action<UiActivationRequest> _onRequest;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serverTask;
    private bool _disposed;

    private UiSingleInstanceIpc(string pipeName, FileStream? instanceLock, Action<UiActivationRequest> onRequest)
    {
        _pipeName = pipeName;
        _instanceLock = instanceLock;
        _onRequest = onRequest;
        _serverTask = Task.Run(ServeAsync);
    }

    public static string DefaultLockPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot", "pr-copilot-ui.lock");

    public static FileStream? TryAcquireInstanceLock(string? lockPath = null)
    {
        var path = lockPath ?? DefaultLockPath;
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static UiSingleInstanceIpc StartServer(
        Action<UiActivationRequest> onRequest,
        FileStream? instanceLock = null,
        string? pipeName = null)
    {
        ArgumentNullException.ThrowIfNull(onRequest);
        return new UiSingleInstanceIpc(pipeName ?? DefaultPipeName, instanceLock, onRequest);
    }

    public static bool TryForward(
        UiActivationRequest request,
        string? pipeName = null,
        int attempts = 5,
        int connectTimeoutMs = 500)
    {
        var name = pipeName ?? DefaultPipeName;
        for (var attempt = 0; attempt < Math.Max(1, attempts); attempt++)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                pipe.Connect(connectTimeoutMs);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                InboxPipeFrames.WriteAsync(pipe, request, timeout.Token).GetAwaiter().GetResult();
                var ack = InboxPipeFrames.ReadAsync<UiActivationAck>(pipe, timeout.Token).GetAwaiter().GetResult();
                if (ack.Accepted)
                    return true;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException)
            {
                if (attempt + 1 < attempts)
                    Thread.Sleep(150);
            }
        }
        return false;
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var request = await InboxPipeFrames.ReadAsync<UiActivationRequest>(pipe, timeout.Token).ConfigureAwait(false);
                await InboxPipeFrames.WriteAsync(pipe, new UiActivationAck(Accepted: request.SchemaVersion == 1), timeout.Token).ConfigureAwait(false);
                if (request.SchemaVersion == 1)
                    _onRequest(request);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                break;
            }
            catch
            {
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _stop.Cancel();
        try { _serverTask.Wait(TimeSpan.FromSeconds(2)); } catch { }
        _stop.Dispose();
        _instanceLock?.Dispose();
    }
}
