using DomainDiscovery.Wikipedia.Dump;
using WikipediaDumpImporter;
using Xunit;

namespace DomainDiscovery.Tests.Wikipedia.Dump;

/// <summary>
/// The importer's own command line, run through its entry point. A store that is not there must stay
/// not there: an empty one is read as "the store", and the real import is then made beside it.
/// </summary>
[Collection(SqliteStoreCollection.Name)]
public sealed class ImporterCommandLineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"wikicli-{Guid.NewGuid():N}");

    public ImporterCommandLineTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private string Store => Path.Combine(_dir, "store.db");

    private string MissingDump => Path.Combine(_dir, "missing.xml.bz2");

    private static int Run(params string[] args)
        => (int)typeof(ImportRunner).Assembly.EntryPoint!.Invoke(null, [args])!;

    [Theory]
    [InlineData("--index-only")]
    [InlineData("--set-dump-date=20260701")]
    [InlineData("--update")]
    public void A_job_on_an_existing_store_does_not_create_one(string option)
    {
        Assert.Equal(1, Run(MissingDump, Store, option));

        Assert.False(File.Exists(Store));
    }

    [Fact]
    public void A_missing_dump_does_not_change_the_date_of_the_store()
    {
        var store = new WikipediaStore(Store);
        store.CreateSchema();
        store.SetDumpDate(20260701);

        Assert.Equal(1, Run(MissingDump, Store, "--dump-date=20261201"));

        Assert.Equal(20260701, store.GetDumpDate());
    }

    [Fact]
    public void The_date_of_an_existing_store_can_be_set()
    {
        var store = new WikipediaStore(Store);
        store.CreateSchema();

        Assert.Equal(0, Run(MissingDump, Store, "--set-dump-date=20260701"));

        Assert.Equal(20260701, store.GetDumpDate());
    }
}
