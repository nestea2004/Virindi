using AcClient.Core.Dat.Textures;

namespace AcClient.Core.Tests;

public class TextureLruTests
{
    [Fact]
    public void ReadsProtectHotEntriesAndLargeWritesEvictMultipleColdOnes()
    {
        var cache = new TextureLru<int, string>(1024);
        for (int i = 1; i <= 4; i++) cache.Store(i, i.ToString(), 256);
        Assert.True(cache.TryGetValue(1, out _));
        cache.Store(5, "five", 512);
        Assert.False(cache.TryGetValue(2, out _));
        Assert.False(cache.TryGetValue(3, out _));
        Assert.True(cache.TryGetValue(1, out _));
        Assert.True(cache.TryGetValue(4, out _));
        Assert.True(cache.TryGetValue(5, out _));
    }

    [Fact]
    public void DuplicateDecodesCountOnceAndOversizedImagesBypassCache()
    {
        var cache = new TextureLru<int, string>(1024);
        cache.Store(1, "first", 1024);
        cache.Store(1, "second", 512);
        cache.Store(2, "other", 512);
        cache.Store(3, "huge", 1025);
        Assert.False(cache.TryGetValue(3, out _));
        Assert.True(cache.TryGetValue(1, out var value));
        Assert.Equal("second", value);
        Assert.True(cache.TryGetValue(2, out _));
    }

    [Fact]
    public void FailedLookupsAreBoundedAndClearResetsBudget()
    {
        var cache = new TextureLru<int, string?>(512);
        for (int i = 0; i < 3; i++) cache.Store(i, null, 0);
        Assert.False(cache.TryGetValue(0, out _));
        Assert.True(cache.TryGetValue(1, out var missing));
        Assert.Null(missing);
        cache.Clear();
        Assert.False(cache.TryGetValue(1, out _));
        cache.Store(4, "full", 512);
        Assert.True(cache.TryGetValue(4, out _));
    }
}
