using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.LiveSections.Services;

/// <summary>Matches program titles a section should ignore, such as "No event" filler.</summary>
public sealed class TitleFilter
{
    private static readonly TimeSpan _timeout = TimeSpan.FromMilliseconds(100);
    private readonly Regex? _pattern;

    private TitleFilter(Regex? pattern) => _pattern = pattern;

    public static TitleFilter Create(string? pattern) => new(
        string.IsNullOrWhiteSpace(pattern)
            ? null
            : new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, _timeout));

    public bool Excludes(string title)
    {
        try
        {
            return _pattern?.IsMatch(title) ?? false;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
