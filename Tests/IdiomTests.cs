using Xunit;

namespace Slg;

public class IdiomTests
{
    public static TheoryData<Idiom> Idioms() => Idiom.Load();

    [Theory]
    [MemberData(nameof(Idioms), DisableDiscoveryEnumeration = true)]
    public void Runs(Idiom idiom) => idiom.Check(null);

    public static TheoryData<string> Names() => new(Catalog.Current.Declared.Select((op, i) => $"{i} {op.Name}"));

    // The reference shows these examples, so each one has to work.
    [Theory]
    [MemberData(nameof(Names), DisableDiscoveryEnumeration = true)]
    public void EveryExampleRuns(string name)
    {
        var op = Catalog.Current.Declared[int.Parse(name.Split(' ')[0])];
        Assert.EndsWith(".", op.Help);
        var script = Script.Compile(op.Example);
        script.CheckNames();
        Assert.Empty(script.InputNames());
        script.Run();
        Assert.Equal(Editing.Format(op.Example), op.Example);
    }
}
