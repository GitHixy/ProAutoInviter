<p align="center">
  <img src="icon.png" alt="ProAutoInviter" width="128" height="128">
</p>

# ProAutoInviter

**Invite the people who ask for a party, and only them.**

A [Dalamud](https://github.com/goatcorp/Dalamud) plugin for Final Fantasy XIV that watches the chat channels you pick and invites to your party the players whose messages match your keywords, like *LFG* or *inv pls*. A list of blocked words keeps out the ones you don't want: in the Occult Crescent, invite everyone asking for CEs and FATEs, but nobody writing *LFG tower*.

[![Website](https://img.shields.io/badge/Website-githixypluginffxiv.vercel.app-D6B068?logo=googlechrome&logoColor=white)](https://githixypluginffxiv.vercel.app)
[![Patreon](https://img.shields.io/badge/Patreon-Support%20me-FF424D?logo=patreon&logoColor=white)](https://www.patreon.com/GitHixy)
[![Discord](https://img.shields.io/badge/Discord-Join-5865F2?logo=discord&logoColor=white)](https://discord.gg/9kjUjWDBkJ)

[![License](https://img.shields.io/badge/license-GPL--3.0-blue)](LICENSE)
![Dalamud API](https://img.shields.io/badge/Dalamud%20API-15-6FB8E0)
![Version](https://img.shields.io/badge/version-0.4.0-D6B068)

---

## What it does

### Keywords in, blocked words out

Each **profile** has its own keywords, blocked words and channels. A message is a party request when it contains a keyword, and it's ignored whenever it also contains a blocked word.

| Keyword | Finds |
| --- | --- |
| `lfg` | "LFG!", "lfg?", "{Looking for Party}" (whole words only, any case) |
| `lf party` | "LF party", "lf   party" (spaces match any run of spaces) |
| `inv*` | inv, invite, invites (wildcard inside a word) |
| `/lf\d?m/` | lfm, lf1m, lf2m... (a regular expression between slashes) |

**Try a message** in the profile editor shows exactly what that profile would do with any message, with the words that matched lit up.

Ready-made profiles: **General LFG**, **Occult Crescent** (CEs and FATEs, tower runs blocked), **Forked Tower**, **Free Company** and **Tells only**.

### Several profiles at once

Tick as many profiles as you like and they all listen together, each with its own rules. For example, one for `lfg` in Say only, and another for `lfg ce` and `lfg pots` in Say, Yell and Shout. One profile matching is enough for an invite, and blocked words only count for the profile they're in. With none ticked, auto-invite stays off.

### Channels

Say, Shout, Yell, Novice Network, tells, Free Company, PvP Team, Linkshells 1-8 and Cross-world Linkshells 1-8.

### Zone profiles

A profile can claim zones. With **zone profiles** on (Rules → Zones), entering one switches to that profile alone and leaving goes back to what you were using. Each profile can also **turn auto-invite on when you arrive** and **off when you leave**: separate choices, all off until you turn them on.

### Rules

- **Party size**: invites pause when the party (plus the invites still waiting for an answer) is full, and start again the moment someone leaves. Or have it switch itself off instead.
- **A random wait** before every invite, and a minimum gap between invites.
- **No re-invites** for a while after inviting someone, so a player who declined isn't invited again and again.
- **Reads the game's replies**: a declined invite frees its seat at once, and players who say no twice aren't invited again this session. Works in every client language.
- **Remove offline members** (off by default): someone offline longer than the time you pick is removed from the party so the seat can be filled again. A banner under the status bar counts down to the removal, and anyone back in time stays. Ordinary parties you lead only.
- **Player blacklist**, by name or name@world, with one click for your current target.
- Turn off after a number of invites, when you change zone, or remember it was on across restarts.

### See what's happening

- **Status bar**: a floating bar with a power button, the state (listening, inviting, party full, not leader...), the profiles in use and a seat for every party member. Drag it anywhere, right-click for a quick menu.
- **Pop-ups** when an invite goes out, someone accepts, someone leaves, the party fills up and a seat opens again.
- **Server bar entry**: *Invite: On 4/8*. Click to start or stop.
- **Activity**: every invite, join, leave and skip, with the reason.
- Optional chat lines and chimes.

## Commands

| Command | |
| --- | --- |
| `/pai` | Open the settings |
| `/pai on` · `/pai off` · `/pai toggle` | Start or stop auto-invite |
| `/pai profile <name>` | Switch to one profile |
| `/pai profile +<name>` · `/pai profile -<name>` | Add a profile to the ones in use, or take it out |
| `/pai bar` | Show or hide the status bar |
| `/pai preview` | Play sample pop-ups |

## Install

ProAutoInviter sends party invites for you, so it can't be on the official Dalamud repository. It's in my custom repository:

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, add `https://raw.githubusercontent.com/GitHixy/GitHixy-CustomRepo-FFXIV/main/repo.json`, then save.
3. Find **ProAutoInviter** in `/xlplugins`.

## Good to know

ProAutoInviter only reads chat and sends party invites. It never writes in chat, and it's off in PvP. Settings are stored locally and nothing is ever uploaded.

## Bugs and ideas

Settings → **Diagnostics** copies a report and opens a GitHub issue for you. Or come and talk about it on [Discord](https://discord.gg/9kjUjWDBkJ).

## License

GPL-3.0. See [LICENSE](LICENSE).
