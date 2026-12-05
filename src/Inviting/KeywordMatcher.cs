using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ProAutoInviter.Models;

namespace ProAutoInviter.Inviting;

/// <summary>What a profile made of one message.</summary>
public readonly record struct MatchResult(bool Matched, string? Keyword, string? BlockedBy, string? Reason)
{
    public bool Invites => Matched && BlockedBy is null && Reason is null;
}

/// <summary>
/// A profile's keywords and blocked words turned into regular expressions, built once and
/// rebuilt only when the profile changes.
///
/// Keyword syntax: plain text matches as whole words ("lfg" finds "LFG!" but not "lfgroup"),
/// spaces match any run of spaces, * is a wildcard inside a word ("inv*" finds inv, invite,
/// invites), and /.../ is a raw regular expression.
/// </summary>
public sealed class KeywordMatcher
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(40);

    private readonly (string Source, Regex? Regex)[] keywords;
    private readonly (string Source, Regex? Regex)[] blocked;
    private readonly bool matchAll;
    private readonly int maxLength;

    /// <summary>Patterns that failed to compile, with the error, for the profile editor.</summary>
    public IReadOnlyDictionary<string, string> Errors { get; }

    public string Signature { get; }

    public KeywordMatcher(InviteProfile profile)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        keywords = profile.Keywords.Select(k => (k, Compile(k, profile, errors))).ToArray();
        blocked = profile.BlockedWords.Select(k => (k, Compile(k, profile, errors))).ToArray();
        matchAll = profile.MatchAll;
        maxLength = profile.MaxMessageLength;
        Errors = errors;
        Signature = SignatureOf(profile);
    }

    /// <summary>Changes whenever anything that affects matching changes.</summary>
    public static string SignatureOf(InviteProfile p)
        => $"{p.Id}|{p.WholeWords}|{p.CaseSensitive}|{p.MatchAll}|{p.MaxMessageLength}|{string.Join('\u0001', p.Keywords)}|{string.Join('\u0001', p.BlockedWords)}";

    public MatchResult Evaluate(string rawText)
    {
        var text = Normalize(rawText);

        if (keywords.Length == 0)
            return new MatchResult(false, null, null, "the profile has no keywords");

        string? hit = null;
        if (matchAll)
        {
            foreach (var (source, regex) in keywords)
            {
                if (regex is null) continue;
                if (!IsMatch(regex, text)) return new MatchResult(false, null, null, null);
            }
            hit = string.Join(" + ", keywords.Where(k => k.Regex is not null).Select(k => k.Source));
        }
        else
        {
            foreach (var (source, regex) in keywords)
            {
                if (regex is not null && IsMatch(regex, text))
                {
                    hit = source;
                    break;
                }
            }
        }

        if (hit is null)
            return new MatchResult(false, null, null, null);

        // Blocked words win over keywords: "lfg tower" is still a tower request.
        foreach (var (source, regex) in blocked)
        {
            if (regex is not null && IsMatch(regex, text))
                return new MatchResult(true, hit, source, null);
        }

        if (maxLength > 0 && text.Length > maxLength)
            return new MatchResult(true, hit, null, $"message longer than {maxLength} characters");

        return new MatchResult(true, hit, null, null);
    }

    /// <summary>
    /// Finds every keyword and blocked word in a message, for the highlighting in Try a message.
    /// </summary>
    public List<(int Start, int Length, bool Blocked)> Spans(string rawText)
    {
        var text = Normalize(rawText);
        var spans = new List<(int, int, bool)>();
        void Collect((string Source, Regex? Regex)[] set, bool isBlocked)
        {
            foreach (var (_, regex) in set)
            {
                if (regex is null) continue;
                try
                {
                    foreach (Match m in regex.Matches(text))
                        if (m.Length > 0) spans.Add((m.Index, m.Length, isBlocked));
                }
                catch (RegexMatchTimeoutException) { }
            }
        }

        Collect(keywords, false);
        Collect(blocked, true);
        return spans;
    }

    private static bool IsMatch(Regex regex, string text)
    {
        try
        {
            return regex.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>
    /// The game's private-use glyphs (auto-translate brackets, item and party icons) become
    /// spaces, so "{lfg}" reads as "lfg".
    /// </summary>
    public static string Normalize(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
            sb.Append(ch is >= '' and <= '' ? ' ' : ch);
        return sb.ToString();
    }

    private static Regex? Compile(string keyword, InviteProfile profile, Dictionary<string, string> errors)
    {
        var options = RegexOptions.CultureInvariant;
        if (!profile.CaseSensitive) options |= RegexOptions.IgnoreCase;

        string pattern;
        if (keyword.Length > 2 && keyword.StartsWith('/') && keyword.EndsWith('/'))
        {
            pattern = keyword[1..^1];
        }
        else
        {
            var parts = keyword.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(part => Regex.Escape(part).Replace(@"\*", @"[\p{L}\p{N}]*"));
            pattern = string.Join(@"\s+", parts);
            if (pattern.Length == 0) return null;

            if (profile.WholeWords)
            {
                // Only add a boundary where the keyword itself starts or ends with a letter or
                // digit, so "+1" or "lf:" still work as whole words.
                var first = keyword.TrimStart()[0];
                var last = keyword.TrimEnd()[^1];
                if (char.IsLetterOrDigit(first)) pattern = @"(?<![\p{L}\p{N}])" + pattern;
                if (char.IsLetterOrDigit(last) || last == '*') pattern += @"(?![\p{L}\p{N}])";
            }
        }

        try
        {
            return new Regex(pattern, options, RegexTimeout);
        }
        catch (ArgumentException ex)
        {
            errors[keyword] = ex.Message;
            return null;
        }
    }
}
