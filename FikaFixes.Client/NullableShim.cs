// The BepInEx/IL2CPP reference set of this SPT build does not ship the compiler's nullable
// metadata types, while the plugin uses `string?` return annotations. Defining them here lets the
// compiler emit that metadata (they are internal, so they cannot clash with anything in a ref).
namespace System.Runtime.CompilerServices;

[AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = false)]
internal sealed class NullableAttribute : Attribute
{
    public NullableAttribute(byte value) { }
    public NullableAttribute(byte[] value) { }
}

[AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = false)]
internal sealed class NullableContextAttribute : Attribute
{
    public NullableContextAttribute(byte value) { }
}
