namespace CodeGenerationEngine.Core;

public static class SessionContext
{
    public static string? CurrentClass { get; set; }

    public static string? CurrentNamespace { get; set; }

    public static void Clear()
    {
        CurrentClass = null;
        CurrentNamespace = null;
    }
}