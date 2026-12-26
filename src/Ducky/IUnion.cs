#if !NET11_0_OR_GREATER
namespace System.Runtime.CompilerServices;

/// <summary>Stands in for the .NET 11 type: C# unions do not exist on net10.0, so nothing implements it there.</summary>
internal interface IUnion
{
    object? Value { get; }
}
#endif
