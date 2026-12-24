using System.Diagnostics;
using System.Globalization;
using System.Text;
using Atom.Toolbox.Application.Abstractions;

namespace Atom.Toolbox.Infrastructure.Processes;

/// <summary>
/// Async process execution with hard timeouts. Never blocks the UI thread and never
/// leaves an orphaned child process behind on cancellation.
/// </summary>
public sealed class ProcessRunner : IProcessRunner
{
    /// <summary>How long to wait for the rest of the output once the program itself has ended.</summary>
    private static readonly TimeSpan OutputGrace = TimeSpan.FromSeconds(3);

    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);

    private static readonly HashSet<Process> Running = [];
    private static bool _stopped;

    public static ProcessRunner Shared { get; } = new();

    /// <summary>For closing the app: ends every program that still runs and starts no new one.</summary>
    public static void StopAll()
    {
        Process[] left;
        lock (Running)
        {
            _stopped = true;
            left = Running.ToArray();
        }
        foreach (var process in left)
        {
            Kill(process);
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // It has already ended.
        }
    }

    /// <summary>Starting a program takes 10 to 100 ms, so that also happens off the UI thread.</summary>
    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default) =>
        Task.Run(() => StartAsync(request, cancellationToken), CancellationToken.None);

    private static async Task<ProcessResult> StartAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var program = CleanStart.Find(request.Executable);
        if (program is null)
        {
            return new ProcessResult(-1, string.Empty, $"{request.Executable} was not found in the Windows folder.", false, stopwatch.Elapsed);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = program,
            WorkingDirectory = request.WorkingDirectory ?? Environment.SystemDirectory,
            UseShellExecute = false,
            CreateNoWindow = request.HideWindow,
            WindowStyle = request.HideWindow ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (var argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        try
        {
            CleanStart.Apply(startInfo, request.UserTemp);
            lock (Running)
            {
                if (_stopped)
                {
                    return new ProcessResult(-1, string.Empty, "AtomToolBox is closing.", false, stopwatch.Elapsed);
                }
                if (!process.Start())
                {
                    return new ProcessResult(-1, string.Empty, "The process could not be started.", false, stopwatch.Elapsed);
                }
                Running.Add(process);
            }
        }
        catch (Exception ex)
        {
            return new ProcessResult(-1, string.Empty, ex.Message, false, stopwatch.Elapsed);
        }

        try
        {
            return await WaitAsync(process, request, stopwatch, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (Running)
            {
                Running.Remove(process);
            }
        }
    }

    private static async Task<ProcessResult> WaitAsync(Process process, ProcessRequest request, Stopwatch stopwatch, CancellationToken cancellationToken)
    {
        var output = new Collector(process.StandardOutput.BaseStream);
        var error = new Collector(process.StandardError.BaseStream);

        var timeout = request.Timeout ?? TimeSpan.FromSeconds(30);
        using var timeoutSource = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timedOut = !cancellationToken.IsCancellationRequested;
            Kill(process);

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
        }

        // A program started by the child can hold the pipes open long after the child has ended.
        await Task.WhenAny(Task.WhenAll(output.Done, error.Done), Task.Delay(OutputGrace, CancellationToken.None)).ConfigureAwait(false);

        return new ProcessResult(
            timedOut ? -1 : process.ExitCode,
            output.Text().TrimEnd(),
            error.Text().TrimEnd(),
            timedOut,
            stopwatch.Elapsed);
    }

    /// <summary>
    /// Console programs write in the display language's old code page (sfc in UTF-16). Text that is
    /// valid UTF-8 is read as UTF-8, everything else with that code page.
    /// </summary>
    internal static string Decode(byte[] bytes)
    {
        if (bytes.Length > 3 && bytes.Length % 2 == 0 && bytes.Where((b, i) => i % 2 == 1 && b == 0).Count() > bytes.Length / 4)
        {
            return Encoding.Unicode.GetString(bytes).TrimStart('\uFEFF');
        }
        try
        {
            return StrictUtf8.GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(CultureInfo.InstalledUICulture.TextInfo.OEMCodePage).GetString(bytes);
        }
    }

    /// <summary>Reads a pipe to its end, but the text so far is available at any time.</summary>
    private sealed class Collector
    {
        private readonly MemoryStream _bytes = new();
        public Task Done { get; }

        public Collector(Stream stream) => Done = Task.Run(async () =>
        {
            var buffer = new byte[16 * 1024];
            try
            {
                int read;
                while ((read = await stream.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                {
                    lock (_bytes)
                    {
                        _bytes.Write(buffer, 0, read);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
            {
                // The pipe broke; keep what was read.
            }
        });

        public string Text()
        {
            byte[] bytes;
            lock (_bytes)
            {
                bytes = _bytes.ToArray();
            }
            return Decode(bytes);
        }
    }
}
