namespace CodeGenerationEngine.Models;

/// <summary>The kind of type a create command declares.</summary>
public enum DeclaredKind { Class, Record, Struct, Enum, RecordStruct }

/// <summary>The one modifier a create command puts on a type.</summary>
public enum TypeModifier { None, Abstract, Sealed, Static }

/// <summary>What C# makes of each <see cref="DeclaredKind"/>.</summary>
public static class DeclaredKinds
{
    /// <summary>A value type: a struct or a record struct. It has no base class, and its properties
    /// take no initializer unless it declares a constructor (CS8983).</summary>
    public static bool IsStruct(this DeclaredKind kind) => kind is DeclaredKind.Struct or DeclaredKind.RecordStruct;

    /// <summary>A record or a record struct: its instance properties are init-only.</summary>
    public static bool IsRecord(this DeclaredKind kind) => kind is DeclaredKind.Record or DeclaredKind.RecordStruct;

    /// <summary>The C# keyword(s) that declare a class, record, struct or record struct (an enum is
    /// written by its own generator).</summary>
    public static string Keyword(this DeclaredKind kind) => kind switch
    {
        DeclaredKind.Record => "record",
        DeclaredKind.Struct => "struct",
        DeclaredKind.RecordStruct => "record struct",
        _ => "class"
    };
}
