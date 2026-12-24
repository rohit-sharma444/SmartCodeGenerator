using System.Diagnostics;
using DomainDiscovery;
using DomainDiscovery.Wikipedia.Dump;
using WikipediaDumpImporter;

// The import builds the index at the end, so a run that is KILLED leaves an unindexed store, in
// which every read is a full table scan. This recovers it without decoding 25 GB of bz2 again.
var indexOnly = args.Contains("--index-only", StringComparer.OrdinalIgnoreCase);

// Brings the store forward through Wikimedia's daily increments. Opt-in, and loudly costed: this is
// the expensive path, and ArticleRefresher (which runs by default, per discovery) is the cheap one.
var update = args.Contains("--update", StringComparer.OrdinalIgnoreCase);

// The date the DUMP RUN started, as yyyyMMdd — not the day it was downloaded, and not the day the
// import finished. Without it the store cannot say how old it is, and nothing can tell whether an
// increment has already been applied to it. Err EARLY: a full dump is generated over several days,
// so its content is older than its filename, and re-applying an increment the store already contains
// merely overwrites a page with itself, while skipping one loses an edit for good.
var dumpDate = args
    .FirstOrDefault(a => a.StartsWith("--dump-date=", StringComparison.OrdinalIgnoreCase))
    ?.Split('=', 2)[1];

// Records the date against a store that already exists, and stops. This is how a store imported
// before the date was recorded is told how old it is, without re-reading 25 GB to learn it.
var setDateOnly = args.Any(a => a.StartsWith("--set-dump-date=", StringComparison.OrdinalIgnoreCase));
if (setDateOnly)
{
    dumpDate = args
        .First(a => a.StartsWith("--set-dump-date=", StringComparison.OrdinalIgnoreCase))
        .Split('=', 2)[1];
}

var positional = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();

var databasePath = positional.Length > 1
    ? positional[1]
    : WikipediaStoreLocation.Resolve();

// The dump is looked for beside the store it becomes, so one folder holds both.
var dumpPath = positional.Length > 0
    ? positional[0]
    : Path.Combine(Path.GetDirectoryName(databasePath)!, "enwiki-latest-pages-articles.xml.bz2");

// These three jobs work on a store that exists. Opening one creates it, so a mistyped path used to
// leave an empty store there and report success.
if ((setDateOnly || update || indexOnly) && !File.Exists(databasePath))
{
    Console.Error.WriteLine($"Store not found: {databasePath}");
    return 1;
}

// Checked before the date is recorded: a store that says it was built from a dump nobody could read
// skips the increments between the two dates for good.
if (!setDateOnly && !update && !indexOnly && !File.Exists(dumpPath))
{
    Console.Error.WriteLine($"Dump not found: {dumpPath}");
    return 1;
}

if (dumpDate is not null)
{
    if (!int.TryParse(dumpDate, out var recorded) || recorded is < 20010101 or > 21001231)
    {
        Console.Error.WriteLine($"Not a dump date (expected yyyyMMdd): {dumpDate}");
        return 1;
    }

    var dated = new WikipediaStore(databasePath);
    dated.CreateSchema();
    dated.SetDumpDate(recorded);

    Console.WriteLine($"Store: {databasePath}");
    Console.WriteLine($"Dump date recorded: {recorded}.");

    if (setDateOnly)
        return 0;
}

if (update)
{
    var updateStore = new WikipediaStore(databasePath);
    updateStore.CreateSchema();

    Console.WriteLine($"Store: {databasePath}");

    if (updateStore.GetDumpDate() is not { } cut)
    {
        Console.Error.WriteLine(
            "This store does not know which dump it was built from, so there is no 'since' to " +
            "update from. Record it first:  --set-dump-date=yyyyMMdd");
        return 1;
    }

    var staleness = new DumpFreshness().Check(updateStore);

    if (!staleness.Answered)
    {
        Console.Error.WriteLine("Could not reach Wikimedia to ask what has been published.");
        return 1;
    }

    if (staleness.IsCurrent)
    {
        Console.WriteLine($"Already at {cut}. Nothing to apply.");
        return 0;
    }

    Console.WriteLine(
        $"Cut {cut}. {staleness.PendingDays.Count} day(s) to apply, " +
        $"~{staleness.ApproximateGigabytes:F1} GB to download.");
    Console.WriteLine();
    Console.WriteLine("Each day is downloaded, applied, and deleted before the next is fetched, so");
    Console.WriteLine("the disk never holds more than one. The store's date moves only once a day");
    Console.WriteLine("has fully landed, so a run stopped part-way resumes where it left off rather");
    Console.WriteLine("than starting again.");
    Console.WriteLine();

    var updateClock = Stopwatch.StartNew();

    new IncrementalUpdater(updateStore).Update(
        staleness.PendingDays,
        Path.Combine(Path.GetDirectoryName(databasePath) ?? ".", "incr"));

    updateClock.Stop();

    Console.WriteLine();
    Console.WriteLine($"Done in {updateClock.Elapsed:hh\\:mm\\:ss}. Store now at {updateStore.GetDumpDate()}.");
    return 0;
}

if (indexOnly)
{
    Console.WriteLine($"Store: {databasePath}");
    Console.WriteLine("Building the search index over the store as it stands...");

    var clockOnly = Stopwatch.StartNew();
    var storeOnly = new WikipediaStore(databasePath);
    storeOnly.CreateSchema();

    // Drop first, so this REBUILDS. CreateSearchIndexes is IF NOT EXISTS, so without this an index
    // left by an older version of the schema would simply be kept, and the fix would silently
    // not apply.
    storeOnly.DropSearchIndexes();
    storeOnly.CreateSearchIndexes();
    clockOnly.Stop();

    Console.WriteLine($"Indexed {storeOnly.ArticleCount:N0} articles in {clockOnly.Elapsed:hh\\:mm\\:ss}.");
    return 0;
}

Console.WriteLine($"Dump:  {dumpPath}");
Console.WriteLine($"Store: {databasePath}");
Console.WriteLine();

// Measured, not estimated. The design doc predicted 1.5-2 hours on the assumption that bz2 decode
// (23.6 MB/s, and that was NATIVE bzip2 -- SharpZipLib manages ~16) was the ceiling. It is not: the
// cost is per-page stripping, which is why the strip is spread across cores.
Console.WriteLine("This takes hours, not the 1.5-2 the design doc predicted: the ceiling is");
Console.WriteLine("per-page stripping, not bz2 decode. The run is resumable -- after a crash or a");
Console.WriteLine("deliberate stop it continues from the last committed page id.");
Console.WriteLine();
Console.WriteLine("The search index is built at the END. If this run is killed, the store is left");
Console.WriteLine("unindexed and every read is a table scan: re-run with --index-only to fix that");
Console.WriteLine("without decoding the dump again.");
Console.WriteLine();

var store = new WikipediaStore(databasePath);
store.CreateSchema();

if (store.GetLastPageId() > 0)
    Console.WriteLine($"Resuming after page id {store.GetLastPageId():N0}.");

var clock = Stopwatch.StartNew();

var stats = new ImportRunner(store, message =>
        Console.WriteLine($"[{clock.Elapsed:hh\\:mm\\:ss}] {message}"))
    .Run(DumpPageReader.ReadBz2(dumpPath));

clock.Stop();

var sizeGb = new FileInfo(databasePath).Length / 1024d / 1024d / 1024d;

Console.WriteLine();
Console.WriteLine($"Done in {clock.Elapsed:hh\\:mm\\:ss}.");
Console.WriteLine($"  articles:  {stats.Articles:N0}");
Console.WriteLine($"  redirects: {stats.Redirects:N0}");
Console.WriteLine($"  skipped:   {stats.Skipped:N0}");
Console.WriteLine($"  store:     {sizeGb:F1} GB");

return 0;
