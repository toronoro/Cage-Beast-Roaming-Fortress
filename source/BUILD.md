# Rebuild Cage Beast - Roaming Fortress 0.4.42

Windows x64, Python 3, MeitouClient 0.57.0, .NET SDK 11.0.101. No network access or additional mods are needed. From this directory:

    python rebuild.py --code-only --sdk "<SDK root>" --release "<MeitouClient release directory>" --out "<empty output directory>"

The build checks the unchanged FCS edits. Use the eight game-ready meshes, textures and inventory icons listed in `runtime-sha256.json`; no editable art is needed. `--work` retains compiler inputs in a new sibling of `--out`.

The FCS header now names 0.57.0; the gameplay records are unchanged. The code uses that release’s `CarrySystem.Link`, `CombatSystem.CanEngage` and native wild squad removal veto. Do not broaden `gameVersion` without reviewing and testing those contracts again.

The programs in `checks/` are separate from the game DLL. `Contracts.cs` checks runtime bindings and emergency hold cleanup in a standalone process without a game installation or save. Build it as an executable with the same references plus the rebuilt DLL; pass the absolute path of that DLL as its only argument. `Casualties.cs` is a separate synthetic world and persistence regression, not a step of the release build.
