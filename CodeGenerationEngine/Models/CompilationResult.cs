using Microsoft.CodeAnalysis;

namespace CodeGenerationEngine.Models;

public class CompilationResult
{
    public bool Success { get; set; }

    public byte[]? AssemblyBytes { get; set; }

    /// <summary>The compilation as a reference for another one, even when it has errors.</summary>
    public MetadataReference? Reference { get; init; }

    public List<Diagnostic> Diagnostics { get; set; }
        = [];
}