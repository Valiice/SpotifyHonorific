using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FluentAssertions;
using NSubstitute;
using SpotifyHonorific.Core;

namespace SpotifyHonorific.Tests;

public class HonorificTitleReaderTests
{
    private const string SongJson = """{"Title":"♪ Track - Artist ♪","IsPrefix":false,"IsOriginal":false,"Color":null}""";
    private static readonly DateTime Now = new(2026, 7, 4, 12, 0, 0, DateTimeKind.Utc);

    private static HonorificTitleReader MakeReader(ICallGateSubscriber<int, string> subscriber)
    {
        var pluginInterface = Substitute.For<IDalamudPluginInterface>();
        pluginInterface.GetIpcSubscriber<int, string>("Honorific.GetCharacterTitle").Returns(subscriber);
        return new HonorificTitleReader(pluginInterface, Substitute.For<IPluginLog>());
    }

    private static ICallGateSubscriber<int, string> FailingSubscriber()
    {
        var subscriber = Substitute.For<ICallGateSubscriber<int, string>>();
        subscriber.InvokeFunc(Arg.Any<int>()).Returns(_ => throw new InvalidOperationException("Honorific not installed"));
        return subscriber;
    }

    [Fact]
    public void TryExtractCustomTitle_CustomTitle_ReturnsTheText()
    {
        HonorificTitleReader.TryExtractCustomTitle(SongJson, out var title).Should().BeTrue();
        title.Should().Be("♪ Track - Artist ♪");
    }

    [Theory]
    [InlineData("""{"Title":"Winged Death","IsPrefix":true,"IsOriginal":true,"Color":null}""")]
    [InlineData("""{"Title":"","IsPrefix":false,"IsOriginal":false,"Color":null}""")]
    [InlineData("not json")]
    public void TryExtractCustomTitle_NoCustomTitle_ReturnsFalse(string rawJson)
    {
        HonorificTitleReader.TryExtractCustomTitle(rawJson, out var title).Should().BeFalse();
        title.Should().BeEmpty();
    }

    [Fact]
    public void TryExtractCustomTitle_IsOriginalIsJsonNull_TreatedAsCustomTitle()
    {
        HonorificTitleReader.TryExtractCustomTitle("""{"Title":"♪ Song ♪","IsOriginal":null}""", out var title).Should().BeTrue();
        title.Should().Be("♪ Song ♪");
    }

    [Fact]
    public void TryGetTitle_CustomTitleJson_ReturnsTheText()
    {
        var subscriber = Substitute.For<ICallGateSubscriber<int, string>>();
        subscriber.InvokeFunc(5).Returns(SongJson);

        MakeReader(subscriber).TryGetTitle(5, Now, out var title).Should().BeTrue();
        title.Should().Be("♪ Track - Artist ♪");
    }

    [Fact]
    public void TryGetTitle_IpcReturnsEmptyString_ReturnsFalse()
    {
        var subscriber = Substitute.For<ICallGateSubscriber<int, string>>();
        subscriber.InvokeFunc(5).Returns("");

        MakeReader(subscriber).TryGetTitle(5, Now, out var title).Should().BeFalse();
        title.Should().BeEmpty();
    }

    [Fact]
    public void TryGetTitle_UnchangedJson_KeepsTheSameAnswer()
    {
        var subscriber = Substitute.For<ICallGateSubscriber<int, string>>();
        subscriber.InvokeFunc(5).Returns(SongJson, """{"Title":"Winged Death","IsOriginal":true}""", """{"Title":"Winged Death","IsOriginal":true}""");
        var reader = MakeReader(subscriber);

        reader.TryGetTitle(5, Now, out var first).Should().BeTrue();
        reader.TryGetTitle(5, Now, out _).Should().BeFalse();
        reader.TryGetTitle(5, Now, out var cachedOriginal).Should().BeFalse();

        first.Should().Be("♪ Track - Artist ♪");
        cachedOriginal.Should().BeEmpty();
    }

    [Fact]
    public void TryGetTitle_IpcThrows_ReturnsFalseAndBacksOff()
    {
        var subscriber = FailingSubscriber();
        var reader = MakeReader(subscriber);

        reader.TryGetTitle(5, Now, out var title).Should().BeFalse();
        reader.TryGetTitle(6, Now.AddSeconds(30), out _).Should().BeFalse();
        reader.TryGetTitle(7, Now.AddSeconds(59), out _).Should().BeFalse();

        title.Should().BeEmpty();
        subscriber.Received(1).InvokeFunc(Arg.Any<int>());
    }

    [Fact]
    public void TryGetTitle_AfterBackoff_ReadsAgain()
    {
        var calls = 0;
        var subscriber = Substitute.For<ICallGateSubscriber<int, string>>();
        subscriber.InvokeFunc(Arg.Any<int>()).Returns(_ => ++calls == 1 ? throw new InvalidOperationException("Honorific not loaded yet") : SongJson);
        var reader = MakeReader(subscriber);
        reader.TryGetTitle(5, Now, out _);

        reader.TryGetTitle(6, Now.AddSeconds(60), out var title).Should().BeTrue();

        title.Should().Be("♪ Track - Artist ♪");
    }
}
