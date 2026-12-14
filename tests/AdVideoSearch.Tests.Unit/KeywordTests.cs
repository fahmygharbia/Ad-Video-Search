using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Tests.Unit;

public sealed class KeywordTests
{
    [Fact]
    public void Trims_surrounding_whitespace()
    {
        Assert.Equal("perfume", Keyword.Create("  perfume  ").Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Rejects_an_empty_keyword(string? text)
    {
        Assert.Throws<ArgumentException>(() => Keyword.Create(text));
    }

    [Fact]
    public void Rejects_a_single_character()
    {
        Assert.Throws<ArgumentException>(() => Keyword.Create("a"));
    }

    [Fact]
    public void Accepts_the_shortest_keyword()
    {
        Assert.Equal("ab", Keyword.Create("ab").Value);
    }

    [Fact]
    public void Accepts_the_longest_keyword()
    {
        var text = new string('a', Keyword.MaxLength);

        Assert.Equal(text, Keyword.Create(text).Value);
    }

    [Fact]
    public void Rejects_a_keyword_one_character_past_the_limit()
    {
        var text = new string('a', Keyword.MaxLength + 1);

        Assert.Throws<ArgumentException>(() => Keyword.Create(text));
    }

    [Fact]
    public void Accepts_an_arabic_keyword()
    {
        Assert.Equal("عطور", Keyword.Create(" عطور ").Value);
    }

    [Fact]
    public void Rejects_the_uppercase_OR_operator()
    {
        Assert.Throws<ArgumentException>(() => Keyword.Create("perfume OR oud"));
    }

    [Fact]
    public void Keeps_a_lowercase_or_that_is_a_word()
    {
        Assert.Equal("perfume or oud", Keyword.Create("perfume or oud").Value);
    }

    [Fact]
    public void Rejects_the_exclusion_operator()
    {
        Assert.Throws<ArgumentException>(() => Keyword.Create("perfume -oud"));
    }
}
