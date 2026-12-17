using System.Collections.Generic;

namespace SpotifyHonorific.Core;

public sealed record SongQuery(string Text, IReadOnlyList<string> Hints);
