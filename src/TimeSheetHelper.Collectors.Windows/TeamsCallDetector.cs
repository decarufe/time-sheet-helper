using System.Text.RegularExpressions;

namespace TimeSheetHelper.Collectors.Windows;

/// <summary>A top-level window as seen by <see cref="TeamsCallDetector"/>.</summary>
public sealed record WindowInfo(string ProcessName, string Title, bool Visible);

/// <summary>
/// Finds a Teams call or meeting in progress from the top-level windows of the Teams processes, whether they have the
/// focus or not. Pure logic (no Win32), so it is unit-testable.
/// <para>
/// The main Teams window is titled "Section | Context | Organisation | account@domain | Microsoft Teams": it carries
/// the signed-in account. A call or meeting opens its own window, titled after the meeting or the other person
/// ("Daily | Microsoft Teams"), without the account. That window is the call.
/// </para>
/// </summary>
public static class TeamsCallDetector
{
    private const string Separator = " | ";

    /// <summary>Title of the call or meeting in progress, or null when there is none.</summary>
    public static string? FindCallTitle(IEnumerable<WindowInfo> windows, FocusTrackerOptions options)
    {
        foreach (var window in windows)
        {
            if (!window.Visible || !options.TeamsProcesses.Contains(window.ProcessName, StringComparer.OrdinalIgnoreCase))
                continue;
            if (CallTitle(window.Title, options) is { } title)
                return title;
        }
        return null;
    }

    /// <summary>Title recorded for a private call, like the redacted window titles.</summary>
    public const string PrivateTitle = "(privé)";

    /// <summary>
    /// The privacy settings of the window tracker apply to calls too: a call is recorded as "(privé)" when Teams is an
    /// excluded process or the title contains an excluded keyword.
    /// </summary>
    public static string Redact(string callTitle, IEnumerable<WindowInfo> windows, FocusTrackerOptions options)
    {
        var excludedProcess = windows.Any(w => options.ExcludedProcesses.Contains(w.ProcessName, StringComparer.OrdinalIgnoreCase)
            && options.TeamsProcesses.Contains(w.ProcessName, StringComparer.OrdinalIgnoreCase));
        var excludedKeyword = options.ExcludedTitleKeywords.Any(k => !string.IsNullOrWhiteSpace(k) && callTitle.Contains(k, StringComparison.OrdinalIgnoreCase));
        return excludedProcess || excludedKeyword ? PrivateTitle : callTitle;
    }

    /// <summary>The call title of a Teams window title, or null for the main window and the other Teams windows.</summary>
    public static string? CallTitle(string? windowTitle, FocusTrackerOptions options)
    {
        if (string.IsNullOrWhiteSpace(windowTitle))
            return null;

        var segments = windowTitle.Split(Separator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        // Only Teams windows end with the product name; "Microsoft Teams" alone is a hidden helper window.
        if (segments.Length < 2 || !options.TeamsTitleSuffixes.Contains(segments[^1], StringComparer.OrdinalIgnoreCase))
            return null;

        var named = segments[..^1];
        if (named.Any(s => s.Contains('@')))
            return null; // the main window shows the signed-in account

        var title = string.Join(Separator, named);
        foreach (var pattern in options.TeamsCallExcludedTitlePatterns)
        {
            try
            {
                if (Regex.IsMatch(title, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)))
                    return null;
            }
            catch (ArgumentException)
            {
                // An invalid pattern in the settings excludes nothing.
            }
            catch (RegexMatchTimeoutException)
            {
            }
        }
        return title;
    }
}
