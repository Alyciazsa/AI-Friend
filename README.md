# AI Friend

![AI Friend](docs/banner.jpg)

Take one of your own survivors along on a scavenging trip in *Into the Dead: Our Darkest Days*. The computer plays them.
Works alone in single player, and with two players together with [Dead Together](https://www.nexusmods.com/intothedeadourdarkestdays/mods/71) 2.0.0 or newer.

| | |
|---|---|
| Version | 1.0.3 ([changelog](CHANGELOG.md)) |
| Game version | 0.20.1 |
| Download | [Nexus Mods](https://www.nexusmods.com/intothedeadourdarkestdays/mods/73) |
| Mod loader | MelonLoader 0.7.5 with the .NET 6 Desktop Runtime x64 |

## Features

- **In the shelter:** stand next to a survivor and hold T. They come along on the next trip and take the best weapon and a random one, both of the kind they are good at. Every scavenger can bring their own follower.
- **They follow you** over stairs, ladders, ledges and gaps, and sneak when you sneak.
- **They fight** back and finish zombies you knocked down. They dodge just before a hit lands, shove their way out when zombies are on both sides, and throw bricks. The gun comes out at 4 zombies or more.
- **Quiet kills:** they wait until the zombie turns its back. Behind a shut door they peek first, and you see into the room with them. They hide behind counters, under windows and at corners while they wait. They stay low while somebody sleeps nearby.
- **They search boxes** the way you do: open the lock, open the door, then take one thing after another. They bring a lockpick and bolt cutters if the storage has them.
- **They close doors** behind you, and trade with you.
- **Going down:** at 0 health a survivor goes down first. You help them up, they help you up.
- **Medicine and food** work on a trip, on you and on them.
- English and Thai, and a `Translation.txt` for other languages.

## Keys

| Key | What it does |
|---|---|
| Middle mouse on a hiding spot | hide there |
| Middle mouse on a zombie | a quiet kill while it has noticed nobody, a fight when it is alert |
| Middle mouse on a box | search it |
| Middle mouse on a locked door, roller door or hatch | open it, with the lockpick or bolt cutters it needs |
| Middle mouse on a hurt or downed player | treat them, or help them up |
| Middle mouse on empty ground | crouch and wait there |
| Middle mouse (hold) | come back and follow |
| T (hold) | in the shelter: ask somebody along. On a trip: trade |
| E (hold) | help up somebody who is down |
| H (hold) | give what is in your third box, medicine or food |
| F10 | settings |

## Install

1. Install the [.NET 6 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/6.0) and [MelonLoader 0.7.5](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.5). Start the game once and close it.
2. Put `ITDFriend.dll` into the `Mods` folder of the game.
3. For co-op both PCs need the same version.

## Build it yourself

You need:
- the .NET SDK (any version that can build `net6.0`) and the [.NET 6 runtime](https://dotnet.microsoft.com/download/dotnet/6.0) 6.0.36
- the game with [MelonLoader 0.7.5](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.5), started once. The first start creates `MelonLoader\Il2CppAssemblies`, which the project needs

If your game is not in Steam's standard folder, make a file `Local.props` next to `Directory.Build.props`:

```xml
<Project>
  <PropertyGroup>
    <GameDir>D:\SteamLibrary\steamapps\common\Into the Dead Our Darkest Days</GameDir>
  </PropertyGroup>
</Project>
```

Then:

```
dotnet build src/ITDFriend.csproj -c Release -o build
```

Close the game and copy `build\ITDFriend.dll` into its `Mods` folder.

This repository has no files of the game. The test tools are not part of it.

## Folders

| Folder | What |
|---|---|
| `src` | the mod |
| `shared` | parts that Dead Together uses too |
| `docs` | [how people and zombies find their way on the maps](docs/PATHS.md) |

## Good to know

- Make a backup of your save before you try the mod. Saves are in Steam's folder: `userdata\<your number>\2239710\remote`
- A bug? Copy `MelonLoader\Latest.log` before you start the game again, and write which map it was and what you did

A fan-made mod, not made or supported by PikPok.

## License

[MIT](LICENSE) for the code of this mod. The game, its name and the pictures of it in the banner belong to its makers.
