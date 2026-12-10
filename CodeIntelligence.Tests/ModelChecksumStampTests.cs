using CodeIntelligence.Onnx;
using Xunit;

namespace CodeIntelligence.Tests;

/// <summary>The model's checksum is cached beside it, and the cache never hides a changed file.</summary>
public sealed class ModelChecksumStampTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("model-stamp-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Model(string content)
    {
        var path = Path.Combine(_folder, "model.onnx");
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void First_call_hashes_the_file_and_writes_the_stamp()
    {
        var path = Model("weights");

        Assert.Equal(ModelRegistry.Sha256(path), ModelRegistry.CachedSha256(path));
        Assert.True(File.Exists(ModelRegistry.StampPath(path)));
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    [Fact]
    public void An_unchanged_file_is_answered_from_the_stamp()
    {
        var path = Model("weights");
        _ = ModelRegistry.CachedSha256(path);

        // A stamp that names a different hash for the same size and time proves the stamp was read.
        var info = new FileInfo(path);
        var fake = new string('A', 64);
        File.WriteAllText(ModelRegistry.StampPath(path), $"{info.Length} {info.LastWriteTimeUtc.Ticks} {fake}");

        Assert.Equal(fake, ModelRegistry.CachedSha256(path));
    }

    [Fact]
    public void A_rewritten_file_is_hashed_again()
    {
        var path = Model("weights");
        _ = ModelRegistry.CachedSha256(path);

        // Same length, so only the write time tells the stamp is old.
        File.WriteAllText(path, "WEIGHTS");
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(1));

        Assert.Equal(ModelRegistry.Sha256(path), ModelRegistry.CachedSha256(path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("1 2")]
    [InlineData("7 0 short")]
    public void A_damaged_stamp_costs_the_hash_not_the_check(string stamp)
    {
        var path = Model("weights");
        File.WriteAllText(ModelRegistry.StampPath(path), stamp);

        Assert.Equal(ModelRegistry.Sha256(path), ModelRegistry.CachedSha256(path));
    }
}
