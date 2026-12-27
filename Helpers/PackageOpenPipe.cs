using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FlashMemo.Helpers;

internal static partial class PackageOpenPipe
{
    private const string PipeName = "FlashMemo.OpenPackage";
    private static readonly TimeSpan TransferTimeout = TimeSpan.FromSeconds(5);

    internal static async Task SendAsync(string path)
    {
        using var timeout = new CancellationTokenSource(TransferTimeout);
        await using var client = new NamedPipeClientStream(
            serverName: ".",
            pipeName: PipeName,
            direction: PipeDirection.Out,
            options: PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        await client.ConnectAsync(timeout.Token)
            .ConfigureAwait(false);

        // A launch from Explorer can pass its foreground permission to the receiving process.
        if (GetNamedPipeServerProcessId(client.SafePipeHandle, out uint processId))
            AllowSetForegroundWindow(processId);

        await using var writer = new StreamWriter(client, leaveOpen: true);
        await writer.WriteLineAsync(path.AsMemory(), timeout.Token).ConfigureAwait(false);
        await writer.FlushAsync(timeout.Token).ConfigureAwait(false);
    }

    internal static async Task ListenAsync(Action<string> onPath, CancellationToken stoppingToken)
    {
        await using var pipe = new NamedPipeServerStream(
            pipeName: PipeName,
            direction: PipeDirection.In,
            maxNumberOfServerInstances: 1,
            transmissionMode: PipeTransmissionMode.Byte,
            options: PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        while (!stoppingToken.IsCancellationRequested)
        {
            await pipe.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);

            string? path = null;
            using var timeout = CancellationTokenSource
                .CreateLinkedTokenSource(stoppingToken);

            timeout.CancelAfter(TransferTimeout);

            try
            {
                using var reader = new StreamReader(pipe, leaveOpen: true);
                path = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
            }

            catch (IOException) { } // The client may have disconnected during the transfer.
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
            finally { pipe.Disconnect(); }

            if (!stoppingToken.IsCancellationRequested && path is not null && Path.IsPathFullyQualified(path))
                onPath(path);
        }
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}