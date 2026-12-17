using System;

namespace SpotifyHonorific.Core;

public sealed record PollEvent(DateTime Time, string Kind, string? Detail);
