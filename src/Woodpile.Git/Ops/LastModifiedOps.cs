using System.Globalization;
using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class LastModifiedOps(GitRunner runner)
{
    internal const int BatchSize = 128;
    private static readonly GitOptions ReadOptions = new() { BackgroundRead = true };
    internal Func<string, IReadOnlyList<string>, Stream, CancellationToken, Task>? RunForTests { get; set; }

    public async Task<bool> IsShallowAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        var result = await runner.RunAsync(repoPath, ["rev-parse", "--is-shallow-repository"], ReadOptions,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.Trim() switch
        {
            "true" => true,
            "false" => false,
            _ => throw new InvalidDataException("Invalid shallow repository status."),
        };
    }

    public async Task<IReadOnlyDictionary<string, LastChange>> ReadAsync(
        string repoPath, string commit, string directory, CancellationToken cancellationToken = default)
    {
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var output = new NulRecordStream(record =>
        {
            foreach (var entry in LastModifiedParser.Parse(record + '\0'))
            {
                if (!paths.TryAdd(entry.Key, entry.Value))
                {
                    throw new InvalidDataException("Duplicate last-modified path.");
                }
            }
        }))
        {
            await RunAsync(repoPath,
                ["last-modified", "-z", "--max-depth=1", commit, "--", directory.Length == 0 ? "." : directory + "/"],
                output, cancellationToken).ConfigureAwait(false);
            output.Complete();
        }

        var oids = paths.Values.Distinct(StringComparer.Ordinal).ToArray();
        var commits = new Dictionary<string, LastChange>(StringComparer.Ordinal);
        foreach (var batch in oids.Chunk(BatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var arguments = new List<string> { "log", "--no-show-signature", "--encoding=UTF-8", "-z", "--no-walk", "--format=%H%x00%as%x00%s" };
            arguments.AddRange(batch);
            arguments.Add("--");
            var fields = new List<string>(3);
            using var output = new NulRecordStream(record =>
            {
                fields.Add(record);
                if (fields.Count != 3)
                {
                    return;
                }

                if (!DateOnly.TryParseExact(fields[1], "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    throw new InvalidDataException("Invalid last-modified author date.");
                }

                if (!batch.Contains(fields[0], StringComparer.Ordinal))
                {
                    throw new InvalidDataException("Unexpected last-modified commit ID.");
                }

                if (!commits.TryAdd(fields[0], new LastChange(fields[0], date, fields[2])))
                {
                    throw new InvalidDataException("Duplicate last-modified commit ID.");
                }
                fields.Clear();
            });
            await RunAsync(repoPath, arguments, output, cancellationToken).ConfigureAwait(false);
            output.Complete();
            if (fields.Count != 0 || batch.Any(oid => !commits.ContainsKey(oid)))
            {
                throw new InvalidDataException("Missing last-modified commit metadata.");
            }
        }

        return paths.ToDictionary(pair => pair.Key, pair => commits[pair.Value], StringComparer.Ordinal);
    }

    private Task RunAsync(string repoPath, IReadOnlyList<string> arguments, Stream output, CancellationToken cancellationToken) =>
        RunForTests is { } run
            ? run(repoPath, arguments, output, cancellationToken)
            : runner.RunToStreamAsync(repoPath, arguments, output, ReadOptions, cancellationToken);

    private sealed class NulRecordStream(Action<string> accept) : Stream
    {
        private readonly MemoryStream _record = new();
        private static readonly UTF8Encoding Utf8 = new(false, true);

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            while (!buffer.IsEmpty)
            {
                var separator = buffer.IndexOf((byte)0);
                if (separator < 0)
                {
                    _record.Write(buffer);
                    return;
                }

                _record.Write(buffer[..separator]);
                accept(Utf8.GetString(_record.GetBuffer().AsSpan(0, (int)_record.Length)));
                _record.SetLength(0);
                buffer = buffer[(separator + 1)..];
            }
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Write(buffer.Span);
            return ValueTask.CompletedTask;
        }

        public void Complete()
        {
            if (_record.Length != 0)
            {
                throw new InvalidDataException("Truncated NUL-delimited git output.");
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _record.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
