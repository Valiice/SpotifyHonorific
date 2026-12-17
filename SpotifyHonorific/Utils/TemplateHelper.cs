using Scriban;
using SpotifyHonorific.Activities;
using System.Linq;

namespace SpotifyHonorific.Utils;

public static class TemplateHelper
{
    public static string GetTemplateErrors(Template template)
        => string.Join("; ", template.Messages.Select(m => m.Message));

    // Scriban's renamer exposes member names verbatim, so only the exact spelling "Context" reaches the time-varying context.
    public static bool IsTimeDependent(ActivityConfig config)
        => config.TitleTemplate.Contains("Context") || UsesProgress(config.TitleTemplate);

    public static bool UsesProgress(string template) => template.Contains("ProgressMs");
}
