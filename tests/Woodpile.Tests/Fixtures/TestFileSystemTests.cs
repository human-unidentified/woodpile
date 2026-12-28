namespace Woodpile.Tests.Fixtures;

public sealed class TestFileSystemTests
{
    [Fact]
    public void Retry_RepeatsIoAndAccessErrorsUntilTheActionSucceeds()
    {
        var attempts = 0;

        TestFileSystem.Retry(
            () =>
            {
                attempts++;
                if (attempts == 1)
                {
                    throw new IOException("busy");
                }

                if (attempts == 2)
                {
                    throw new UnauthorizedAccessException("locked");
                }
            },
            attempts: 3,
            delay: TimeSpan.Zero);

        Assert.Equal(3, attempts);
    }

    [Fact]
    public void Retry_RethrowsTheLastIoErrorAfterAllAttempts()
    {
        var attempts = 0;

        var error = Assert.Throws<IOException>(() => TestFileSystem.Retry(
            () =>
            {
                attempts++;
                throw new IOException("still busy");
            },
            attempts: 4,
            delay: TimeSpan.Zero));

        Assert.Equal(4, attempts);
        Assert.Equal("still busy", error.Message);
    }

    [Fact]
    public void Retry_RethrowsAccessErrorAfterAllAttempts()
    {
        var attempts = 0;

        Assert.Throws<UnauthorizedAccessException>(() => TestFileSystem.Retry(
            () =>
            {
                attempts++;
                throw new UnauthorizedAccessException("still locked");
            },
            attempts: 3,
            delay: TimeSpan.Zero));

        Assert.Equal(3, attempts);
    }

    [Fact]
    public void Retry_DoesNotRepeatOtherErrors()
    {
        var attempts = 0;

        Assert.Throws<InvalidOperationException>(() => TestFileSystem.Retry(
            () =>
            {
                attempts++;
                throw new InvalidOperationException("wrong");
            },
            attempts: 4,
            delay: TimeSpan.Zero));

        Assert.Equal(1, attempts);
    }
}
