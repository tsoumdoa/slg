namespace Slg;

/// <summary>A reference type that never changes after construction. The solve cache can keep it
/// between solves and compares it by identity.</summary>
public interface IImmutable;
