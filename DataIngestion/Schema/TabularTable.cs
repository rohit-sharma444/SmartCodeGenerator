using System.Globalization;
namespace DataIngestion.Schema;

/// <summary>
/// The one shape every data-source reader produces, and the only shape the normalization
/// analyser, <see cref="DataIngestion.DataModelBuilder"/> and the seed importer consume. That
/// is what makes Excel and SQL Server cheap later: they add a reader and touch nothing else.
/// </summary>
/// <remarks>
/// Rows hold RAW STRINGS, not typed values, because CSV, TXT and JSON all arrive as text and
/// typing is an inference over that text. Conversion to the column's type happens once, at
/// seed-writing time, so no stage has to agree with any other about when a value became typed.
/// A cell is null when the source had no value there.
/// </remarks>
public sealed class TabularTable
{
    /// <summary>The table's own name — a SQL table, a spreadsheet sheet, a JSON property, or a
    /// file's base name. Becomes the entity name.</summary>
    public required string Name { get; init; }

    public List<TabularColumn> Columns { get; } = new();

    /// <summary>One entry per row, each as long as <see cref="Columns"/>.</summary>
    public List<string?[]> Rows { get; } = new();

    /// <summary>The foreign keys the source declared, or empty when it declares none.</summary>
    public List<TabularForeignKey> ForeignKeys { get; } = new();

    /// <summary>
    /// What reading this table cost that the user must be told — a lossy column type, a column
    /// or sheet that could not be kept. <c>TabularImport</c> passes every one on to the import
    /// notes, which is what both the command line and the workflow page print.
    /// </summary>
    public List<string> Notes { get; } = new();

    /// <summary>What to call the source in a message to the user ("Orders.csv"). Falls back to
    /// <see cref="Name"/>.</summary>
    public string? SourceLabel { get; init; }

    public string Label => SourceLabel ?? Name;

    /// <summary>
    /// The table's own name in the source, when it is read under another one: hr.Note, read as
    /// HrNote because dbo has a Note too. Null when <see cref="Name"/> is the source's name.
    /// </summary>
    /// <remarks>
    /// The table's key is still named for it (NoteId), and is recognised as the table's own key
    /// by this name; without it, HrNote kept NoteId as an ordinary field.
    /// </remarks>
    public string? SourceName { get; init; }

    /// <summary>
    /// Whether a key value naming one of this table's rows may differ from it in case, as SQL
    /// Server's default collation lets c001 name C001. Only the SQL reader sets it; a file has no
    /// collation to follow, so its keys match exactly.
    /// </summary>
    /// <remarks>
    /// An exact match still wins, and when two of the table's keys differ only by case (a
    /// case-sensitive database) only the exact match links.
    /// </remarks>
    public bool KeysMatchIgnoringCase { get; init; }

    /// <summary>Whether the reader stopped before the source's last row, so <see cref="Rows"/> is
    /// only part of the table. Only the SQL reader stops early.</summary>
    public bool IsPartial { get; set; }

    /// <summary>How many rows the source holds, when <see cref="IsPartial"/> and the source could
    /// say; null otherwise.</summary>
    public long? SourceRowCount { get; set; }

    /// <summary>
    /// What to add to a claim about "all" the rows, or empty for a table read in full.
    /// </summary>
    /// <remarks>
    /// A rule found in every row READ is still offered -- the user decides whether to accept it --
    /// but it must not read as though it held in the whole table, which is the claim that turns a
    /// sample into a rule the generated app then enforces against the rest of the user's data.
    /// </remarks>
    public string PartialNote
        => !IsPartial
            ? string.Empty
            : SourceRowCount is { } total
                ? $" (read {Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} of the table's {total.ToString("N0", CultureInfo.InvariantCulture)} rows)"
                : $" (read {Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} rows, not the whole table)";

    public int IndexOf(string column)
        => Columns.FindIndex(c => string.Equals(c.Name, column, StringComparison.OrdinalIgnoreCase));

    /// <summary>The cell at <paramref name="row"/> in <paramref name="column"/>, or null when
    /// either is absent. Never throws: a ragged source is normal, not exceptional.</summary>
    public string? Value(int row, string column)
    {
        var index = IndexOf(column);
        if (index < 0 || row < 0 || row >= Rows.Count || index >= Rows[row].Length)
            return null;

        return Rows[row][index];
    }

    /// <remarks>The column is found once, not once per cell: <see cref="IndexOf"/> compares names,
    /// and every row asking again made reading a wide file cost columns times more.</remarks>
    public IEnumerable<string?> ColumnValues(string column)
    {
        var index = IndexOf(column);

        return index < 0
            ? Enumerable.Repeat<string?>(null, Rows.Count)
            : Rows.Select(row => index < row.Length ? row[index] : null);
    }
}
