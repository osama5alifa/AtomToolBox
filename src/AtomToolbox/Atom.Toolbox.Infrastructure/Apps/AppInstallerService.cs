using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Domain.Common;
using Atom.Toolbox.Domain.Maintenance;
using Atom.Toolbox.Infrastructure.Catalog;
using Atom.Toolbox.Infrastructure.Processes;
using Atom.Toolbox.Infrastructure.Security;

namespace Atom.Toolbox.Infrastructure.Apps;

/// <summary>
/// Catalog-driven installer: downloads with a pooled HttpClient (no curl process) and hands
/// the file to the vendor's installer. Every operation is cancellable and progress-reporting.
/// </summary>
public sealed class AppInstallerService(IEnvironmentService environment) : IAppInstallerService
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AutomaticDecompression = System.Net.DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 10
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new(StringComparer.OrdinalIgnoreCase);

    static AppInstallerService()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("AtomToolBox/" + Atom.Toolbox.Infrastructure.SystemInfo.AppVersion.Text);
    }

    public async Task<OperationResult> InstallAsync(
        AppCatalogEntry app,
        IProgress<AppInstallProgress> progress,
        Func<string, Task<bool>>? confirmUntrusted = null,
        CancellationToken cancellationToken = default)
    {
        if (!_running.TryAdd(app.Id, CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)))
        {
            return OperationResult.Fail("This app is already installing.");
        }

        var source = _running[app.Id];
        var token = source.Token;
        var folder = "";

        try
        {
            // An elevated setup loads files that lie beside it, so its folder must be new and closed to normal programs.
            folder = environment.IsElevated
                ? AdminFolder.CreateNew(CleanStart.TempFolder())
                : Directory.CreateDirectory(Path.Combine(CleanStart.TempFolder(), Guid.NewGuid().ToString("N"))).FullName;
            var temp = Path.Combine(folder, app.FileName);
            var bundled = app.InstallType == "bundled";
            if (bundled)
            {
                await File.WriteAllBytesAsync(temp, CatalogResources.ReadSetup(app.FileName), token).ConfigureAwait(false);
            }
            else
            {
                progress.Report(new AppInstallProgress(app.Id, "DOWNLOADING", 0));
                await DownloadAsync(app.Url, temp, app.Id, progress, token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();

            // Other programs may read the file but not change or replace it until the installer
            // has finished, so the file that was checked is the file that runs.
            using var hold = HoldUnchanged(temp);

            if (!HasExpectedType(hold, app.InstallType))
            {
                throw new InvalidOperationException(
                    $"The link for {app.Name} is out of date: it no longer leads to an installer. Get the app from its own website.");
            }

            // The installer runs elevated. Check first who signed it; anything but the expected
            // publisher needs the user's explicit OK. A bundled setup is part of this app.
            if (!IsZip(app.InstallType) && !bundled)
            {
                progress.Report(new AppInstallProgress(app.Id, "VERIFYING", 100));
                var signature = Authenticode.Verify(temp);
                if (SignerProblem(signature, app.Publishers) is { } problem)
                {
                    var question =
                        $"{app.Name}: {problem}.\n\n" +
                        $"Downloaded from: {app.Url}\n\n" +
                        (app.InstallType == "portable" ? "" : "AtomToolBox would run this installer with administrator rights. ") +
                        "Only continue if you trust this file.\n\nInstall anyway?";
                    var allowed = confirmUntrusted is not null && await confirmUntrusted(question).ConfigureAwait(false);
                    if (!allowed)
                    {
                        progress.Report(new AppInstallProgress(app.Id, "CANCELLED", 0, problem));
                        return OperationResult.Fail($"Not installed: {problem}.");
                    }
                }
            }

            progress.Report(new AppInstallProgress(app.Id, "INSTALLING", 100));
            var install = await InstallPackageAsync(app, temp, token).ConfigureAwait(false);
            progress.Report(new AppInstallProgress(app.Id, install.Ok ? "DONE" : "FAILED", 100, install.Error));
            return install;
        }
        catch (OperationCanceledException)
        {
            progress.Report(new AppInstallProgress(app.Id, "CANCELLED", 0));
            return OperationResult.Fail("Installation cancelled.");
        }
        catch (Exception ex)
        {
            progress.Report(new AppInstallProgress(app.Id, "FAILED", 0, ex.Message));
            return OperationResult.Fail(ex.Message);
        }
        finally
        {
            _running.TryRemove(app.Id, out _);
            source.Dispose();
            AppChanges.Add();
            try
            {
                if (folder.Length > 0)
                {
                    Directory.Delete(folder, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The setup may still use it; a later start of the app removes it.
            }
        }
    }

    /// <summary>The first bytes tell a real installer from a web page that says "not found".</summary>
    internal static bool HasExpectedType(Stream file, string installType)
    {
        Span<byte> start = stackalloc byte[4];
        file.Position = 0;
        var read = file.ReadAtLeast(start, 4, throwOnEndOfStream: false);
        file.Position = 0;
        if (read < 4)
        {
            return false;
        }
        return installType switch
        {
            "msi" => start.SequenceEqual<byte>([0xD0, 0xCF, 0x11, 0xE0]),
            "zip_extract" => start.SequenceEqual<byte>([0x50, 0x4B, 0x03, 0x04]),
            _ => start[0] == (byte)'M' && start[1] == (byte)'Z'
        };
    }

    /// <summary>Null when a valid signature belongs to one of the expected publishers.</summary>
    internal static string? SignerProblem(SignatureCheck signature, IReadOnlyList<string> publishers)
    {
        // Certificates of one company differ in commas, dots and capitals from year to year.
        static string Plain(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToUpperInvariant();

        if (signature.Status != SignatureStatus.Valid)
        {
            return signature.Detail + (signature.Signer is null ? "" : $" (signer: {signature.Signer})");
        }
        var signer = signature.Signer ?? "an unnamed publisher";
        if (publishers.Count == 0)
        {
            return $"The file is signed by {signer}. AtomToolBox does not know who normally signs this app";
        }
        return publishers.Any(p => Plain(p) == Plain(signer))
            ? null
            : $"The file is signed by {signer}, but AtomToolBox expected {string.Join(" or ", publishers)}";
    }

    internal static FileStream HoldUnchanged(string file) => new(file, FileMode.Open, FileAccess.Read, FileShare.Read);

    public void Cancel(string appId)
    {
        if (_running.TryGetValue(appId, out var source))
        {
            source.Cancel();
        }
    }

    private static async Task DownloadAsync(
        string url,
        string destination,
        string appId,
        IProgress<AppInstallProgress> progress,
        CancellationToken cancellationToken)
    {
        // Redirects from https to http are refused by the client itself.
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("Only secure (https) downloads are allowed.");
        }

        using var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"The download link did not work (code {(int)response.StatusCode}). It may be out of date. Get the app from its own website.");
        }

        var length = response.Content.Headers.ContentLength;
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);

        var buffer = new byte[128 * 1024];
        long received = 0;
        var lastReported = -1;
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            received += read;
            if (length is > 0)
            {
                var percent = (int)Math.Clamp(received * 100 / length.Value, 0, 100);
                if (percent != lastReported)
                {
                    lastReported = percent;
                    progress.Report(new AppInstallProgress(appId, "DOWNLOADING", percent));
                }
            }
        }

        if (length is > 0 && received != length)
        {
            throw new IOException("The download was interrupted before completion.");
        }
    }

    private async Task<OperationResult> InstallPackageAsync(AppCatalogEntry app, string file, CancellationToken cancellationToken)
    {
        switch (app.InstallType)
        {
            case "msi":
            {
                var result = await ProcessRunner.Shared.RunAsync(new ProcessRequest(
                    "msiexec.exe",
                    ["/i", file, "/norestart"],
                    Timeout: TimeSpan.FromMinutes(30),
                    HideWindow: false,
                    UserTemp: true), cancellationToken).ConfigureAwait(false);
                // 3010 and 1641 = installed, restart required.
                return result.Ok || (!result.TimedOut && result.ExitCode is 3010 or 1641)
                    ? OperationResult.Success
                    : OperationResult.Fail(Describe(result));
            }

            case "portable":
            {
                CopyInto(file, Path.Combine(ProgramFolder(app), app.FileName));
                return OperationResult.Success;
            }

            case "zip_extract":
            {
                // Unpacked in the protected folder first (.NET refuses paths that leave it), then copied file by file.
                var unpacked = Path.Combine(Path.GetDirectoryName(file)!, "unpacked");
                ZipFile.ExtractToDirectory(file, unpacked);
                foreach (var source in Directory.EnumerateFiles(unpacked, "*", SearchOption.AllDirectories))
                {
                    CopyInto(source, Path.Combine(ProgramFolder(app), Path.GetRelativePath(unpacked, source)));
                }
                return OperationResult.Success;
            }

            default:
                return await RunInteractiveInstallerAsync(file, app.InstallType == "bundled", cancellationToken).ConfigureAwait(false);
        }
    }

    private string ProgramFolder(AppCatalogEntry app) => Path.Combine(environment.LocalAppDataDirectory, "Programs", app.Id);

    /// <summary>Writes into the user's own folder with the user's own rights: a normal program could have turned it into a link.</summary>
    internal void CopyInto(string source, string target)
    {
        Links.Refuse(target, Path.GetDirectoryName(environment.LocalAppDataDirectory)!);
        using var input = File.OpenRead(source);
        UserRights.Run(environment.IsElevated, () =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var output = File.Create(target);
            input.CopyTo(output);
        });
    }

    /// <param name="withUserRights">For a setup that starts its program at the end: that program must not inherit administrator rights.</param>
    internal async Task<OperationResult> RunInteractiveInstallerAsync(string file, bool withUserRights, CancellationToken cancellationToken)
    {
        withUserRights &= environment.IsElevated;
        var start = new ProcessStartInfo(file)
        {
            // Without administrator rights only the shell can ask for them.
            UseShellExecute = !environment.IsElevated,
            WorkingDirectory = Path.GetDirectoryName(file)!
        };
        if (environment.IsElevated)
        {
            CleanStart.Apply(start, userTemp: true);
        }
        using var process = withUserRights ? UserRights.Start(file, "", start.WorkingDirectory) : Process.Start(start);

        if (process is null)
        {
            return OperationResult.Fail(withUserRights
                ? "This app installs for one Windows account, and AtomToolBox runs under another one than your desktop. Nothing was installed."
                : "The installer could not be started.");
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Fail(cancellationToken.IsCancellationRequested
                ? "Installation cancelled."
                : "The installer did not finish in time.");
        }

        return process.ExitCode is 0 or 3010 or 1641
            ? OperationResult.Success
            : OperationResult.Fail($"The installer exited with code {process.ExitCode}.");
    }

    private static bool IsZip(string installType) => installType == "zip_extract";

    private static string Describe(ProcessResult result)
    {
        var text = result.StandardError.Length > 0 ? result.StandardError : result.StandardOutput;
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        return line ?? $"The installer exited with code {result.ExitCode}.";
    }
}
