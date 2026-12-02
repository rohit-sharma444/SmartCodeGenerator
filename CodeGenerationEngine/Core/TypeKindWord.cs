using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeGenerationEngine.Core;

/// <summary>The word a message names a declared type by: class, interface, struct, record,
/// record struct or enum.</summary>
internal static class TypeKindWord
{
    public static string Of(BaseTypeDeclarationSyntax type) => type switch
    {
        EnumDeclarationSyntax => "enum",
        InterfaceDeclarationSyntax => "interface",
        StructDeclarationSyntax => "struct",
        RecordDeclarationSyntax r => r.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) ? "record struct" : "record",
        _ => "class",
    };

    /// <summary>The kind of the type named <paramref name="name"/> in <paramref name="file"/>
    /// (exact case first), or "class" when the file does not declare it.</summary>
    public static string In(string file, string name)
    {
        var declared = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot()
            .DescendantNodes().OfType<BaseTypeDeclarationSyntax>().ToList();
        var type = declared.FirstOrDefault(t => t.Identifier.Text.Equals(name, StringComparison.Ordinal))
            ?? declared.FirstOrDefault(t => t.Identifier.Text.Equals(name, StringComparison.OrdinalIgnoreCase));
        return type is null ? "class" : Of(type);
    }

    /// <summary>The word with its first letter capitalised, to start a sentence.</summary>
    public static string Capital(string word) => char.ToUpperInvariant(word[0]) + word[1..];
}
