using FluentAssertions;
using SpotifyHonorific.Core;

namespace SpotifyHonorific.Tests;

public class LocalMediaTemplateCheckTests
{
    [Fact]
    public void EmptyFields_AcceptsFieldsLocalModesFill()
    {
        const string template = "{{ Activity.Name }} - {{ Activity.Artists[0].Name }} {{ Activity.Album.Name }} {{ Activity.ProgressMs // 1000 }}/{{ Activity.DurationMs }} {{ Activity.Artists | array.map \"Name\" }} {{ Context.SecsElapsed }}";

        LocalMediaTemplateCheck.EmptyFields(template).Should().BeEmpty();
    }

    [Fact]
    public void EmptyFields_ListsSpotifyOnlyFieldsOnce()
    {
        const string template = "{{ Activity.Album.ReleaseDate | string.slice 0 4 }} {{ Activity.Album.Images[0].Url }} {{ Activity.Popularity }} {{ Activity.Album.ReleaseDate }}";

        LocalMediaTemplateCheck.EmptyFields(template).Should().Equal("Album.ReleaseDate", "Popularity");
        LocalMediaTemplateCheck.UsesCoverArt(template).Should().BeTrue();
    }

    [Fact]
    public void EmptyFields_ChecksTheUsersSpotifyTemplate()
    {
        const string template = "{{-\ntitle = Activity.Name | regex.replace \" +[-(].*$\" \"\"\nartist = Activity.Artists[0].Name\n-}}\n♪{{ title }}♪";

        LocalMediaTemplateCheck.EmptyFields(template).Should().BeEmpty();
    }

    [Fact]
    public void EmptyFields_TreatsSizeAsTheFieldItself()
        => LocalMediaTemplateCheck.EmptyFields("{{ Activity.Artists.size }} {{ Activity.Name.size }}").Should().BeEmpty();
}
