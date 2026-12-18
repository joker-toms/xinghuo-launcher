using System.Diagnostics;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

/// <summary>下载停滞保护的离线回归：响应头/字节流挂住时必须尽快失败，交给重试与镜像回退。</summary>
public sealed class DownloadStallGuardTests
{
    [Fact]
    public void DefaultPolicyBoundsHeadersAndStallTimeouts()
    {
        var policy = DownloadPolicy.Default;

        Assert.True(policy.HeadersTimeoutSeconds > 0 && policy.HeadersTimeoutSeconds <= 60);
        Assert.True(policy.StallTimeoutSeconds > 0 && policy.StallTimeoutSeconds <= 60);
        Assert.Equal(3, policy.RetryCount);
        Assert.Equal(12, policy.MaxConcurrentPerHost);
    }

    [Fact]
    public async Task ReadsWholeStreamAndReportsTotalBytes()
    {
        var payload = Enumerable.Range(0, 200_000).Select(i => (byte)(i % 251)).ToArray();
        using var source = new MemoryStream(payload);
        using var destination = new MemoryStream();

        var total = await DownloadStallGuard.CopyToAsync(source, destination, 5, CancellationToken.None);

        Assert.Equal(payload.Length, total);
        Assert.Equal(payload, destination.ToArray());
    }

    [Fact]
    public async Task StalledStreamFailsFastWithTimeoutException()
    {
        using var source = new NeverRespondingStream();
        using var destination = new MemoryStream();
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeoutException>(() =>
            DownloadStallGuard.CopyToAsync(source, destination, 1, CancellationToken.None));

        watch.Stop();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"停滞判定耗时过长：{watch.Elapsed}");
    }

    [Fact]
    public async Task CallerCancellationIsNotReportedAsStall()
    {
        using var source = new NeverRespondingStream();
        using var destination = new MemoryStream();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DownloadStallGuard.CopyToAsync(source, destination, 0, cancellation.Token));
    }

    private sealed class NeverRespondingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}