using System;
using System.Collections.Generic;
using System.Linq;

namespace ProAutoInviter.UI;

/// <summary>What a single release note is about, which drives its colour and tag.</summary>
public enum NoteKind
{
    Added,
    Changed,
    Improved,
    Fixed,
    Removed,
}

/// <summary>One line in a release's notes.</summary>
public readonly record struct Note(NoteKind Kind, string Text);

/// <summary>One published version and everything that went into it.</summary>
public readonly record struct Release(string Version, string Headline, Note[] Notes);

/// <summary>
/// The release notes shown after an update. Newest first - add a new entry at the top
/// whenever the assembly version in ProAutoInviter.csproj changes.
/// </summary>
public static class Changelog
{
    public static readonly Release[] Releases =
    [
        new("0.4.0", "Better together",
        [
            new(NoteKind.Added, "Use several profiles at the same time, each with its own keywords, blocked words and channels: "
                                + "\"lfg\" in Say only, say, and \"lfg ce\" in Say, Yell and Shout. One of them matching is enough for an invite."),
            new(NoteKind.Added, "Tick the box next to each profile you want in Profiles, on the Dashboard or in the status bar's "
                                + "right-click menu. Clicking a name on the Dashboard or in that menu still switches to that profile alone."),
            new(NoteKind.Added, "/pai profile +name adds a profile to the ones in use, and /pai profile -name takes it out."),
            new(NoteKind.Changed, "You can leave every profile unticked. Auto-invite turns off if it was on, and won't start until you pick one."),
            new(NoteKind.Improved, "With more than one profile in use, Activity says which one matched or blocked each message."),
            new(NoteKind.Changed, "Zone profiles still switch to the zone's profile alone, and now bring back all the ones you were "
                                  + "using when you leave."),
        ]),
        new("0.3.2", "Watch the clock",
        [
            new(NoteKind.Added, "Offline party members get a banner under the status bar that stays up with a countdown to their "
                                + "removal, turning from amber to red as time runs out."),
            new(NoteKind.Added, "The banner shows how it ended: Removed, Back online, or Countdown stopped if they left on their "
                                + "own. You can see exactly when someone is removed."),
            new(NoteKind.Added, "/pai preview shows two sample countdowns: one comes back in time, one runs out."),
            new(NoteKind.Changed, "The one-off Offline, Back online and Removed pop-ups are replaced by the banner. The Activity feed "
                                  + "still lists them."),
        ]),
        new("0.3.1", "Smooth moves",
        [
            new(NoteKind.Improved, "Teleporting inside the same zone, like between aetherytes in the Occult Crescent, no longer counts "
                                   + "as a zone change: the queue and the invites waiting for an answer are kept, and Turn off when "
                                   + "changing zone doesn't fire."),
            new(NoteKind.Improved, "Loading screens no longer pause it: it keeps listening, and whoever asks while the screen is black "
                                   + "is invited as soon as it's over."),
            new(NoteKind.Added, "The status bar glides between states: the colour fades across, the state slides out as the new one "
                                + "slides in, and a ring of the new colour spreads from the frame."),
            new(NoteKind.Added, "A loading look for the bar: arcs circling the power button and a light gliding along the bottom edge. "
                                + "The top light now winds down to a stop on a pause and speeds back up after."),
            new(NoteKind.Added, "/pai preview also takes the bar through every state, to see it all without waiting."),
            new(NoteKind.Fixed, "Someone who asked during a loading screen could be invited without their character id, which the "
                                + "Occult Crescent needs."),
        ]),
        new("0.3.0", "No more empty seats",
        [
            new(NoteKind.Added, "Remove offline members: when someone in your party stays offline for the time you choose, "
                                + "they're removed and the seat can be filled again. Off until you turn it on in Rules → Party."),
            new(NoteKind.Added, "A pop-up warns you first, and anyone who comes back in time stays in the party."),
            new(NoteKind.Added, "It only acts while auto-invite is on, unless you also turn on Also while auto-invite is off. "
                                + "Only when you lead an ordinary party."),
            new(NoteKind.Added, "Diagnostics lists your party members as the game sees them, online or offline."),
        ]),
        new("0.2.1", "Quieter zone changes",
        [
            new(NoteKind.Fixed, "With a full party, the Party full pop-up no longer comes back every time you change zone. "
                                + "The same goes for Not the party leader."),
            new(NoteKind.Fixed, "No more A seat opened up right after a zone loads: the party list is read again only once it has settled."),
        ]),
        new("0.2.0", "Zone profiles and honest answers",
        [
            new(NoteKind.Added, "Zone profiles: a profile can claim zones (Profiles → Zones → Add this zone). Entering one switches to "
                                + "it, and leaving goes back to the profile you were using. Turn it on in Rules → Zones."),
            new(NoteKind.Added, "Each zone profile can also turn auto-invite on when you arrive and off when you leave. Both are "
                                + "separate choices and start off."),
            new(NoteKind.Added, "The game's replies are read: when someone declines, their seat is freed at once instead of being "
                                + "held until the invite times out. Works in every client language."),
            new(NoteKind.Added, "Players who decline twice aren't invited again until the plugin reloads. The number, or turning it "
                                + "off, is in Rules → Answers to invites."),
            new(NoteKind.Added, "Invites the game turns down (already in another party, Busy, using the Party Finder, can't be found) "
                                + "free their seat too, and the pop-up says why."),
            new(NoteKind.Improved, "The Occult Crescent template now comes with South Horn as its zone."),
        ]),
        new("0.1.0", "Welcome to ProAutoInviter",
        [
            new(NoteKind.Added, "Watches the chat channels you pick and invites the players whose messages match your keywords: "
                                + "Say, Shout, Yell, tells, Free Company, Linkshells, Cross-world Linkshells and the Novice Network."),
            new(NoteKind.Added, "Blocked words: a message containing one is never acted on, even when a keyword matched. "
                                + "\"lfg tower\" stays out of your CE party."),
            new(NoteKind.Added, "Profiles, each with its own keywords, blocked words and channels, and ready-made ones for "
                                + "general LFG, the Occult Crescent, the Forked Tower, your Free Company and tells."),
            new(NoteKind.Added, "Whole words, phrases, wildcards (inv*) and /regular expressions/, plus Try a message to see "
                                + "exactly what would match and why."),
            new(NoteKind.Added, "A player blacklist, a cooldown so nobody gets invited twice in a row, and a random delay before every invite."),
            new(NoteKind.Added, "Pauses when the party is full and picks up again the moment a seat opens. It can also stop by "
                                + "itself after a number of invites or when you change zone."),
            new(NoteKind.Added, "A floating status bar with a seat for every party member, and pop-ups when an invite goes out, "
                                + "someone joins or leaves, and the party fills up."),
            new(NoteKind.Added, "A server bar entry: click to start or stop, right-click for settings."),
            new(NoteKind.Added, "A live activity feed of who was invited, who joined, and who was skipped and why."),
            new(NoteKind.Added, "A Diagnostics page with a live log and Copy report, plus buttons to report a bug or suggest a "
                                + "feature on GitHub."),
        ]),
    ];

    /// <summary>The running assembly's version, formatted the way the notes list them.</summary>
    public static string CurrentVersion
    {
        get
        {
            var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            return v is null ? "0.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    /// <summary>The newest release, or null when the list is empty.</summary>
    public static Release? Latest => Releases.Length > 0 ? Releases[0] : null;

    /// <summary>
    /// Everything published since <paramref name="sinceVersion"/>. An unknown or missing
    /// version yields just the newest release, so an upgrade never dumps the whole history.
    /// </summary>
    public static IReadOnlyList<Release> Since(string sinceVersion)
    {
        if (!Version.TryParse(sinceVersion, out var seen))
            return Latest.HasValue ? [Latest.Value] : [];

        return Releases
            .Where(r => Version.TryParse(r.Version, out var v) && v > seen)
            .ToList();
    }

    public static string KindLabel(NoteKind kind) => kind switch
    {
        NoteKind.Added => "NEW",
        NoteKind.Changed => "CHANGED",
        NoteKind.Improved => "IMPROVED",
        NoteKind.Fixed => "FIXED",
        NoteKind.Removed => "REMOVED",
        _ => "NOTE",
    };

    public static System.Numerics.Vector4 KindColor(NoteKind kind) => kind switch
    {
        NoteKind.Added => Theme.Good,
        NoteKind.Changed => Theme.Crystal,
        NoteKind.Improved => Theme.Gold,
        NoteKind.Fixed => Theme.Warn,
        NoteKind.Removed => Theme.Bad,
        _ => Theme.TextMuted,
    };
}
