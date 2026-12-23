using Woodpile.Platform.Pipes;

namespace Woodpile.Tests.Platform;

public sealed class LocalPipeTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task Ask_WithTheToken_GetsTheAnswer()
    {
        using var server = new LocalPipeServer((question, _) => Task.FromResult<string?>($"{question} -> пароль\n"));

        Assert.Equal("a\nb -> пароль\n", await LocalPipeClient.AskAsync(server.PipeName, server.Token, "a\nb"));
        Assert.Equal("second -> пароль\n", await LocalPipeClient.AskAsync(server.PipeName, server.Token, "second"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("wrong")]
    public async Task Ask_WithAWrongToken_IsRefusedWithoutAQuestion(string token)
    {
        var asked = 0;
        using var server = new LocalPipeServer((_, _) =>
        {
            asked++;
            return Task.FromResult<string?>("secret");
        });

        Assert.Null(await LocalPipeClient.AskAsync(server.PipeName, token, "question"));
        Assert.Equal(0, asked);
    }

    [Fact]
    public async Task Ask_WhenTheServerRefuses_ReturnsNull()
    {
        using var server = new LocalPipeServer((_, _) => Task.FromResult<string?>(null));

        Assert.Null(await LocalPipeClient.AskAsync(server.PipeName, server.Token, "question"));
    }

    [Fact]
    public async Task Ask_WhenTheClientLeaves_CancelsTheQuestion()
    {
        var asked = new TaskCompletionSource();
        var cancelled = new TaskCompletionSource();
        using var server = new LocalPipeServer(async (_, token) =>
        {
            asked.SetResult();
            await using var registration = token.Register(cancelled.SetResult);
            await cancelled.Task;
            return null;
        });
        using var client = new CancellationTokenSource();

        var answer = LocalPipeClient.AskAsync(server.PipeName, server.Token, "question", client.Token);
        await asked.Task.WaitAsync(Limit);
        await client.CancelAsync();

        Assert.Null(await answer.WaitAsync(Limit));
        await cancelled.Task.WaitAsync(Limit);
    }

    [Fact]
    public async Task Ask_WhenTheServerStops_ReturnsNull()
    {
        var asked = new TaskCompletionSource();
        var server = new LocalPipeServer(async (_, token) =>
        {
            asked.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return "late";
        });

        var answer = LocalPipeClient.AskAsync(server.PipeName, server.Token, "question");
        await asked.Task.WaitAsync(Limit);
        server.Dispose();

        Assert.Null(await answer.WaitAsync(Limit));
    }
}
