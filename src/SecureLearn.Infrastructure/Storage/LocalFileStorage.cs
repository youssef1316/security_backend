using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Features.Uploads;

namespace SecureLearn.Infrastructure.Storage;

/// <summary>
/// Stores uploads on the local disk (<c>./data/uploads</c> by default: outside wwwroot, never served by static files).
/// <list type="bullet">
/// <item>Keys are made by the server (GUIDs). A key is checked twice before it touches the disk: it must match a strict
/// pattern (lower-case hex and '-' in 1-4 segments, no dots, no empty segment), AND the fully resolved path must stay
/// inside the root. A client filename is never part of a path.</item>
/// <item>Writes are streamed to <c>.staging/{token}</c> (counting bytes and hashing SHA-256 as they pass), and
/// <see cref="CommitAsync"/> renames the staged file into place (atomic on the same volume): a reader never sees half a file.</item>
/// </list>
/// Registered as a singleton: it keeps no per-request state.
/// </summary>
internal sealed partial class LocalFileStorage : IFileStorage
{
    private const string StagingFolder = ".staging";
    private const int BufferSize = 81920;

    private readonly string _root;
    private readonly string _stagingRoot;
    private readonly ILogger<LocalFileStorage> _logger;

    public LocalFileStorage(IOptions<UploadOptions> options, IHostEnvironment environment, ILogger<LocalFileStorage> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        _logger = logger;

        // Relative paths resolve against the content root, so "./data/uploads" is the same place however the app is started.
        var full = Path.GetFullPath(options.Value.RootPath, environment.ContentRootPath);
        _root = Path.TrimEndingDirectorySeparator(full);
        _stagingRoot = Path.Combine(_root, StagingFolder);
        CreateOwnerOnlyDirectory(_root);
        CreateOwnerOnlyDirectory(_stagingRoot);
    }

    public async Task<StageResult> StageAsync(Stream content, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);

        var token = Guid.CreateVersion7().ToString("N");
        var path = StagingPath(token);
        var header = new byte[FileSignatureValidator.HeaderLength];
        var headerLength = 0;
        long total = 0;
        var exceeded = false;

        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[BufferSize];
            await using (var output = new FileStream(path, WriteOptions()))
            {
                int read;
                while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                    {
                        exceeded = true; // stop reading: nothing more is accepted, and nothing is kept
                        break;
                    }

                    if (headerLength < header.Length)
                    {
                        var take = Math.Min(header.Length - headerLength, read);
                        buffer.AsSpan(0, take).CopyTo(header.AsSpan(headerLength));
                        headerLength += take;
                    }

                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
            }

            if (exceeded)
            {
                TryDelete(path);
                return new StageResult(null, total);
            }

            return new StageResult(
                new StagedFile(token, total, Convert.ToHexStringLower(hash.GetHashAndReset()), header.AsMemory(0, headerLength)),
                total);
        }
        catch
        {
            TryDelete(path); // a dropped connection or a full disk must not leave a partial file behind
            throw;
        }
    }

    public Task<Stream> OpenStagedAsync(StagedFile staged, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(staged);
        return Task.FromResult<Stream>(OpenForRead(StagingPath(staged.Token)));
    }

    public Task CommitAsync(StagedFile staged, string storageKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(staged);
        var source = StagingPath(staged.Token);
        var destination = ResolveKey(storageKey);

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Move(source, destination, overwrite: false); // same volume: an atomic rename; an existing key is never overwritten
        return Task.CompletedTask;
    }

    public Task DiscardAsync(StagedFile staged)
    {
        ArgumentNullException.ThrowIfNull(staged);
        TryDelete(StagingPath(staged.Token));
        return Task.CompletedTask;
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        var path = ResolveKey(storageKey);
        return Task.FromResult<Stream?>(File.Exists(path) ? OpenForRead(path) : null);
    }

    public Task DeleteAsync(string storageKey)
    {
        try
        {
            TryDelete(ResolveKey(storageKey));
        }
        catch (ArgumentException ex)
        {
            _logger.LogError(ex, "Refused to delete a malformed storage key");
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Key to full path. The pattern keeps ".." and absolute paths out; the containment check is a second, independent
    /// guard (it would still catch a path that escapes the root through any other trick).
    /// </summary>
    internal string ResolveKey(string storageKey)
    {
        if (string.IsNullOrEmpty(storageKey) || !KeyPattern().IsMatch(storageKey))
        {
            throw new ArgumentException("The storage key is not valid.", nameof(storageKey));
        }

        var full = Path.GetFullPath(Path.Combine(_root, storageKey.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || full.StartsWith(_stagingRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("The storage key leaves the storage root.", nameof(storageKey));
        }

        return full;
    }

    // The token is made here from a GUID; it is still validated, so a forged token cannot reach another path.
    private string StagingPath(string token)
    {
        if (!TokenPattern().IsMatch(token))
        {
            throw new ArgumentException("The staging token is not valid.", nameof(token));
        }

        return Path.Combine(_stagingRoot, token);
    }

    // Owner-only file mode on Unix (the setter is not available on Windows).
    private static FileStreamOptions WriteOptions()
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return options;
    }

    private static FileStream OpenForRead(string path) =>
        new(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.Read,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
        });

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Could not delete a storage file");
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Could not delete a storage file");
        }
    }

    private static void CreateOwnerOnlyDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [GeneratedRegex("^[0-9a-f-]{1,64}(/[0-9a-f-]{1,64}){0,3}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();
}
