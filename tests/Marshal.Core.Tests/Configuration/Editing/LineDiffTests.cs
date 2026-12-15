using Marshal.Core.Configuration.Editing;

namespace Marshal.Core.Tests.Configuration.Editing;

public sealed class LineDiffTests
{
    private static string Render(string? oldText, string? newText) =>
        string.Join('|', LineDiff.Compute(oldText, newText).Select(line => $"{(line.Kind == LineDiffKind.Equal ? ' ' : line.Kind == LineDiffKind.Added ? '+' : '-')}{line.Text}"));

    [Fact]
    public void Compute_SameText_AllEqual() =>
        Assert.Equal(" a| b", Render("a\nb\n", "a\nb\n"));

    [Fact]
    public void Compute_ChangedLine_RemovesThenAdds() =>
        Assert.Equal(" a|-b|+x| c", Render("a\nb\nc\n", "a\nx\nc\n"));

    [Fact]
    public void Compute_InsertAndDelete() =>
        Assert.Equal(" a|+n| b|-c| d", Render("a\nb\nc\nd\n", "a\nn\nb\nd\n"));

    [Fact]
    public void Compute_NullOldText_AllAdded() =>
        Assert.Equal("+a|+b", Render(null, "a\nb\n"));

    [Fact]
    public void Compute_NullNewText_AllRemoved() =>
        Assert.Equal("-a|-b", Render("a\nb", null));

    [Fact]
    public void Compute_BothEmpty_NoLines() =>
        Assert.Empty(LineDiff.Compute("", null));

    [Fact]
    public void Compute_CrLf_TreatedAsLf() =>
        Assert.Equal(" a| b", Render("a\r\nb\r\n", "a\nb\n"));

    [Fact]
    public void Compute_Interleaved_FindsShortestEdit()
    {
        // ABCABBA -> CBABAC is the classic example with a shortest edit of 5.
        IReadOnlyList<LineDiffLine> diff = LineDiff.Compute("A\nB\nC\nA\nB\nB\nA\n", "C\nB\nA\nB\nA\nC\n");

        Assert.Equal(5, diff.Count(line => line.Kind != LineDiffKind.Equal));
    }

    [Fact]
    public void Compute_ReplayingTheDiff_GivesBothTexts()
    {
        var random = new Random(42);
        for (int round = 0; round < 200; round++)
        {
            string oldText = string.Join('\n', Enumerable.Range(0, random.Next(0, 25)).Select(_ => ((char)(97 + random.Next(0, 5))).ToString()));
            string newText = string.Join('\n', Enumerable.Range(0, random.Next(0, 25)).Select(_ => ((char)(97 + random.Next(0, 5))).ToString()));

            IReadOnlyList<LineDiffLine> diff = LineDiff.Compute(oldText, newText);

            Assert.Equal(oldText.Length == 0 ? [] : oldText.Split('\n'), diff.Where(line => line.Kind != LineDiffKind.Added).Select(line => line.Text));
            Assert.Equal(newText.Length == 0 ? [] : newText.Split('\n'), diff.Where(line => line.Kind != LineDiffKind.Removed).Select(line => line.Text));
        }
    }

    [Fact]
    public void Compute_HugeChange_FallsBackToReplace()
    {
        string oldText = string.Join('\n', Enumerable.Range(0, 3000).Select(i => $"old{i}"));
        string newText = string.Join('\n', Enumerable.Range(0, 3000).Select(i => $"new{i}"));

        IReadOnlyList<LineDiffLine> diff = LineDiff.Compute(oldText, newText);

        Assert.Equal(3000, diff.Count(line => line.Kind == LineDiffKind.Removed));
        Assert.Equal(3000, diff.Count(line => line.Kind == LineDiffKind.Added));
    }

    [Fact]
    public void FormatChanges_ListsOnlyChangesAndCuts()
    {
        IReadOnlyList<LineDiffLine> diff = LineDiff.Compute("a\nb\nc\n", "a\nx\ny\nz\n");

        Assert.Equal("- b\n- c\n+ x\n+ y\n... 1 more changed lines\n", LineDiff.FormatChanges(diff, 4));
    }
}
