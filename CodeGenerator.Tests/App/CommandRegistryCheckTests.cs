using CodeGenerator.App;

namespace CodeGenerator.Tests.App;

/// <summary>The startup check: one error line per registry problem, and never a crash.</summary>
[TestClass]
public sealed class CommandRegistryCheckTests
{
    [TestMethod]
    public void The_shipped_registry_prints_nothing()
    {
        var error = new StringWriter();

        CommandRegistryCheck.Report(error);

        Assert.AreEqual(string.Empty, error.ToString());
    }

    [TestMethod]
    public void Each_problem_is_one_error_line()
    {
        var error = new StringWriter();

        CommandRegistryCheck.Report(error, () => ["first problem.", "second problem."]);

        CollectionAssert.AreEqual(
            new[] { "Command registry error: first problem.", "Command registry error: second problem." },
            error.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [TestMethod]
    public void A_check_that_throws_prints_one_line_and_does_not_crash()
    {
        var error = new StringWriter();

        CommandRegistryCheck.Report(error, () => throw new InvalidOperationException("boom"));

        Assert.AreEqual(
            "Command registry error: the check could not run: InvalidOperationException: boom" + Environment.NewLine,
            error.ToString());
    }
}
