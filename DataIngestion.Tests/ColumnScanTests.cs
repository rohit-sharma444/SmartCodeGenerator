using DataIngestion.Schema;
using Xunit;

namespace DataIngestion.Tests;

public class ColumnScanTests
{
    [Fact]
    public void A_column_of_repeating_values_reports_them_all()
    {
        var table = TableOf("Status", "Draft", "Posted", "Draft", "Cancelled", "Posted");

        var scan = ColumnScan.Of(table, "Status");

        Assert.Equal(
            new[] { "Draft", "Posted", "Cancelled" }.Order(), scan.DistinctValues.ToArray().Order());
        Assert.False(scan.ExceededDistinctCap);
        Assert.Equal(9, scan.LongestValueLength);      // "Cancelled"
        Assert.Equal(2, scan.DuplicateValueCount);     // Draft and Posted each occur twice
        Assert.Equal(5, scan.NonBlankRowCount);
    }

    /// <summary>
    /// G5: the generated app compares typed values (1.5m == 1.50m), so the scan must too. Counted
    /// as text, 1.5 and 1.50 were two values, a unique rule was offered, and the seeded rows then
    /// failed it.
    /// </summary>
    [Theory]
    [InlineData("Price", "1.5", "1.50", "2")]
    [InlineData("Qty", "5", "+5", "6")]
    [InlineData("DueOn", "2024-03-01", "2024-03-01T00:00:00", "2024-04-01")]
    // The seed keeps the wall-clock time and drops the offset, so these load as one value.
    [InlineData("DueOn", "2024-01-01T10:00:00+05:00", "2024-01-01T10:00:00+00:00", "2024-04-01T10:00:00+00:00")]
    public void Values_equal_as_their_type_are_one_value(string column, string a, string b, string c)
    {
        var table = DataIngestion.Schema.Readers.CsvReader.FromText("Dups", "dups.csv",
            $"Code,{column}\r\nA,{a}\r\nB,{b}\r\nC,{c}\r\n", ',');
        Assert.NotEqual("string", table.Columns.Single(x => x.Name == column).Type);

        Assert.Equal(1, ColumnScan.Of(table, column).DuplicateValueCount);

        var entity = Assert.Single(DataModelBuilder.Build([table]).Entities);
        Assert.DoesNotContain(entity.Fields.Single(f => f.Name == column).Proposals,
            p => p.Rule.Name == "unique");
    }

    [Fact]
    public void Distinct_decimals_still_get_a_unique_proposal()
    {
        var table = DataIngestion.Schema.Readers.CsvReader.FromText("Dups", "dups.csv",
            "Code,Price\r\nA,1.5\r\nB,2.5\r\n", ',');

        var entity = Assert.Single(DataModelBuilder.Build([table]).Entities);
        Assert.Contains(entity.Fields.Single(f => f.Name == "Price").Proposals,
            p => p.Rule.Name == "unique");
    }

    [Fact]
    public void The_distinct_list_stops_at_the_cap()
    {
        var values = Enumerable.Range(1, 200).Select(i => $"v{i}").ToArray();
        var table = TableOf("Reference", values);

        var scan = ColumnScan.Of(table, "Reference");

        // 51 is how "more than 50" is answered without holding a million strings for a column that
        // was never going to be a status.
        Assert.Equal(ColumnScan.DistinctCap, scan.DistinctValues.Count);
        Assert.True(scan.ExceededDistinctCap);
    }

    [Fact]
    public void A_repeat_past_the_cap_is_still_counted()
    {
        var values = Enumerable.Range(1, 200).Select(i => $"v{i}").ToList();
        values.Add("v60");

        var scan = ColumnScan.Of(TableOf("Reference", [.. values]), "Reference");

        // A column of a million references is exactly where uniqueness is most wanted, and it is
        // always past the cap. Counting repeats only among the first 51 values would propose
        // uniqueness for a column whose 60th value is duplicated — a rule the generated app then
        // refuses the source's own rows against. So the repeat count is tracked over EVERY value,
        // and only the distinct LIST is capped.
        Assert.True(scan.ExceededDistinctCap);
        Assert.Equal(1, scan.DuplicateValueCount);
    }

    [Fact]
    public void A_fifth_value_at_row_fifty_thousand_is_still_found()
    {
        var values = new List<string>();
        for (var i = 0; i < 50_000; i++)
            values.Add(i % 2 == 0 ? "Draft" : "Posted");
        values.Add("Reversed");

        var scan = ColumnScan.Of(TableOf("Status", [.. values]), "Status");

        // The whole reason the scan reads the complete table. A 200-value sample, or the 1000-row
        // ImportedData cap, would have produced a whitelist that rejects the source's own data.
        Assert.Contains("Reversed", scan.DistinctValues.ToArray());
        Assert.Equal(50_001, scan.NonBlankRowCount);
    }

    [Fact]
    public void Blank_cells_count_as_rows_but_not_as_values()
    {
        var table = TableOf("Status", "Draft", null, "   ", "Posted");

        var scan = ColumnScan.Of(table, "Status");

        // Whether a column may be blank is the Field stage's question, answered from the declared
        // nullability. A blank is not a status value.
        Assert.Equal(2, scan.DistinctValues.Count);
        Assert.Equal(2, scan.NonBlankRowCount);
        Assert.Equal(4, scan.RowCount);
    }

    [Fact]
    public void Padding_is_trimmed_the_way_the_seed_file_trims_it()
    {
        // SQL Server hands an nchar(10) back padded to ten characters, and SeedFileWriter trims
        // every value it writes. An allowed-values list holding "Active    " then refuses the
        // seed's own "Active", and a uniqueness scan that sees "A1" and "A1 " as different
        // proposes a rule the two seeded rows break.
        var table = TableOf("Code", "Active    ", "A1", "A1 ", " Closed");

        var scan = ColumnScan.Of(table, "Code");

        Assert.Equal(
            new[] { "Active", "A1", "Closed" }.Order(), scan.DistinctValues.ToArray().Order());
        Assert.Equal(1, scan.DuplicateValueCount);
        Assert.Equal(6, scan.LongestValueLength);      // "Active" and "Closed", not the padding
    }

    [Fact]
    public void A_column_that_is_not_there_scans_nothing()
    {
        var scan = ColumnScan.Of(TableOf("Status", "Draft"), "NoSuchColumn");

        Assert.Empty(scan.DistinctValues);
        Assert.Equal(0, scan.RowCount);
    }

    private static TabularTable TableOf(string column, params string?[] values)
    {
        var table = new TabularTable { Name = "T" };
        table.Columns.Add(new TabularColumn { Name = column });

        foreach (var value in values)
            table.Rows.Add([value]);

        return table;
    }
}
