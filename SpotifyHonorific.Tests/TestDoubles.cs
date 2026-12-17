using Dalamud.Plugin.Services;
using NSubstitute;
using SpotifyAPI.Web.Http;
using SpotifyHonorific.Core;
using System.Net;

namespace SpotifyHonorific.Tests;

internal static class TestDoubles
{
    public static ChatNotifier ChatNotifier(IChatGui? chatGui = null)
    {
        var framework = Substitute.For<IFramework>();
        framework.RunOnFrameworkThread(Arg.Any<Action>())
            .Returns(ci => { ci.Arg<Action>()(); return Task.CompletedTask; });
        return new ChatNotifier(chatGui ?? Substitute.For<IChatGui>(), framework);
    }
}

internal sealed class FakeResponse : IResponse
{
    public object? Body { get; init; }
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
    public HttpStatusCode StatusCode { get; init; }
    public string? ContentType { get; init; }
}
