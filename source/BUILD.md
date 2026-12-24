# Rebuild Cage Beast - Roaming Fortress 0.4.40

Windows x64, Python 3, MeitouClient 0.47.1, .NET SDK 11.0.100. No network access or additional mods are needed. From this directory:

    python rebuild.py --code-only --sdk "<SDK root>" --release "<MeitouClient release directory>" --out "<empty output directory>"

The build checks the unchanged FCS edits. Use the eight game-ready meshes, textures and inventory icons listed in `runtime-sha256.json`; no editable art is needed. `--work` retains compiler inputs in a new sibling of `--out`.

This release uses the native wild squad removal veto and the unified persistent ID and dead-member handling in 0.47.1. It is not built for earlier clients.
