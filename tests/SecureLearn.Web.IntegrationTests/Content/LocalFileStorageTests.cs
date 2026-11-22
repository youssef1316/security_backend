using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SecureLearn.Application.Features.Uploads;
using SecureLearn.Infrastructure.Storage;

namespace SecureLearn.Web.IntegrationTests.Content;

/// <summary>The local file store on its own (no database): key safety, counting, hashing, atomic commit. A throw-away folder per test.</summary>
public sealed class LocalFileStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "storage-tests", Guid.NewGuid().ToString("N"), "uploads");

    private LocalFileStorage NewStorage() =>
        new(Options.Create(new UploadOptions { RootPath = _root }), new FakeEnvironment(), NullLogger<LocalFileStorage>.Instance);

    public void Dispose()
    {
        var top = Path.GetDirectoryName(_root)!;
        if (Directory.Exists(top))
        {
            Directory.Delete(top, recursive: true);
        }
    }

    [Fact]
    public void The_root_and_the_staging_folder_are_created_when_missing()
    {
        Directory.Exists(_root).ShouldBeFalse();

        _ = NewStorage();

        Directory.Exists(_root).ShouldBeTrue();
        Directory.Exists(Path.Combine(_root, ".staging")).ShouldBeTrue();
    }

    [Fact]
    public async Task Stage_counts_and_hashes_while_streaming_then_commit_moves_the_file_and_open_reads_it_back()
    {
        var storage = NewStorage();
        var bytes = Encoding.ASCII.GetBytes("%PDF-1.4 some content");
        var key = StorageKeys.ForOffering(Guid.NewGuid());

        var result = await storage.StageAsync(new MemoryStream(bytes), 1024, CancellationToken.None);

        result.File.ShouldNotBeNull();
        result.File.SizeBytes.ShouldBe(bytes.Length);
        result.File.Sha256.ShouldBe(Convert.ToHexStringLower(SHA256.HashData(bytes)));
        result.File.Header.ToArray().ShouldBe(bytes[..16]);
        Directory.GetFiles(Path.Combine(_root, ".staging")).Length.ShouldBe(1);

        await storage.CommitAsync(result.File, key, CancellationToken.None);

        Directory.GetFiles(Path.Combine(_root, ".staging")).ShouldBeEmpty();
        await using var read = (await storage.OpenReadAsync(key, CancellationToken.None))!;
        using var copy = new MemoryStream();
        await read.CopyToAsync(copy);
        copy.ToArray().ShouldBe(bytes);
    }

    [Fact]
    public async Task A_stream_over_the_limit_is_cut_off_and_nothing_is_kept()
    {
        var storage = NewStorage();

        var result = await storage.StageAsync(new MemoryStream(new byte[2000]), 1000, CancellationToken.None);

        result.File.ShouldBeNull();
        result.BytesRead.ShouldBeGreaterThan(1000);
        Directory.GetFiles(Path.Combine(_root, ".staging")).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_declared_length_is_not_trusted_a_stream_that_lies_about_its_length_is_counted_for_real()
    {
        var storage = NewStorage();

        var result = await storage.StageAsync(new LyingStream(new byte[5000]), 4000, CancellationToken.None);

        result.File.ShouldBeNull();
    }

    [Fact]
    public async Task A_failing_stream_leaves_no_partial_file()
    {
        var storage = NewStorage();

        await Should.ThrowAsync<IOException>(() => storage.StageAsync(new FailingStream(), 1000, CancellationToken.None));

        Directory.GetFiles(Path.Combine(_root, ".staging")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Discard_removes_the_staged_file()
    {
        var storage = NewStorage();
        var result = await storage.StageAsync(new MemoryStream([1, 2, 3]), 1000, CancellationToken.None);

        await storage.DiscardAsync(result.File!);

        Directory.GetFiles(Path.Combine(_root, ".staging")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Commit_never_overwrites_an_existing_key()
    {
        var storage = NewStorage();
        var key = StorageKeys.ForOffering(Guid.NewGuid());
        var first = await storage.StageAsync(new MemoryStream([1]), 1000, CancellationToken.None);
        await storage.CommitAsync(first.File!, key, CancellationToken.None);
        var second = await storage.StageAsync(new MemoryStream([2]), 1000, CancellationToken.None);

        await Should.ThrowAsync<IOException>(() => storage.CommitAsync(second.File!, key, CancellationToken.None));

        await using var read = (await storage.OpenReadAsync(key, CancellationToken.None))!;
        read.ReadByte().ShouldBe(1);
    }

    [Fact]
    public async Task Delete_removes_a_stored_file_and_a_missing_one_is_not_an_error()
    {
        var storage = NewStorage();
        var key = StorageKeys.ForOffering(Guid.NewGuid());
        var staged = await storage.StageAsync(new MemoryStream([1]), 1000, CancellationToken.None);
        await storage.CommitAsync(staged.File!, key, CancellationToken.None);

        await storage.DeleteAsync(key);
        await storage.DeleteAsync(key);

        (await storage.OpenReadAsync(key, CancellationToken.None)).ShouldBeNull();
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("..")]
    [InlineData("a/../../outside")]
    [InlineData("/etc/passwd")]
    [InlineData("\\windows\\system32")]
    [InlineData("a\\b")]
    [InlineData(".staging/00000000000000000000000000000000")]
    [InlineData("abc/def.pdf")]
    [InlineData("ABC/DEF")]
    [InlineData("")]
    [InlineData("a//b")]
    [InlineData("a/b/c/d/e")]
    [InlineData("a/b\0")]
    [InlineData("%2e%2e/x")]
    public async Task A_key_that_is_not_a_plain_guid_path_never_reaches_the_disk(string key)
    {
        var storage = NewStorage();
        var staged = await storage.StageAsync(new MemoryStream([1]), 1000, CancellationToken.None);

        Should.Throw<ArgumentException>(() => storage.ResolveKey(key));
        await Should.ThrowAsync<ArgumentException>(() => storage.CommitAsync(staged.File!, key, CancellationToken.None));
        await Should.ThrowAsync<ArgumentException>(() => storage.OpenReadAsync(key, CancellationToken.None));
        await storage.DeleteAsync(key); // refused and logged, never thrown, never deletes anything
        await storage.DiscardAsync(staged.File!);
    }

    [Fact]
    public void A_server_made_key_resolves_to_a_path_below_the_root()
    {
        var storage = NewStorage();
        var key = StorageKeys.ForOffering(Guid.NewGuid());

        var path = storage.ResolveKey(key);

        path.ShouldStartWith(Path.GetFullPath(_root) + Path.DirectorySeparatorChar);
        key.ShouldMatch("^[0-9a-f-]{36}/[0-9a-f]{32}$");
    }

    private sealed class FakeEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    // Claims a tiny length while delivering more bytes (what a hostile Content-Length would do).
    private sealed class LyingStream(byte[] data) : Stream
    {
        private readonly MemoryStream _inner = new(data);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => 1;
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class FailingStream : Stream
    {
        private bool _first = true;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_first)
            {
                _first = false;
                buffer[offset] = 1;
                return 1;
            }

            throw new IOException("connection reset");
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
