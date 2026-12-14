namespace Moonglade.Moderation.Tests;

public class MoongladeModeratorServiceTests
{
    private readonly MoongladeModeratorService _service = new();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Clean text")]
    public void Mask_ReturnsInputWithoutMatchingKeywords(string input)
    {
        Assert.Equal(input, _service.Mask("Reader", input, "badword").Content);
    }

    [Fact]
    public void Mask_ReplacesMatchingKeywords()
    {
        var (username, content) = _service.Mask("Badword", "This badword is offensive.", "badword|offensive");

        Assert.DoesNotContain("badword", username, StringComparison.OrdinalIgnoreCase);

        Assert.DoesNotContain("badword", content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("offensive", content, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("badword|offensive", "This contains a BADWORD.", true)]
    [InlineData("badword|offensive", "Clean text", false)]
    [InlineData("", "Any text", false)]
    [InlineData("badword", " ", false)]
    [InlineData("badword", null, false)]
    public void Detect_ReturnsWhetherInputContainsMatchingKeywords(string keywords, string input, bool expected)
    {
        Assert.Equal(expected, _service.Detect([input], keywords));
    }

    [Fact]
    public void Detect_ChecksEveryInput()
    {
        Assert.True(_service.Detect(["Clean text", "Contains badword"], "badword"));
    }

    [Fact]
    public void UsesKeywordsFromEachOperation()
    {
        Assert.True(_service.Detect(["alpha text"], "alpha"));
        Assert.False(_service.Detect(["alpha text"], "beta"));
        Assert.True(_service.Detect(["beta text"], "beta"));
    }
}
