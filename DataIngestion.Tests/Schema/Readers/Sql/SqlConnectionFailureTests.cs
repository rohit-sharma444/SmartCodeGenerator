using DataIngestion.Schema.Readers.Sql;
using Xunit;

namespace DataIngestion.Tests.Schema.Readers.Sql;

/// <summary>
/// A connection that cannot be made is an InvalidDataException, the type the command and the build
/// page both catch. An ArgumentException or a SqlException went past them.
/// </summary>
public class SqlConnectionFailureTests
{
    [Theory]
    [InlineData("shop.sql")]
    [InlineData("Servr=x;Password=hunter2")]
    [InlineData("Server=x;Connect Timeout=abc;Password=hunter2")]
    public void Text_that_is_no_connection_string_says_what_one_looks_like(string text)
    {
        var error = Assert.Throws<InvalidDataException>(() => new SqlClientSchemaSource().Tables(text));

        Assert.Contains("not a SQL Server connection string", error.Message);
        Assert.Contains("Server=.;Database=Shop", error.Message);
        Assert.DoesNotContain("hunter2", error.Message);
    }

    [Fact]
    public void A_server_that_does_not_answer_is_said_in_one_line()
    {
        // Port 1 of this machine: nothing listens, so it is refused without a wait on the network.
        var error = Assert.Throws<InvalidDataException>(() => new SqlClientSchemaSource().Tables(
            "Server=127.0.0.1,1;Database=Shop;User Id=x;Password=hunter2;Connect Timeout=1;ConnectRetryCount=0"));

        Assert.StartsWith("Could not connect to SQL Server:", error.Message);
        Assert.DoesNotContain("hunter2", error.Message);
    }
}
