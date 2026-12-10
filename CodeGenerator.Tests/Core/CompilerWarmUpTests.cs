using CodeGenerationEngine.Core;

namespace CodeGenerator.Tests.Core;

/// <summary>The console's background warm-up runs Roslyn once and leaves nothing behind.</summary>
[TestClass]
public class CompilerWarmUpTests
{
    [TestMethod]
    public void WarmUp_does_not_throw_and_a_later_compile_still_works()
    {
        Compiler.WarmUp();
        Compiler.WarmUp();

        var result = Compiler.Compile("public class AfterWarmUp { public int Value { get; set; } }");

        Assert.IsTrue(result.Success);
    }

    [TestMethod]
    public void WarmUp_runs_beside_a_real_compile()
    {
        // The console starts it on the pool while the user's first command may already compile.
        var warm = Task.Run(Compiler.WarmUp);
        var result = Compiler.Compile("public class BesideWarmUp { public string Name { get; set; } = \"\"; }");
        warm.Wait(TimeSpan.FromMinutes(2));

        Assert.IsTrue(result.Success);
        Assert.IsTrue(warm.IsCompletedSuccessfully);
    }
}
