namespace Woodpile.App.Highlighting;

/// <summary>A colored part of a line, in UTF-16 units. 16-bit fields keep large files small.</summary>
public readonly record struct SyntaxSpan(ushort Start, ushort Length, ushort ScopeId);
