using System.Diagnostics;
using System.Text;

namespace TuringSignalRelay;

/// <summary>
/// Supplies streams and accounting for one already-isolated endpoint. The OS supervisor
/// owns launch, cgroup accounting, the bounded stderr pump, shutdown and disposal.
/// There is deliberately no executable-path overload and no direct process launcher here.
/// </summary>
public interface IJudgedDuplex : IDisposable
{
    Stream Requests { get; }
    Stream Responses { get; }
    long? CpuNanoseconds { get; }
    long PeakBytes { get; }
    ReadOnlyMemory<byte> DiagnosticPrefix { get; }
    void Finish();
}

/// <summary>Protocol 2: exactly one active exchange, even after a deadline elapses.</summary>
public sealed class AiProcessBridge : IDisposable
{
    public const int MaximumFrameBytes = 2 << 20;
    public const int MaximumReplyBytes = 64 << 10;
    private const long MemoryCeiling = 256L << 20;
    private readonly IJudgedDuplex channel;
    private readonly byte[] inbox = new byte[8192];
    private int cursor, end, exchanging;
    private Task? send;
    private Task<string>? receive;
    private bool closed;
    private string diagnosticText = "";
    private static readonly UTF8Encoding Strict = new(false, true);

    public AiProcessBridge(IJudgedDuplex channel)
    {
        this.channel = channel ?? throw new ArgumentNullException(nameof(channel));
        PreciseCpuAvailable = channel.CpuNanoseconds is >= 0;
    }
    public bool PreciseCpuAvailable { get; }
    public double LastCpuMilliseconds { get; private set; }
    public long ObservedPeakBytes { get; private set; }
    public string Diagnostics => closed ? diagnosticText : Diagnostic();
    private string Diagnostic()
    {
        ReadOnlySpan<byte> raw = channel.DiagnosticPrefix.Span;
        return Encoding.UTF8.GetString(raw[..Math.Min(raw.Length, 1 << 20)]);
    }

    private async Task<string> ReadLine()
    {
        using var accumulated = new MemoryStream();
        for (;;)
        {
            if (cursor == end)
            {
                end = await channel.Responses.ReadAsync(inbox.AsMemory()).ConfigureAwait(false);
                if (end == 0) throw new EndOfStreamException("AI stdout closed.");
                cursor = 0;
            }
            int stop = Array.IndexOf(inbox, (byte)'\n', cursor, end - cursor);
            int size = (stop < 0 ? end : stop) - cursor;
            if (accumulated.Length + size > MaximumReplyBytes)
                throw new InvalidDataException("AI stdout line exceeds limit.");
            accumulated.Write(inbox, cursor, size);
            cursor += size;
            if (stop < 0) continue;
            cursor++;
            byte[] data = accumulated.GetBuffer();
            int length = (int)accumulated.Length;
            if (length > 0 && data[length - 1] == '\r') --length;
            return Strict.GetString(data, 0, length);
        }
    }

    public async Task<string?> ExchangeAsync(string json, int expectedTick, Func<string,int>? replyTick,
        int wallMilliseconds, bool requireCpuBudget, CancellationToken cancellation)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        if (requireCpuBudget && !PreciseCpuAvailable)
            throw new PlatformNotSupportedException("Precise Linux CPU accounting is required.");
        if (Encoding.UTF8.GetByteCount(json) >= MaximumFrameBytes)
            throw new ArgumentException("Input frame too large.");
        if (Interlocked.Exchange(ref exchanging, 1) != 0)
            throw new InvalidOperationException("Concurrent exchanges are not allowed.");
        try
        {
            byte[] payload = Encoding.UTF8.GetBytes(json + "\n");
            long origin = Stopwatch.GetTimestamp();
            long start = channel.CpuNanoseconds ?? 0L;
            async Task<bool> InTime(Task action)
            {
                cancellation.ThrowIfCancellationRequested();
                int left = wallMilliseconds - (int)Stopwatch.GetElapsedTime(origin).TotalMilliseconds;
                if (left <= 0) return false;
                if (!action.IsCompleted)
                {
                    using var watch = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                    var clock = Task.Delay(left, watch.Token);
                    var winner = await Task.WhenAny(action, clock).ConfigureAwait(false);
                    await watch.CancelAsync().ConfigureAwait(false);
                    cancellation.ThrowIfCancellationRequested();
                    if (winner != action) return false;
                }
                await action.ConfigureAwait(false);
                return true;
            }
            // Retain timed-out operations. Never overlap reads or write interleaved JSON.
            if (send != null && !await InTime(send)) return null;
            send = channel.Requests.WriteAsync(payload.AsMemory(), cancellation).AsTask();
            if (!await InTime(send)) return null;
            send = null;
            for (;;)
            {
                receive ??= ReadLine();
                if (!await InTime(receive)) return null;
                string answer = await receive;
                receive = null;
                int tick = expectedTick < 0 ? expectedTick : replyTick!(answer);
                if (tick > expectedTick) throw new InvalidDataException("AI replied for a future tick.");
                if (tick != expectedTick) continue;
                long? cpu = channel.CpuNanoseconds;
                if (requireCpuBudget && (cpu is null || cpu < 0))
                    throw new InvalidDataException("Sandbox CPU accounting is unavailable.");
                LastCpuMilliseconds = Math.Max(0L, (cpu ?? 0L) - start) / 1_000_000d;
                long used = channel.PeakBytes;
                if (used < 0) throw new InvalidDataException("Sandbox memory accounting is unavailable.");
                ObservedPeakBytes = Math.Max(used, ObservedPeakBytes);
                if (ObservedPeakBytes > MemoryCeiling) throw new InvalidDataException("AI observed memory limit exceeded.");
                if (requireCpuBudget && LastCpuMilliseconds > 10d) return null;
                return answer;
            }
        }
        finally { Volatile.Write(ref exchanging, 0); }
    }

    public void Complete() => channel.Finish();
    public void Dispose()
    {
        if (closed) return;
        closed = true;
        try { channel.Dispose(); }
        finally
        {
            diagnosticText = Diagnostic();
            foreach (Task? outstanding in new Task?[] { send, receive })
                if (outstanding != null)
                    _ = outstanding.ContinueWith(t => { _ = t.Exception; },
                        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }
}
