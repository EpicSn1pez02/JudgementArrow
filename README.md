# Judgement Arrow

A bow skill that an admin gives a player. That player shoots an arrow, and the sky answers. Storm clouds gather over where the arrow flew. A giant hand reaches down out of them, and its finger fills in a huge golden glyph. Then the hand curls into a claw, shatters the glyph, and lightning pours from its palm and fingers onto the ground below. Last, the hand pulls up and jabs down with one finger for a final strike.

By Epic. A MelonLoader mod for A Township Tale.

## Install

1. Install MelonLoader on the game.
2. Put `JudgementArrow.dll` in the `Mods` folder of the **server** and of **every player's game**. Both sides need the same version: the server decides who has the skill, where the storm goes and what it hurts, and each player's game draws it.

## Giving the skill (server console)

| Command | What it does |
|---|---|
| `judgement grant <player>` | Gives the skill. It's saved, so it survives restarts. |
| `judgement revoke <player>` | Takes it from a player who is online (also `judgement take`). |
| `judgement revoke-name <name>` | Takes it from a player who is offline. |
| `judgement list` | Shows who has it. |
| `judgement test <player>` | Calls a storm 25 m in front of the player, with no bow needed. |

Players who have the skill are saved in `UserData/JudgementArrow/granted.txt` on the server.

## Using it

While a player with the skill draws their bow, a see-through outline of the glyph shows where the storm will form. Only they see it.
- **Grey:** the draw is too weak, or the skill is cooling down.
- **Gold, pulsing:** letting go calls the storm.

The storm forms where the arrow is when it has flown `TriggerDistance`, climbed `TriggerHeight`, reached the top of its arc or hit something, whichever comes first. The server follows the real arrow. The outline is the player's own game's prediction, and it corrects itself after each shot.

## How a storm plays out

| Time | What happens |
|---|---|
| 0–3 s | Clouds pile in with a deep rumble, and the sky darkens. Rain starts. |
| 3.4 s | A giant hand (your character's own hand) reaches down out of the clouds with a god's grunt, and parts the clouds. |
| 5.6–10.6 s | Its pointing finger fills in the glyph with looping sweeps. A gong sounds when it's done. |
| 10.6–11.6 s | The hand turns palm-down with curled fingers and pushes through the glyph, which shatters. |
| 11.8 s + `StormSeconds` | Lightning leaps from the palm and fingertips onto the ground, one bolt every `StrikeInterval`. |
| then | The hand pulls up and jabs down with one finger: one huge final strike from the fingertip. |
| last | The hand withdraws, and the clouds drift apart. |

Bolts hurt creatures (and players, with PvP on) near where they land. The archer is never hit unless `HurtShooter` is on. Buildings are never damaged.

## Settings

In `UserData/MelonPreferences.cfg`, under `[JudgementArrow]`.

| Setting | Default | Where | What it does |
|---|---|---|---|
| `TriggerDistance` | 35 | server | Metres the arrow flies before the storm is placed. |
| `TriggerHeight` | 12 | server | Metres the arrow climbs before the storm is placed. |
| `MinShotSpeed` | 15 | server | Slower shots (a weak draw) don't call the storm (m/s). |
| `Cooldown` | 30 | server | Seconds before the same player can call another storm. |
| `MinSkyHeight` | 20 | server | The clouds sit at least this many metres above the ground. |
| `StormSeconds` | 6 | server | How long the lightning rains. |
| `StrikeInterval` | 0.3 | server | Seconds between bolts. |
| `StrikeRadius` | 6 | server | Bolts land within this many metres of the middle. |
| `HitRadius` | 2.5 | server | A bolt hurts what's within this many metres of where it lands. |
| `Damage` | 30 | server | Health one bolt takes. |
| `DamageType` | Pierce | server | Pierce, Slash, Blunt, Explosive, Spiritual, Caustic or Poison. |
| `VerdictDamage` | 90 | server | Health the final strike takes. |
| `VerdictRadius` | 7 | server | The final strike hurts what's within this many metres. |
| `HurtShooter` | false | server | Whether the archer can be hit (needs PvP on). |
| `SkyDarkens` | true | your game | Dim the sun and sky while a storm is near you. |
| `HandLook` | game | your game | `game` = your character's hand, `glow` = the same hand as golden light, `built-in` = a hand made in code. |
| `HandFlip` | false | your game | Turn on if the hand shows its back where the palm should be. |
| `Volume` | 0.8 | your game | Loudness of the thunder and rumble, 0 to 1. |
| `Verbose` | true | both | Log every storm, bolt and hit. |

## IDs

| | |
|---|---|
| Judgement Mark (invisible, carries the storm's messages) | item `0x4A444701`, prefab `21264` |

If another mod uses prefab 21264, the two can't be installed together.

## Building from source

Needs the .NET SDK and a copy of the game with MelonLoader installed.

```
dotnet build -c Release -p:GameDir="C:\path\to\A Township Tale\\"
```

The DLL ends up in `bin/Release`.

## Credits

The sounds are made in code and played through Wwise's Audio Input plugin. That uses the tiny event-only sound bank (`Assets/ModAudio.bnk`, no audio inside) from the TavernVoice mod.

## License

MIT. See `LICENSE`.
